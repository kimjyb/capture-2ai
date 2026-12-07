namespace Capture2AI.Shared;

/// <summary>
/// アプリ全体のローカライズ文字列のマーカー型。
/// 実体は <c>Resources/AppStrings.resx</c>（中立=日本語）と各言語のサテライト
/// (<c>AppStrings.en.resx</c> 等)。MAUI / Web 双方が <c>IStringLocalizer&lt;AppStrings&gt;</c> として注入し、
/// キー（例: "Nav_Settings"）で参照する。中立リソースが日本語なので、未翻訳キーは日本語にフォールバックする。
/// </summary>
public sealed class AppStrings
{
}
