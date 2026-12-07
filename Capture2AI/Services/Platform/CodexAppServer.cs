using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Capture2AI.Services.Platform;

// One process serves one operation. Requests are sequential, with notifications interleaved on stdout.
internal sealed class CodexAppServer : IDisposable
{
    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly StreamReader _output;
    private readonly Queue<(string Method, JsonElement Parameters)> _notifications = new();
    private int _requestId;

    public CodexAppServer(string codexHome)
    {
        Directory.CreateDirectory(codexHome);
        var workingDirectory = Path.Combine(codexHome, "work");
        Directory.CreateDirectory(workingDirectory);
        var startInfo = CodexExecutable.CreateStartInfo(workingDirectory);
        // Keep this app's ChatGPT session and configuration in its own Codex directory.
        startInfo.Environment["CODEX_HOME"] = codexHome;
        startInfo.Environment["CODEX_SQLITE_HOME"] = codexHome;
        foreach (var arg in new[]
        {
            "app-server", "--listen", "stdio://",
            "-c", "forced_login_method=chatgpt",
            "-c", "cli_auth_credentials_store=auto",
            "-c", "model_provider=openai",
            "-c", "features.shell_tool=false",
            "-c", "features.plugins=false",
            "-c", "features.apps=false",
            "-c", "features.hooks=false",
            "-c", "features.multi_agent=false",
            "-c", "web_search=disabled",
        })
            startInfo.ArgumentList.Add(arg);

        try
        {
            _process = Process.Start(startInfo) ?? throw new OcrUnavailableException(
                "Codex CLI を起動できませんでした。");
        }
        catch (Win32Exception)
        {
            throw new OcrUnavailableException("Codex CLI を起動できませんでした。インストール状態を確認してください。");
        }
        _input = _process.StandardInput;
        _input.AutoFlush = true;
        _output = _process.StandardOutput;
        _process.BeginErrorReadLine(); // Drain stderr without collecting user content or credentials.
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        await RequestAsync("initialize", new
        {
            clientInfo = new { name = "capture_text_2_clipboard", title = "Capture2AI", version = "1.0" },
        }, ct);
        await WriteAsync(new { method = "initialized" }, ct);
    }

    public async Task<JsonElement> RequestAsync(string method, object? parameters, CancellationToken ct)
    {
        var id = ++_requestId;
        await WriteAsync(parameters is null ? new { id, method } : new { id, method, @params = parameters }, ct);
        while (true)
        {
            var message = await ReadAsync(ct);
            if (!message.TryGetProperty("method", out _) && message.TryGetProperty("id", out var responseId)
                && responseId.ValueKind == JsonValueKind.Number && responseId.GetInt32() == id)
            {
                if (message.TryGetProperty("error", out var error))
                {
                    if (error.GetProperty("code").GetInt32() == -32601)
                        throw new OcrUnavailableException("Codex CLI を最新版に更新してください。");
                    throw new OcrException($"Codex が要求を受け付けませんでした（{method}）。");
                }
                return message.GetProperty("result");
            }

            if (await ReadNotificationAsync(message, ct) is { } notification)
                _notifications.Enqueue(notification);
        }
    }

    public async Task<(string Method, JsonElement Parameters)> NextNotificationAsync(CancellationToken ct)
    {
        if (_notifications.TryDequeue(out var pending))
            return pending;

        while (true)
        {
            var message = await ReadAsync(ct);
            if (await ReadNotificationAsync(message, ct) is { } notification)
                return notification;
        }
    }

    private async Task<(string, JsonElement)?> ReadNotificationAsync(JsonElement message, CancellationToken ct)
    {
        if (!message.TryGetProperty("method", out var method))
            return null;

        // This client does not grant approvals or supply tool outputs.
        if (message.TryGetProperty("id", out var id))
        {
            await WriteAsync(new { id, error = new { code = -32601, message = "Unsupported client request" } }, ct);
            return null;
        }

        var name = method.GetString();
        return name is "item/completed" or "turn/completed" or "account/login/completed"
            ? (name, message.GetProperty("params"))
            : null;
    }

    private async Task<JsonElement> ReadAsync(CancellationToken ct)
    {
        var line = await _output.ReadLineAsync(ct);
        if (line is null)
            throw new OcrUnavailableException(
                "Codex との接続が終了しました。Codex CLI を更新し、サインイン状態を確認してください。");
        return JsonSerializer.Deserialize<JsonElement>(line);
    }

    private Task WriteAsync(object message, CancellationToken ct)
        => _input.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct);

    public void Dispose()
    {
        using (_process)
        {
            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // The CLI can exit between HasExited and Kill.
            }
            _output.Dispose();
            try { _input.Dispose(); } catch (IOException) { }
        }
    }
}
