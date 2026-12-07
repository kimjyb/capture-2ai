namespace Capture2AI.Shared.Abstractions;

/// <summary>
/// テキストを OS のクリップボードへコピーする操作を抽象化するインターフェース。
/// OCR 結果や翻訳結果をクリップボードへ送る処理をホスト非依存で扱うために使う。
/// </summary>
/// <remarks>
/// <para>
/// 実装の担当（ホスト別）:
/// </para>
/// <list type="bullet">
///   <item>
///     <description>
///     <b>MAUI（デスクトップ）版</b>: <c>Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.Default.SetTextAsync</c> で実装する。
///     </description>
///   </item>
///   <item>
///     <description>
///     <b>Web（Blazor）版</b>: JavaScript 相互運用（JS interop / <c>navigator.clipboard.writeText</c>）で実装する。
///     </description>
///   </item>
/// </list>
/// </remarks>
public interface ITextClipboard
{
	/// <summary>
	/// 指定したテキストを OS のクリップボードへコピーする。
	/// </summary>
	/// <param name="text">クリップボードへ送るテキスト。</param>
	Task SetTextAsync(string text);
}
