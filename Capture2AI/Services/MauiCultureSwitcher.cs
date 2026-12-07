using Capture2AI.Shared;

namespace Capture2AI.Services;

/// <summary>
/// MAUI の UI 表示言語切替。設定を永続化してカルチャーを適用し、BlazorWebView（MainPage）を作り直して
/// 新カルチャーで全コンポーネントを再描画する。MAUI Blazor はカルチャー変更の動的反映に再描画が要るため。
/// シングルトンの DI サービス（SettingsService 等）はアプリ寿命で生き続けるので、ページ作り直しで失われない。
/// </summary>
public static class MauiCultureSwitcher
{
    public static void Apply(SettingsService settings, string code)
    {
        var normalized = AppLanguages.Normalize(code);
        if (string.Equals(settings.UiLanguage, normalized, StringComparison.OrdinalIgnoreCase))
            return; // 変更なし

        settings.UiLanguage = normalized;
        AppLanguages.ApplyCulture(normalized);

        MainThread.BeginInvokeOnMainThread(() =>
        {
            var window = Application.Current?.Windows.FirstOrDefault();
            if (window is not null)
                window.Page = new MainPage();
        });
    }
}
