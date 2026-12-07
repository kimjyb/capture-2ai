namespace Capture2AI.Shared;

/// <summary>
/// アプリの UI テーマ定義と正規化ヘルパー。
/// CSS の <c>data-theme</c> 属性値と 1 対 1 に対応し、未知・空の値は既定テーマ（Indigo &amp; Teal）へ丸める。
/// </summary>
public static class AppThemes
{
    /// <summary>既定のテーマ: ディープインディゴ・サイドバー＋インディゴ＆ティール。</summary>
    public const string IndigoTeal = "indigo-teal";

    /// <summary>濃紺スレート・サイドバー＋ロイヤルブルー。</summary>
    public const string StudioSlate = "studio-slate";

    /// <summary>Windows 11 / Fluent 風のライト系サイドバー＋ソフトブルー。</summary>
    public const string FluentLight = "fluent-light";

    /// <summary>画像編集・監視作業向けのフルダークモード。</summary>
    public const string DarkStudio = "dark-studio";

    /// <summary>初回起動時および未知値フォールバック時の既定テーマ。</summary>
    public const string DefaultTheme = IndigoTeal;

    /// <summary>設定画面のテーマ選択 UI で並べる順序。</summary>
    public static readonly string[] Supported =
    [
        IndigoTeal,
        StudioSlate,
        FluentLight,
        DarkStudio,
    ];

    /// <summary>未知・空のテーマ ID は既定（indigo-teal）へ丸める。大文字小文字は正規化する。</summary>
    public static string Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return DefaultTheme;

        var trimmed = code.Trim();
        foreach (var theme in Supported)
        {
            if (string.Equals(theme, trimmed, StringComparison.OrdinalIgnoreCase))
                return theme;
        }

        return DefaultTheme;
    }
}
