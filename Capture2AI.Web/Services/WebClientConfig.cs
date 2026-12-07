using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版の接続設定。backend は Web に統合済みのため、既定（Backend:BaseUrl 未設定/空）では
/// 自プロセスの API をループバックで利用する（空文字を返し、Program.cs が実リッスンアドレスを補完）。
/// 外部 backend を使う場合のみ Backend:BaseUrl を明示指定する。
/// </summary>
public sealed class WebClientConfig(IConfiguration config) : IClientConfig
{
    public string BackendBaseUrl => config["Backend:BaseUrl"] ?? "";
}
