using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Capture2AI.Web.Services;

/// <summary>
/// Blazor Server 回路のライフサイクルをログへ記録する。回路の予期せぬ切断（リコネクトモーダル発生）や
/// 接続断は「ユーザーが突然サインアウトされる」類の不具合（SKILL §9）診断の手掛かりになるため、
/// ファイルログへ残す。未処理例外そのものはフレームワーク（CircuitHost ロガー）が Error で記録し、
/// Serilog 経由でファイルへ流れる。ここでは接続ライフサイクルの可観測性を補う。
/// </summary>
public sealed class LoggingCircuitHandler(ILogger<LoggingCircuitHandler> logger) : CircuitHandler
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        logger.LogDebug("circuit opened {CircuitId}", circuit.Id);
        return Task.CompletedTask;
    }

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        logger.LogDebug("circuit connection up {CircuitId}", circuit.Id);
        return Task.CompletedTask;
    }

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        // 接続断は警告級（リコネクト失敗の前兆。本文・ユーザー情報は出さない）。
        logger.LogInformation("circuit connection down {CircuitId}", circuit.Id);
        return Task.CompletedTask;
    }

    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        logger.LogDebug("circuit closed {CircuitId}", circuit.Id);
        return Task.CompletedTask;
    }
}
