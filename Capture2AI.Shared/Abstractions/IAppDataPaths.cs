namespace Capture2AI.Shared.Abstractions;

/// <summary>
/// アプリのデータ保存先ディレクトリを抽象化するインターフェース。
/// キャプチャ画像・一時ファイル・ローカル設定などの保存先をホスト非依存で取得するために使う。
/// </summary>
/// <remarks>
/// <para>
/// 実装の担当（ホスト別）:
/// </para>
/// <list type="bullet">
///   <item>
///     <description>
///     <b>MAUI（デスクトップ）版</b>: <c>Microsoft.Maui.Storage.FileSystem.AppDataDirectory</c> を返す実装にする。
///     </description>
///   </item>
///   <item>
///     <description>
///     <b>Web（Blazor）版</b>: サーバの作業ディレクトリ（コンテンツルート配下の専用フォルダ等）を返す実装にする。
///     </description>
///   </item>
/// </list>
/// </remarks>
public interface IAppDataPaths
{
	/// <summary>
	/// アプリ専用データを保存できるディレクトリの絶対パス。
	/// 実装側でディレクトリの存在を保証する（無ければ作成する）ことが望ましい。
	/// </summary>
	string AppDataDirectory { get; }
}
