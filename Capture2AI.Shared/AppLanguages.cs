using System.Globalization;

namespace Capture2AI.Shared;

/// <summary>
/// アプリの UI 表示言語（カルチャー）の一覧と適用ヘルパー。
/// 翻訳先言語（<see cref="Services.SettingsService.SupportedLanguages"/>＝OCR/翻訳の出力言語）とは別概念で、
/// こちらは「アプリの画面表示そのものの言語」を表す。Label は各言語の自称（autonym）で固定表示する。
/// </summary>
public static class AppLanguages
{
    /// <summary>既定の UI カルチャー。中立リソース(AppStrings.resx)＝日本語に対応する。</summary>
    public const string DefaultCulture = "ja";

    /// <summary>
    /// 選択可能な UI 言語。Code は保存・カルチャー名（resx サテライト名と一致）。
    /// Label は言語の自称（どの UI 言語で表示しても同じ）。zh-Hant-TW は zh-Hant サテライトへフォールバックする。
    /// </summary>
    public static readonly (string Code, string Label)[] Supported =
    [
        ("ja", "日本語"),
        ("en", "English"),
        ("zh-Hans", "简体中文"),
        ("ko", "한국어"),
        ("th", "ไทย"),
        ("vi", "Tiếng Việt"),
        ("id", "Bahasa Indonesia"),
        ("ru", "Русский"),
        ("zh-Hant", "繁體中文"),
    ];

    /// <summary>RequestLocalization / カルチャー設定に渡すカルチャー名の配列。</summary>
    public static string[] CultureCodes => [.. System.Linq.Enumerable.Select(Supported, l => l.Code)];

    /// <summary>未知・空のコードは既定（ja）へ丸める。サポート済みならそのまま返す。</summary>
    public static string Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return DefaultCulture;
        foreach (var l in Supported)
            if (string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))
                return l.Code;
        return DefaultCulture;
    }

    /// <summary>コードから表示ラベル（自称）を引く。未知は既定言語のラベル。</summary>
    public static string LabelFor(string? code)
    {
        var c = Normalize(code);
        foreach (var l in Supported)
            if (l.Code == c)
                return l.Label;
        return Supported[0].Label;
    }

    /// <summary>
    /// 指定カルチャーを現在スレッドおよび既定スレッドへ適用する（主に MAUI 起動時・言語変更時に使用）。
    /// Web は RequestLocalization ミドルウェアが回路ごとに設定するため通常これは呼ばない。
    /// </summary>
    public static void ApplyCulture(string? code)
    {
        var culture = new CultureInfo(Normalize(code));
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
    }
}
