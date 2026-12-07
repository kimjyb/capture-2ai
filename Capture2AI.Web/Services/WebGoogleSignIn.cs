using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版の Google サインイン（段階6）。実 OIDC（リダイレクト）サインインは今後の課題。
/// 検証用に開発トークン注入に対応する: 環境変数 <c>CTC_DEV_ID_TOKEN</c> または appsettings <c>Auth:DevIdToken</c>
/// （mint_id_token で発行した ID トークン）を読み、実 Google なしで /auth/google 結線を検証できる。
/// </summary>
public sealed class WebGoogleSignIn(IConfiguration config) : IGoogleSignIn
{
    public Task<string> GetIdTokenAsync(CancellationToken cancellationToken = default)
    {
        var token = Environment.GetEnvironmentVariable("CTC_DEV_ID_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
            token = config["Auth:DevIdToken"];
        if (!string.IsNullOrWhiteSpace(token))
            return Task.FromResult(token.Trim());
        throw new NotSupportedException(
            "Web の Google サインイン(OIDC)は未実装です（段階6 残）。検証時は CTC_DEV_ID_TOKEN を設定してください。");
    }
}
