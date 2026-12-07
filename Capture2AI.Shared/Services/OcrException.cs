namespace Capture2AI.Services;

/// <summary>
/// OCR/翻訳/分析の失敗を表すアプリ定義例外（日本語メッセージ保証）。
/// </summary>
public class OcrException(string message) : Exception(message);

/// <summary>インストールやサインインが必要な場合など、AI へ接続できない状態。</summary>
public sealed class OcrUnavailableException(string message) : OcrException(message);
