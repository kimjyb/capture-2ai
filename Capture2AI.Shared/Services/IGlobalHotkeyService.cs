namespace Capture2AI.Services;

/// <summary>OSへグローバルホットキーを登録し、押下を通知する。プラットフォーム固有実装。</summary>
public interface IGlobalHotkeyService
{
	/// <summary>このプラットフォームでグローバルホットキーが利用可能か。</summary>
	bool IsSupported { get; }

	/// <summary>
	/// ホットキー（例 "Ctrl+Shift+S"）を登録する。既存の登録は置き換える。
	/// null・空・解釈不能な場合は登録解除のみ行う。登録できたら true。
	/// </summary>
	bool Register(string? hotkey);

	/// <summary>登録中のホットキーを解除する。</summary>
	void Unregister();

	/// <summary>ホットキー押下時に発火する。</summary>
	event Action? Pressed;
}
