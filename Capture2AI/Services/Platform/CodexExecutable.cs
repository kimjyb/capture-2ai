using System.Diagnostics;
using System.Text;

namespace Capture2AI.Services.Platform;

internal static class CodexExecutable
{
    public static ProcessStartInfo CreateStartInfo(string workingDirectory)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var directories = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => directory.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .ToList();
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var executableName = OperatingSystem.IsWindows() ? "codex.exe" : "codex";

        if (OperatingSystem.IsWindows())
        {
            // Standalone installer. Explorer can still have the PATH from before installation.
            directories.Add(Path.Combine(localData, "Programs", "OpenAI", "Codex", "bin"));
        }
        else
        {
            // Finder launches with a short PATH that does not include Homebrew or the standalone CLI.
            directories.AddRange([Path.Combine(userProfile, ".local", "bin"), "/opt/homebrew/bin", "/usr/local/bin"]);
        }

        var executable = directories.Select(directory => Path.Combine(directory, executableName))
            .FirstOrDefault(File.Exists);
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory,
        };

        if (executable is null && OperatingSystem.IsWindows())
        {
            var appBin = Path.Combine(localData, "OpenAI", "Codex", "bin");
            if (Directory.Exists(appBin))
            {
                executable = Directory.EnumerateDirectories(appBin)
                    .Select(directory => Path.Combine(directory, executableName))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
        }

        // npm installs a .cmd shim on Windows. Run its JS entry point without a shell.
        if (executable is null && OperatingSystem.IsWindows())
        {
            var npmHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm");
            var npmScript = directories.Append(npmHome)
                .Select(directory => Path.Combine(directory, "node_modules", "@openai", "codex", "bin", "codex.js"))
                .FirstOrDefault(File.Exists);
            var node = directories.Select(directory => Path.Combine(directory, "node.exe")).FirstOrDefault(File.Exists);
            if (npmScript is not null && node is not null)
            {
                executable = node;
                startInfo.ArgumentList.Add(npmScript);
            }
        }

        startInfo.FileName = executable ?? throw new OcrUnavailableException(
            "Codex CLI が見つかりません。「アカウント」のインストール手順を確認してください。");
        startInfo.Environment["PATH"] = string.Join(Path.PathSeparator, directories);
        foreach (var name in new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "CODEX_ACCESS_TOKEN", "OPENAI_BASE_URL" })
            startInfo.Environment.Remove(name);
        return startInfo;
    }
}
