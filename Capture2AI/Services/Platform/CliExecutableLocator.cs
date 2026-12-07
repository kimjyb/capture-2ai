using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Capture2AI.Services.Platform;

internal sealed record CliRunResult(int ExitCode, string Stdout, string Stderr);

/// <summary>
/// Windows / macOS の双方で外部 CLI（<c>agy</c> / <c>claude</c>）を探索・安全実行する共通ヘルパー。
/// </summary>
internal static class CliExecutableLocator
{
    public static ProcessStartInfo CreateStartInfo(
        string commandName,
        IReadOnlyList<string> extraWindowsDirs,
        IReadOnlyList<string> extraUnixDirs,
        string? npmPackageRelativeJs,
        string notFoundMessage,
        string workingDirectory)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var directories = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .ToList();

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        if (OperatingSystem.IsWindows())
        {
            directories.AddRange(extraWindowsDirs);
            directories.Add(Path.Combine(userProfile, ".local", "bin"));
            directories.Add(Path.Combine(appData, "npm"));
        }
        else
        {
            // macOS Finder 起動時は PATH が最小限になるため既定のインストール先を補完する
            directories.AddRange(extraUnixDirs);
            directories.AddRange([Path.Combine(userProfile, ".local", "bin"), "/opt/homebrew/bin", "/usr/local/bin"]);
        }

        directories = directories
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToList();

        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory,
        };

        string? executable;
        if (OperatingSystem.IsWindows())
        {
            // 1. ネイティブ .exe を最優先で探索
            executable = directories
                .Select(d => Path.Combine(d, $"{commandName}.exe"))
                .FirstOrDefault(File.Exists);

            // 2. npm パッケージの JS エントリポイントがあれば node.exe で直接実行（cmd.exe の改行・クォート問題を回避）
            if (executable is null && !string.IsNullOrEmpty(npmPackageRelativeJs))
            {
                var npmScript = directories
                    .Select(d => Path.Combine(d, npmPackageRelativeJs))
                    .FirstOrDefault(File.Exists);
                var node = directories
                    .Select(d => Path.Combine(d, "node.exe"))
                    .FirstOrDefault(File.Exists);
                if (npmScript is not null && node is not null)
                {
                    executable = node;
                    startInfo.ArgumentList.Add(npmScript);
                }
            }

            // 3. .cmd / .bat シムから実体（node.exe + .js または .exe）を直接解決する。
            //    cmd.exe /c 経由で実行すると引数内の & | > < %VAR% 改行等が解釈されコマンドインジェクション
            //    (BatBadBut) となるため、cmd.exe へのフォールバックは一切行わない。
            if (executable is null)
            {
                var cmdShim = directories
                    .SelectMany(d => new[] { Path.Combine(d, $"{commandName}.cmd"), Path.Combine(d, $"{commandName}.bat") })
                    .FirstOrDefault(File.Exists);
                if (cmdShim is not null && TryResolveWindowsShimTarget(cmdShim, directories, out var targetExe, out var targetScript))
                {
                    executable = targetExe;
                    if (targetScript is not null)
                        startInfo.ArgumentList.Add(targetScript);
                }
            }
        }
        else
        {
            executable = directories
                .Select(d => Path.Combine(d, commandName))
                .FirstOrDefault(File.Exists);
        }

        startInfo.FileName = executable ?? throw new OcrUnavailableException(notFoundMessage);
        startInfo.Environment["PATH"] = string.Join(Path.PathSeparator, directories);
        return startInfo;
    }

    public static async Task<CliRunResult> RunAsync(
        ProcessStartInfo startInfo,
        string? stdinText,
        TimeSpan timeout,
        string providerLabel,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeLimit.CancelAfter(timeout);

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new OcrUnavailableException($"{providerLabel} CLI を起動できませんでした。");
        }
        catch (Win32Exception)
        {
            throw new OcrUnavailableException($"{providerLabel} CLI を起動できませんでした。インストール状態を確認してください。");
        }

        using (process)
        {
            try
            {
                var stdoutTask = process.StandardOutput.ReadToEndAsync(timeLimit.Token);
                var stderrTask = process.StandardError.ReadToEndAsync(timeLimit.Token);

                if (stdinText is not null)
                {
                    await process.StandardInput.WriteLineAsync(stdinText.AsMemory(), timeLimit.Token);
                    await process.StandardInput.FlushAsync(timeLimit.Token);
                }
                process.StandardInput.Close();

                await process.WaitForExitAsync(timeLimit.Token);
                var stdout = await stdoutTask;
                var stderr = await stderrTask;
                return new CliRunResult(process.ExitCode, stdout, stderr);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                TryKill(process);
                throw new OcrException($"{providerLabel} の応答がタイムアウトしました。");
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                throw;
            }
            catch (IOException)
            {
                TryKill(process);
                cancellationToken.ThrowIfCancellationRequested();
                throw new OcrUnavailableException($"{providerLabel} との通信が中断されました。");
            }
        }
    }

    /// <summary>
    /// Windows の npm/インストーラ製 .cmd シムから、cmd.exe を経由せず直接起動できる
    /// node.exe + .js スクリプト、またはネイティブ .exe を安全に解決する。
    /// </summary>
    private static bool TryResolveWindowsShimTarget(
        string shimPath, IReadOnlyList<string> searchDirs, out string? executable, out string? scriptArg)
    {
        executable = null;
        scriptArg = null;
        try
        {
            var shimDir = Path.GetDirectoryName(shimPath);
            if (string.IsNullOrEmpty(shimDir))
                return false;

            var content = File.ReadAllText(shimPath);
            foreach (var rawToken in content.Split(['"', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var token = rawToken.Trim();
                if (token.Length == 0)
                    continue;
                var expanded = token
                    .Replace("%dp0%", shimDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    .Replace("%~dp0", shimDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

                if (expanded.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                    || expanded.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)
                    || expanded.EndsWith(".cjs", StringComparison.OrdinalIgnoreCase))
                {
                    var fullScript = Path.GetFullPath(expanded);
                    if (File.Exists(fullScript))
                    {
                        var node = searchDirs
                            .Select(d => Path.Combine(d, "node.exe"))
                            .FirstOrDefault(File.Exists);
                        if (node is not null)
                        {
                            executable = node;
                            scriptArg = fullScript;
                            return true;
                        }
                    }
                }
                else if (expanded.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                         && !expanded.EndsWith("node.exe", StringComparison.OrdinalIgnoreCase)
                         && !expanded.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase))
                {
                    var fullExe = Path.GetFullPath(expanded);
                    if (File.Exists(fullExe))
                    {
                        executable = fullExe;
                        return true;
                    }
                }
            }
        }
        catch
        {
            // シム解析失敗時は安全側（cmd.exe を起動しない）
        }
        return false;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
        }
    }
}
