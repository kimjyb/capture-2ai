namespace Capture2AI.Shared.Abstractions;

/// <summary>
/// クライアント別の接続設定（段階5 / ADR-0003 §3.10）。
/// backend のベース URL を MAUI=ビルド構成/設定、Web=appsettings から供給する。
/// </summary>
public interface IClientConfig
{
    /// <summary>backend のベース URL（例 https://...run.app）。末尾スラッシュは任意。</summary>
    string BackendBaseUrl { get; }
}
