using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Geometry;
using Microsoft.UI.Windowing;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using EditorPoint = Capture2AI.Editor.Core.Geometry.Point;

namespace Capture2AI.Services;

/// <summary>
/// Windows 向けの共通画面矩形選択オーバーレイ・GDI キャプチャ・自ウィンドウ退避ヘルパー。
/// - 単一 exe（PublishSingleFile=true）で Marshal.GetHINSTANCE が -1 を返す問題を回避するため
///   kernel32!GetModuleHandleW(NULL) を使用する。
/// - Minimize() は WindowController のトレイ退避フックを発火させ、復帰できなくなるため
///   AppWindow.Hide()/Show() で直接退避・復元する。
/// - F5 キーまたは「↻ F5更新」ボタンの短押しで画面を更新、押し続ける間はリアルタイム画面を表示し、
///   離した瞬間のフレームを選択範囲・注釈を保持したまま再撮影する。
/// - キャプチャモードでは選択枠の下に画像編集ページと同等の全 11 種注釈メニュー・
///   各ツール別オプションバー・「✎ 編集」ボタンを表示する。
/// </summary>
internal static class Win32RegionSelector
{
    internal sealed record RegionSelectionResult(
        int X,
        int Y,
        int Width,
        int Height,
        byte[] CroppedBgra,
        bool OpenEditor = false,
        IReadOnlyList<Annotation>? Annotations = null);

    private enum DragMode
    {
        None,
        Create,
        Move,
        ResizeNW,
        ResizeN,
        ResizeNE,
        ResizeE,
        ResizeSE,
        ResizeS,
        ResizeSW,
        ResizeW,
    }

    private enum OverlayTool
    {
        Select,
        Rectangle,
        Ellipse,
        Arrow,
        Line,
        Freehand,
        FreehandHighlight,
        Highlight,
        Text,
        Emoji,
        Step,
        Mosaic,
    }

    private enum HitKind
    {
        None,
        ActionConfirm,
        ActionEdit,
        ActionRefresh,
        ActionCancel,
        ToolSelect,
        ToolRect,
        ToolEllipse,
        ToolArrow,
        ToolLine,
        ToolFreehand,
        ToolFreehandHighlight,
        ToolHighlight,
        ToolText,
        ToolEmoji,
        ToolStep,
        ToolMosaic,
        Undo,
        ClearAll,
        // オプションバーの操作要素
        OptStrokeColor,
        OptWidthDec,
        OptWidthInc,
        OptFillToggle,
        OptArrowHeadMode,
        OptArrowTipStyle,
        OptRainbowToggle,
        OptHighlightColor,
        OptHighlightWidthDec,
        OptHighlightWidthInc,
        OptAlphaDec,
        OptAlphaInc,
        OptFontSizeDec,
        OptFontSizeInc,
        OptFontCycle,
        OptTextBgToggle,
        OptTextBgColor,
        OptEmojiPick,
        OptEmojiSizeDec,
        OptEmojiSizeInc,
        OptStepSizeDec,
        OptStepSizeInc,
        OptStepBgColor,
        OptStepTextColor,
        OptMosaicDec,
        OptMosaicInc,
    }

    private readonly record struct ToolbarItem(
        HitKind Kind,
        int Tag,
        RECT Rect,
        string Label,
        bool Active = false,
        bool IsSwatch = false,
        int SwatchColorRef = 0,
        bool IsEmojiFont = false,
        bool IsLabelOnly = false);

    private readonly record struct ColorDef(string Hex, int ColorRef);
    private readonly record struct FontOption(string Css, string GdiFace, string Label);

    // Editor.razor と同一の色・フォント・絵文字プリセット
    private static readonly ColorDef[] StrokePalette =
    [
        new("#E53935", 0x003539E5),
        new("#2563EB", 0x00EB6325),
        new("#16A34A", 0x004AA316),
        new("#F59E0B", 0x000B9EF5),
        new("#111827", 0x00271811),
        new("#FFFFFF", 0x00FFFFFF),
    ];

    private static readonly ColorDef[] HighlightPalette =
    [
        new("#FFEB3B", 0x003BEBFF),
        new("#76FF03", 0x0003FF76),
        new("#FF5252", 0x005252FF),
        new("#40C4FF", 0x00FFC440),
    ];

    private static readonly ColorDef[] StepBgPalette =
    [
        new("#8B0000", 0x0000008B),
        new("#E53935", 0x003539E5),
        new("#2563EB", 0x00EB6325),
        new("#16A34A", 0x004AA316),
        new("#F59E0B", 0x000B9EF5),
        new("#111827", 0x00271811),
    ];

    private static readonly ColorDef[] TextBgPalette =
    [
        new("#FFFF88", 0x0088FFFF),
        new("#FFFFFF", 0x00FFFFFF),
        new("#111827", 0x00271811),
        new("#DBEAFE", 0x00FEBADB),
    ];

    private static readonly int[] RainbowColorRefs =
    [
        0x004417FF, // 赤
        0x000091FF, // 橙
        0x0000EAFF, // 黄
        0x0076E600, // 緑
        0x00FFB000, // 水色
        0x00FF7929, // 青
        0x00F900D5, // 紫
    ];

    private static readonly FontOption[] TextFonts =
    [
        new("system-ui, sans-serif", "Yu Gothic UI", "ゴシック"),
        new("'Hiragino Mincho ProN', 'Yu Mincho', 'MS PMincho', serif", "Yu Mincho", "明朝"),
        new("Georgia, 'Times New Roman', serif", "Georgia", "セリフ"),
        new("ui-monospace, 'SF Mono', Consolas, 'Courier New', monospace", "Consolas", "等幅"),
        new("'Segoe Print', 'Bradley Hand', 'Comic Sans MS', cursive", "Segoe Print", "手書き"),
        new("Impact, 'Arial Black', sans-serif", "Impact", "インパクト"),
    ];

    private static readonly string[] EmojiChoices =
    [
        "😀", "👍", "❤️", "🔥", "⭐", "✅", "❌", "❗", "⚠️", "🎯", "📌", "➡️",
    ];

    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;
    private const int SM_CXSCREEN = 0;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const uint DIB_RGB_COLORS = 0;
    private const uint BI_RGB = 0;

    private const uint CS_VREDRAW = 0x0001;
    private const uint CS_HREDRAW = 0x0002;
    private const uint CS_DBLCLKS = 0x0008;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_BORDER = 0x00800000;
    private const uint ES_LEFT = 0x0000;
    private const uint ES_AUTOHSCROLL = 0x0080;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x00000002;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private const uint WM_PAINT = 0x000F;
    private const uint WM_SETCURSOR = 0x0020;
    private const uint WM_SETFONT = 0x0030;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_CAPTURECHANGED = 0x0215;

    private const int VK_LBUTTON = 0x01;
    private const int VK_RETURN = 0x0D;
    private const int VK_CONTROL = 0x11;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_SPACE = 0x20;
    private const int VK_Z = 0x5A;
    private const int VK_F5 = 0x74;

    private const int IDC_IBEAM = 32513;
    private const int IDC_CROSS = 32515;
    private const int IDC_SIZENWSE = 32642;
    private const int IDC_SIZENESW = 32643;
    private const int IDC_SIZEWE = 32644;
    private const int IDC_SIZENS = 32645;
    private const int IDC_SIZEALL = 32646;
    private const int IDC_HAND = 32649;

    private const int PS_SOLID = 0;
    private const int PS_DOT = 2;
    private const uint PS_GEOMETRIC = 0x00010000;
    private const uint PS_ENDCAP_ROUND = 0x00000000;
    private const uint PS_JOIN_ROUND = 0x00000000;
    private const uint BS_SOLID = 0;
    private const int NULL_BRUSH = 5;
    private const int TRANSPARENT = 1;
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int MinSelectionPixels = 4;
    private const int HandleHalfSize = 4;
    private const int HandleHitRadius = 8;

    private const uint DT_LEFT = 0x0000;
    private const uint DT_TOP = 0x0000;
    private const uint DT_CENTER = 0x0001;
    private const uint DT_VCENTER = 0x0004;
    private const uint DT_SINGLELINE = 0x0020;
    private const uint DT_NOCLIP = 0x0100;
    private const uint DT_CALCRECT = 0x0400;
    private const uint DT_NOPREFIX = 0x0800;
    private const int FW_SEMIBOLD = 600;
    private const int FW_BOLD = 700;
    private const uint DEFAULT_CHARSET = 1;
    private const uint CLEARTYPE_QUALITY = 5;

    // COLORREF は 0x00BBGGRR 順
    private const int COLORREF_BORDER = 0x00FF9900;            // RGB(0, 153, 255) シアンブルー枠
    private const int COLORREF_GUIDE = 0x00CCCCCC;             // クロスヘアガイド線
    private const int COLORREF_BADGE_BG = 0x00261A10;          // 濃いスレート背景
    private const int COLORREF_FLASH_BG = 0x00567D0E;          // 更新完了エメラルド背景
    private const int COLORREF_TOOLBAR_BG = 0x002A1E15;        // ツールバー外枠背景
    private const int COLORREF_OPTION_BG = 0x0021170F;         // オプションバー背景（わずかに濃い色）
    private const int COLORREF_TOOL_IDLE = 0x003B291E;         // ボタン通常背景
    private const int COLORREF_TOOL_HOVER = 0x00554133;        // ボタンホバー背景
    private const int COLORREF_TOOL_ACTIVE = 0x00EB6325;       // 選択中ツール/オプション背景
    private const int COLORREF_BTN_CONFIRM = 0x00567D0E;       // 確定ボタン
    private const int COLORREF_BTN_CONFIRM_HOVER = 0x00699610;
    private const int COLORREF_BTN_EDIT = 0x00EB6325;          // 編集ボタン
    private const int COLORREF_BTN_EDIT_HOVER = 0x00F6823B;
    private const int COLORREF_BTN_REFRESH = 0x00554133;       // F5更新ボタン
    private const int COLORREF_BTN_REFRESH_HOVER = 0x00695547;
    private const int COLORREF_BTN_CANCEL = 0x003B291E;        // キャンセルボタン
    private const int COLORREF_BTN_CANCEL_HOVER = 0x003C26B9;
    private const int COLORREF_MUTED_TEXT = 0x00D5C5B8;
    private const int COLORREF_DIM_FALLBACK = 0x00202020;
    private const int COLORREF_WHITE = 0x00FFFFFF;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public bool fErase;
        public RECT rcPaint;
        public bool fRestore, fIncUpdate;
        public int r0, r1, r2, r3, r4, r5, r6, r7;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public IntPtr lpszMenuName;
        public IntPtr lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LOGBRUSH
    {
        public uint lbStyle;
        public int lbColor;
        public IntPtr lbHatch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    internal static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint dwExStyle, IntPtr lpClassName, string? lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateChildControl(uint dwExStyle, string lpClassName, string? lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint crKey, byte bAlpha, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int nCmdShow);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, UIntPtr uIDEvent);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr h, IntPtr lpRect, bool erase);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr hdc, ref RECT r, IntPtr hbr);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "DrawTextW", CharSet = CharSet.Unicode)]
    private static extern int DrawText(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint format);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);
    [DllImport("gdi32.dll")] private static extern int SetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, byte[] lpBits, ref BITMAPINFOHEADER lpbmi, uint usage);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int colorref);
    [DllImport("gdi32.dll")] private static extern IntPtr CreatePen(int style, int width, int colorref);
    [DllImport("gdi32.dll")] private static extern IntPtr ExtCreatePen(uint iStyle, uint cWidth, ref LOGBRUSH plbrush, uint cStyle, IntPtr pstyle);
    [DllImport("gdi32.dll")] private static extern bool Rectangle(IntPtr hdc, int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern bool Ellipse(IntPtr hdc, int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern bool Polygon(IntPtr hdc, POINT[] apt, int cpt);
    [DllImport("gdi32.dll")] private static extern bool Polyline(IntPtr hdc, POINT[] apt, int cpt);
    [DllImport("gdi32.dll")] private static extern bool MoveToEx(IntPtr hdc, int x, int y, IntPtr lpPoint);
    [DllImport("gdi32.dll")] private static extern bool LineTo(IntPtr hdc, int x, int y);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int i);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern int SetTextColor(IntPtr hdc, int colorref);
    [DllImport("gdi32.dll")] private static extern int SaveDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool RestoreDC(IntPtr hdc, int nSavedDC);
    [DllImport("gdi32.dll")] private static extern int IntersectClipRect(IntPtr hdc, int left, int top, int right, int bottom);
    [DllImport("gdi32.dll", EntryPoint = "CreateFontW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFont(
        int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
        uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet,
        uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily,
        string pszFaceName);

    [DllImport("msimg32.dll")]
    private static extern bool AlphaBlend(
        IntPtr hdcDest, int xoriginDest, int yoriginDest, int wDest, int hDest,
        IntPtr hdcSrc, int xoriginSrc, int yoriginSrc, int wSrc, int hSrc,
        BLENDFUNCTION ftn);

    private const string OverlayClassName = "CTC_FrozenRegionSelectorOverlay";
    private const string DefaultHintText = "ドラッグで範囲を選択 • F5(長押し): 更新 • Esc / 右クリック: キャンセル";
    private const string AdjustHintText = "下のバーで注釈追加＆オプション調整可 • F5(長押し): 更新 • Enter: 確定 • Esc: キャンセル";
    private const string SimpleAdjustHintText = "枠を移動・サイズ変更可 • F5(長押し): 更新 • Enter / ダブルクリック: 確定 • Esc: キャンセル";
    private const string RefreshedFlashText = "✓ 画面を更新しました（選択範囲と注釈は保持されています）";

    private static readonly object _classLock = new();
    private static readonly SemaphoreSlim _modalGate = new(1, 1);
    private static ushort _classAtom;
    private static WndProcDelegate? _wndProcKeepAlive;

    // キャッシュ済みカーソル・ブラシ・フォント
    private static IntPtr _crossCursor;
    private static IntPtr _handCursor;
    private static IntPtr _ibeamCursor;
    private static IntPtr _moveCursor;
    private static IntPtr _sizeNwSeCursor;
    private static IntPtr _sizeNeSwCursor;
    private static IntPtr _sizeNsCursor;
    private static IntPtr _sizeWeCursor;

    private static IntPtr _badgeBgBrush;
    private static IntPtr _flashBgBrush;
    private static IntPtr _toolbarBgBrush;
    private static IntPtr _optionBgBrush;
    private static IntPtr _toolIdleBrush;
    private static IntPtr _toolHoverBrush;
    private static IntPtr _toolActiveBrush;
    private static IntPtr _btnConfirmBrush;
    private static IntPtr _btnConfirmHoverBrush;
    private static IntPtr _btnEditBrush;
    private static IntPtr _btnEditHoverBrush;
    private static IntPtr _btnRefreshBrush;
    private static IntPtr _btnRefreshHoverBrush;
    private static IntPtr _btnCancelBrush;
    private static IntPtr _btnCancelHoverBrush;
    private static IntPtr _handleFillBrush;
    private static IntPtr _dimFallbackBrush;
    private static IntPtr _uiFont;
    private static IntPtr _emojiUiFont;
    private static IntPtr _textEditFont;

    // モーダル実行中の状態
    private static int _virtX, _virtY, _virtW, _virtH;
    private static int _primaryWidth;
    private static bool _enableAnnotationsAndEdit;
    private static bool _instantConfirm;
    private static byte[]? _latestOrigBgra;
    private static IntPtr _origDc, _origBmp, _origOldBmp;
    private static IntPtr _dimDc, _dimBmp, _dimOldBmp;
    private static bool _hasSnapshotBmps;

    private static bool _hasSelection;
    private static RECT _selRect;
    private static DragMode _dragMode;
    private static POINT _startPt;
    private static POINT _currentPt;
    private static POINT _dragOriginPt;
    private static RECT _dragStartRect;
    private static POINT _hoverPt;
    private static int _hoverItemIndex = -1;

    // ツールバーレイアウト（1段目: 注釈メニュー / 2段目: 選択注釈のオプションバー / 最下段: アクションバー）
    private static RECT _annBarRect;
    private static RECT _optBarRect;
    private static RECT _actionBarRect;
    private static readonly List<ToolbarItem> _toolbarItems = [];

    // 注釈状態・ツール別オプション（Editor.razor と同じ既定値・範囲）
    private static OverlayTool _activeTool = OverlayTool.Select;
    private static string _strokeColor = "#E53935";
    private static int _strokeWidth = 3;
    private static bool _useFill;
    private static ArrowHeads _arrowHeads = ArrowHeads.End;
    private static ArrowHeadStyle _arrowHeadStyle = ArrowHeadStyle.Triangle30;
    private static string _highlightColor = "#FFEB3B";
    private static int _highlightWidth = 16;
    private static double _highlightAlpha = 0.4;
    private static bool _highlightRainbow;
    private static int _fontSize = 24;
    private static int _textFontIndex;
    private static bool _textBgEnabled;
    private static string _textBgColor = "#FFFF88";
    private static int _emojiIndex;
    private static int _emojiSize = 48;
    private static int _stepRadius = 15;
    private static string _stepCircleColor = "#8B0000";
    private static string _stepTextColor = "#FFFFFF";
    private static int _mosaicPixel = 8;

    private static readonly List<Annotation> _annotations = [];
    private static Annotation? _previewAnnotation;
    private static FreehandAnnotation? _previewFreehand;
    private static FreehandHighlightAnnotation? _previewFreehandHl;
    private static bool _isDrawingAnnotation;
    private static POINT _annStartPt;
    private static int _stepCounter = 1;
    private static IntPtr _textEditHwnd;
    private static POINT _textOriginPt;

    // F5 / マウス長押しリアルタイム更新状態
    private static bool _f5LivePreview;
    private static bool _refreshBtnHeld;
    private static long _f5StartTick;
    private static long _refreshFlashUntilTick;
    private static bool _openEditorRequested;
    private static bool _cancelled;
    private static bool _done;
    private static string _hintText = DefaultHintText;

    /// <summary>
    /// 自アプリのメインウィンドウを一時的に隠す（Minimize と違いトレイ退避フックを発火させず、
    /// RestoreAsync 時に元の表示状態・最大化状態を確実に復元する）。必ず UI スレッドで生成・破棄する。
    /// </summary>
    internal sealed class SelfWindowHideState
    {
        private readonly AppWindow? _appWindow;
        private readonly IntPtr _hwnd;
        private readonly OverlappedPresenter? _presenter;
        private readonly bool _wasVisible;
        private readonly bool _wasMaximized;

        private SelfWindowHideState(AppWindow? appWindow, IntPtr hwnd, OverlappedPresenter? presenter, bool wasVisible, bool wasMaximized)
        {
            _appWindow = appWindow;
            _hwnd = hwnd;
            _presenter = presenter;
            _wasVisible = wasVisible;
            _wasMaximized = wasMaximized;
        }

        public static Task<SelfWindowHideState> HideAsync() => MainThread.InvokeOnMainThreadAsync(() =>
        {
            var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView
                as Microsoft.UI.Xaml.Window;
            if (nativeWindow is null)
                return new SelfWindowHideState(null, IntPtr.Zero, null, false, false);

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);
            var presenter = appWindow.Presenter as OverlappedPresenter;
            var wasVisible = appWindow.IsVisible;
            var wasMaximized = presenter?.State == OverlappedPresenterState.Maximized;

            if (wasVisible)
                appWindow.Hide();

            return new SelfWindowHideState(appWindow, hwnd, presenter, wasVisible, wasMaximized);
        });

        public Task RestoreAsync() => MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (_appWindow is null || !_wasVisible)
                return;

            _appWindow.Show();
            if (_wasMaximized)
                _presenter?.Maximize();
            else if (_presenter?.State == OverlappedPresenterState.Minimized)
                _presenter.Restore();

            if (_hwnd != IntPtr.Zero)
                SetForegroundWindow(_hwnd);
        });
    }

    /// <summary>
    /// 自ウィンドウを一時退避 → 仮想スクリーン全体を撮影 → 静止画オーバーレイ上でドラッグ範囲選択
    /// （F5 / ボタン長押しリアルタイム更新・全種注釈追加＆オプション調整・編集遷移対応）→
    /// 選択矩形と最新フレームから切り出した BGRA ピクセルを返す（キャンセル時は null）。
    /// </summary>
    internal static async Task<RegionSelectionResult?> SelectRegionWithSnapshotAsync(
        string? hintText = null,
        CancellationToken cancellationToken = default,
        bool enableAnnotationsAndEdit = false,
        bool instantConfirm = false)
    {
        if (!await _modalGate.WaitAsync(0, cancellationToken))
            return null;

        SelfWindowHideState? hidden = null;
        try
        {
            hidden = await SelfWindowHideState.HideAsync();
            await Task.Delay(140, cancellationToken);

            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            int primaryW = GetSystemMetrics(SM_CXSCREEN);

            byte[]? initialBgra = CaptureRectToBgra(vx, vy, vw, vh);

            var selected = await MainThread.InvokeOnMainThreadAsync(() =>
                RunModalOverlay(vx, vy, vw, vh, primaryW, initialBgra, hintText, enableAnnotationsAndEdit, instantConfirm, cancellationToken));

            if (selected is null)
                return null;

            var (sx, sy, sw, sh, finalOrigBgra, openEditor, screenAnnotations) = selected.Value;
            var snapshotSource = finalOrigBgra ?? initialBgra;

            byte[]? cropped = null;
            if (snapshotSource is not null && vw > 0 && vh > 0)
            {
                int bx = Math.Clamp(sx - vx, 0, vw);
                int by = Math.Clamp(sy - vy, 0, vh);
                int bw = Math.Clamp(sw, 0, vw - bx);
                int bh = Math.Clamp(sh, 0, vh - by);
                if (bw > 0 && bh > 0)
                {
                    cropped = CropBgra(snapshotSource, vw, bx, by, bw, bh);
                    sx = vx + bx;
                    sy = vy + by;
                    sw = bw;
                    sh = bh;
                }
            }

            cropped ??= CaptureRectToBgra(sx, sy, sw, sh);
            if (cropped is null)
                return null;

            List<Annotation>? localAnnotations = null;
            if (screenAnnotations is { Count: > 0 })
            {
                localAnnotations = new List<Annotation>(screenAnnotations.Count);
                foreach (var ann in screenAnnotations)
                {
                    var cloned = ann.Clone();
                    cloned.Translate(-sx, -sy);
                    localAnnotations.Add(cloned);
                }
            }

            if (openEditor)
            {
                // 「編集」ボタン時は注釈を焼き込まず、画像編集ページで再編集可能なオブジェクトとして渡す
                return new RegionSelectionResult(sx, sy, sw, sh, cropped, OpenEditor: true, Annotations: localAnnotations);
            }

            if (localAnnotations is { Count: > 0 })
            {
                cropped = BakeAnnotationsIntoCroppedBgra(cropped, sw, sh, localAnnotations);
            }

            return new RegionSelectionResult(sx, sy, sw, sh, cropped, OpenEditor: false, Annotations: null);
        }
        finally
        {
            if (hidden is not null)
            {
                try { await hidden.RestoreAsync(); }
                catch { }
            }
            _modalGate.Release();
        }
    }

    internal static byte[]? CaptureRectToBgra(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return null;

        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr old = IntPtr.Zero;

        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return null;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
                return null;
            hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (hBitmap == IntPtr.Zero)
                return null;

            old = SelectObject(memDc, hBitmap);
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, x, y, SRCCOPY | CAPTUREBLT))
                return null;

            SelectObject(memDc, old);
            old = IntPtr.Zero;

            var header = CreateTopDownHeader(width, height);
            var pixels = new byte[width * height * 4];
            if (GetDIBits(memDc, hBitmap, 0, (uint)height, pixels, ref header, DIB_RGB_COLORS) == 0)
                return null;

            for (int i = 3; i < pixels.Length; i += 4)
                pixels[i] = 255;

            return pixels;
        }
        finally
        {
            if (old != IntPtr.Zero && memDc != IntPtr.Zero)
                SelectObject(memDc, old);
            if (hBitmap != IntPtr.Zero)
                DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero)
                DeleteDC(memDc);
            if (screenDc != IntPtr.Zero)
                ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    internal static async Task<byte[]> EncodeBgraToPngAsync(byte[] bgra, int width, int height)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            (uint)width, (uint)height,
            96, 96,
            bgra);
        await encoder.FlushAsync();

        output.Seek(0);
        var buffer = await output.ReadAsync(
            new Windows.Storage.Streams.Buffer((uint)output.Size),
            (uint)output.Size,
            InputStreamOptions.None);
        return buffer.ToArray();
    }

    private static byte[] BakeAnnotationsIntoCroppedBgra(
        byte[] croppedBgra, int width, int height, IReadOnlyList<Annotation> localAnnotations)
    {
        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBmp = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return croppedBgra;
            memDc = CreateCompatibleDC(screenDc);
            hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (memDc == IntPtr.Zero || hBitmap == IntPtr.Zero)
                return croppedBgra;

            var header = CreateTopDownHeader(width, height);
            SetDIBits(screenDc, hBitmap, 0, (uint)height, croppedBgra, ref header, DIB_RGB_COLORS);
            oldBmp = SelectObject(memDc, hBitmap);

            DrawAnnotationsOnDc(memDc, localAnnotations, 0, 0, width, height, croppedBgra, width, height, 0, 0);

            SelectObject(memDc, oldBmp);
            oldBmp = IntPtr.Zero;

            var baked = new byte[width * height * 4];
            if (GetDIBits(memDc, hBitmap, 0, (uint)height, baked, ref header, DIB_RGB_COLORS) == 0)
                return croppedBgra;

            for (int i = 3; i < baked.Length; i += 4)
                baked[i] = 255;

            return baked;
        }
        finally
        {
            if (oldBmp != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldBmp);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static BITMAPINFOHEADER CreateTopDownHeader(int width, int height) => new()
    {
        biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
        biWidth = width,
        biHeight = -height,
        biPlanes = 1,
        biBitCount = 32,
        biCompression = BI_RGB,
    };

    private static byte[] CropBgra(byte[] src, int srcWidth, int x, int y, int width, int height)
    {
        var dst = new byte[width * height * 4];
        int srcStride = srcWidth * 4;
        int dstStride = width * 4;
        for (int row = 0; row < height; row++)
            System.Buffer.BlockCopy(src, (y + row) * srcStride + x * 4, dst, row * dstStride, dstStride);
        return dst;
    }

    private static byte[] CreateDimmedCopy(byte[] src)
    {
        var dst = new byte[src.Length];
        for (int i = 0; i < src.Length; i += 4)
        {
            dst[i] = (byte)(src[i] * 55 / 100);
            dst[i + 1] = (byte)(src[i + 1] * 55 / 100);
            dst[i + 2] = (byte)(src[i + 2] * 55 / 100);
            dst[i + 3] = 255;
        }
        return dst;
    }

    private static ushort EnsureClassRegistered()
    {
        lock (_classLock)
        {
            if (_classAtom != 0)
                return _classAtom;

            if (_crossCursor == IntPtr.Zero) _crossCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_CROSS);
            if (_handCursor == IntPtr.Zero) _handCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_HAND);
            if (_ibeamCursor == IntPtr.Zero) _ibeamCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_IBEAM);
            if (_moveCursor == IntPtr.Zero) _moveCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_SIZEALL);
            if (_sizeNwSeCursor == IntPtr.Zero) _sizeNwSeCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_SIZENWSE);
            if (_sizeNeSwCursor == IntPtr.Zero) _sizeNeSwCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_SIZENESW);
            if (_sizeNsCursor == IntPtr.Zero) _sizeNsCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_SIZENS);
            if (_sizeWeCursor == IntPtr.Zero) _sizeWeCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_SIZEWE);

            if (_badgeBgBrush == IntPtr.Zero) _badgeBgBrush = CreateSolidBrush(COLORREF_BADGE_BG);
            if (_flashBgBrush == IntPtr.Zero) _flashBgBrush = CreateSolidBrush(COLORREF_FLASH_BG);
            if (_toolbarBgBrush == IntPtr.Zero) _toolbarBgBrush = CreateSolidBrush(COLORREF_TOOLBAR_BG);
            if (_optionBgBrush == IntPtr.Zero) _optionBgBrush = CreateSolidBrush(COLORREF_OPTION_BG);
            if (_toolIdleBrush == IntPtr.Zero) _toolIdleBrush = CreateSolidBrush(COLORREF_TOOL_IDLE);
            if (_toolHoverBrush == IntPtr.Zero) _toolHoverBrush = CreateSolidBrush(COLORREF_TOOL_HOVER);
            if (_toolActiveBrush == IntPtr.Zero) _toolActiveBrush = CreateSolidBrush(COLORREF_TOOL_ACTIVE);
            if (_btnConfirmBrush == IntPtr.Zero) _btnConfirmBrush = CreateSolidBrush(COLORREF_BTN_CONFIRM);
            if (_btnConfirmHoverBrush == IntPtr.Zero) _btnConfirmHoverBrush = CreateSolidBrush(COLORREF_BTN_CONFIRM_HOVER);
            if (_btnEditBrush == IntPtr.Zero) _btnEditBrush = CreateSolidBrush(COLORREF_BTN_EDIT);
            if (_btnEditHoverBrush == IntPtr.Zero) _btnEditHoverBrush = CreateSolidBrush(COLORREF_BTN_EDIT_HOVER);
            if (_btnRefreshBrush == IntPtr.Zero) _btnRefreshBrush = CreateSolidBrush(COLORREF_BTN_REFRESH);
            if (_btnRefreshHoverBrush == IntPtr.Zero) _btnRefreshHoverBrush = CreateSolidBrush(COLORREF_BTN_REFRESH_HOVER);
            if (_btnCancelBrush == IntPtr.Zero) _btnCancelBrush = CreateSolidBrush(COLORREF_BTN_CANCEL);
            if (_btnCancelHoverBrush == IntPtr.Zero) _btnCancelHoverBrush = CreateSolidBrush(COLORREF_BTN_CANCEL_HOVER);
            if (_handleFillBrush == IntPtr.Zero) _handleFillBrush = CreateSolidBrush(COLORREF_WHITE);
            if (_dimFallbackBrush == IntPtr.Zero) _dimFallbackBrush = CreateSolidBrush(COLORREF_DIM_FALLBACK);

            if (_uiFont == IntPtr.Zero)
            {
                _uiFont = CreateFont(
                    -13, 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                    DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, "Yu Gothic UI");
            }
            if (_emojiUiFont == IntPtr.Zero)
            {
                _emojiUiFont = CreateFont(
                    -16, 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                    DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, "Segoe UI Emoji");
            }
            if (_textEditFont == IntPtr.Zero)
            {
                _textEditFont = CreateFont(
                    -22, 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                    DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, "Yu Gothic UI");
            }

            _wndProcKeepAlive = StaticWndProc;
            IntPtr hInst = GetModuleHandle(null);
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                style = CS_HREDRAW | CS_VREDRAW | CS_DBLCLKS,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcKeepAlive),
                hInstance = hInst,
                hCursor = _crossCursor,
                hbrBackground = IntPtr.Zero,
                lpszClassName = Marshal.StringToHGlobalUni(OverlayClassName),
            };
            _classAtom = RegisterClassEx(ref wc);
            if (_classAtom == 0)
                throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastWin32Error()}");
            return _classAtom;
        }
    }

    private static void PrepareSnapshotBitmaps(byte[]? origBgra, int width, int height)
    {
        CleanupSnapshotBitmaps();
        if (origBgra is null || width <= 0 || height <= 0)
            return;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return;
        try
        {
            var header = CreateTopDownHeader(width, height);
            var dimBgra = CreateDimmedCopy(origBgra);

            _origDc = CreateCompatibleDC(screenDc);
            _origBmp = CreateCompatibleBitmap(screenDc, width, height);
            _dimDc = CreateCompatibleDC(screenDc);
            _dimBmp = CreateCompatibleBitmap(screenDc, width, height);

            if (_origDc == IntPtr.Zero || _origBmp == IntPtr.Zero || _dimDc == IntPtr.Zero || _dimBmp == IntPtr.Zero)
            {
                CleanupSnapshotBitmaps();
                return;
            }

            SetDIBits(screenDc, _origBmp, 0, (uint)height, origBgra, ref header, DIB_RGB_COLORS);
            SetDIBits(screenDc, _dimBmp, 0, (uint)height, dimBgra, ref header, DIB_RGB_COLORS);

            _origOldBmp = SelectObject(_origDc, _origBmp);
            _dimOldBmp = SelectObject(_dimDc, _dimBmp);
            _hasSnapshotBmps = true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void CleanupSnapshotBitmaps()
    {
        _hasSnapshotBmps = false;
        if (_origOldBmp != IntPtr.Zero && _origDc != IntPtr.Zero) SelectObject(_origDc, _origOldBmp);
        if (_dimOldBmp != IntPtr.Zero && _dimDc != IntPtr.Zero) SelectObject(_dimDc, _dimOldBmp);
        if (_origBmp != IntPtr.Zero) DeleteObject(_origBmp);
        if (_dimBmp != IntPtr.Zero) DeleteObject(_dimBmp);
        if (_origDc != IntPtr.Zero) DeleteDC(_origDc);
        if (_dimDc != IntPtr.Zero) DeleteDC(_dimDc);
        _origDc = _origBmp = _origOldBmp = IntPtr.Zero;
        _dimDc = _dimBmp = _dimOldBmp = IntPtr.Zero;
    }

    private static RECT BuildNormalizedRect(POINT a, POINT b) => new()
    {
        Left = Math.Clamp(Math.Min(a.X, b.X), _virtX, _virtX + _virtW),
        Top = Math.Clamp(Math.Min(a.Y, b.Y), _virtY, _virtY + _virtH),
        Right = Math.Clamp(Math.Max(a.X, b.X), _virtX, _virtX + _virtW),
        Bottom = Math.Clamp(Math.Max(a.Y, b.Y), _virtY, _virtY + _virtH),
    };

    private static bool HasValidSelectionSize(in RECT r) =>
        r.Right - r.Left >= MinSelectionPixels && r.Bottom - r.Top >= MinSelectionPixels;

    private static bool PointInRect(int x, int y, in RECT r) =>
        x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;

    private static bool NearPoint(int px, int py, int tx, int ty, int radius) =>
        Math.Abs(px - tx) <= radius && Math.Abs(py - ty) <= radius;

    private static int HexToColorRef(string? hex)
    {
        CaptureFrameOptions.TryParseHexColor(hex, out var r, out var g, out var b);
        return (b << 16) | (g << 8) | r;
    }

    private static string ResolveGdiFontFace(string? cssFont)
    {
        foreach (var f in TextFonts)
        {
            if (string.Equals(f.Css, cssFont, StringComparison.OrdinalIgnoreCase))
                return f.GdiFace;
        }
        return "Yu Gothic UI";
    }

    private static bool ShouldShowOptionBar => _enableAnnotationsAndEdit && _activeTool != OverlayTool.Select;

    private static void ComputeToolbarLayout(int cw, int ch)
    {
        _toolbarItems.Clear();
        _annBarRect = default;
        _optBarRect = default;
        _actionBarRect = default;

        if (!_hasSelection || _dragMode != DragMode.None)
            return;

        int top = Math.Clamp(_selRect.Top - _virtY, 0, ch);
        int rgt = Math.Clamp(_selRect.Right - _virtX, 0, cw);
        int bot = Math.Clamp(_selRect.Bottom - _virtY, 0, ch);

        const int pad = 5;
        const int gap = 4;
        const int btnH = 28;
        int rowH = pad * 2 + btnH;

        (HitKind Kind, int W, string Label)[] actionDefs = _enableAnnotationsAndEdit
            ? [
                (HitKind.ActionRefresh, 86, "↻ F5更新"),
                (HitKind.ActionEdit, 74, "✎ 編集"),
                (HitKind.ActionConfirm, 78, "✓ 確定"),
                (HitKind.ActionCancel, 32, "✕"),
            ]
            : [
                (HitKind.ActionConfirm, 86, "✓ 確定"),
                (HitKind.ActionRefresh, 92, "↻ F5更新"),
                (HitKind.ActionCancel, 34, "✕"),
            ];
        int actionW = pad * 2 + actionDefs.Sum(d => d.W) + gap * (actionDefs.Length - 1);

        // 画像編集ページと同等の全 11 注釈ツール + 選択 + 戻す
        (HitKind Kind, int W, string Label, OverlayTool? Tool, bool EmojiFont)[] toolDefs =
        [
            (HitKind.ToolSelect, 40, "選択", OverlayTool.Select, false),
            (HitKind.ToolRect, 34, "□", OverlayTool.Rectangle, false),
            (HitKind.ToolEllipse, 34, "○", OverlayTool.Ellipse, false),
            (HitKind.ToolArrow, 34, "↗", OverlayTool.Arrow, false),
            (HitKind.ToolLine, 32, "／", OverlayTool.Line, false),
            (HitKind.ToolFreehand, 34, "✎", OverlayTool.Freehand, false),
            (HitKind.ToolFreehandHighlight, 42, "蛍筆", OverlayTool.FreehandHighlight, false),
            (HitKind.ToolHighlight, 42, "蛍枠", OverlayTool.Highlight, false),
            (HitKind.ToolText, 30, "T", OverlayTool.Text, false),
            (HitKind.ToolEmoji, 34, EmojiChoices[_emojiIndex], OverlayTool.Emoji, true),
            (HitKind.ToolStep, 34, "①", OverlayTool.Step, false),
            (HitKind.ToolMosaic, 38, "▦", OverlayTool.Mosaic, false),
            (HitKind.Undo, 34, "↶", null, false),
            (HitKind.ClearAll, 46, "全削除", null, false),
        ];
        int annW = pad * 2 + toolDefs.Sum(d => d.W) + gap * (toolDefs.Length - 1);

        // オプションバーの中身を先に計測して幅を求める
        var optEntries = ShouldShowOptionBar ? BuildOptionBarEntries() : [];
        int optW = optEntries.Count > 0
            ? pad * 2 + optEntries.Sum(e => e.W) + gap * (optEntries.Count - 1)
            : 0;

        int rowCount = !_enableAnnotationsAndEdit ? 1 : (optEntries.Count > 0 ? 3 : 2);
        int totalH = rowCount * rowH + (rowCount - 1) * 4;

        int baseY = bot + 8 + totalH <= ch - 8
            ? bot + 8
            : (top - 8 - totalH >= 56 ? top - 8 - totalH : Math.Max(56, ch - totalH - 12));

        int curY = baseY;

        if (_enableAnnotationsAndEdit)
        {
            // 1段目: 注釈オブジェクトメニュー
            int annX = Math.Clamp(rgt - annW, 8, Math.Max(8, cw - annW - 8));
            _annBarRect = new RECT { Left = annX, Top = curY, Right = annX + annW, Bottom = curY + rowH };
            int x = annX + pad;
            int y = curY + pad;
            foreach (var def in toolDefs)
            {
                bool active = def.Tool.HasValue && _activeTool == def.Tool.Value;
                _toolbarItems.Add(new ToolbarItem(
                    def.Kind, 0,
                    new RECT { Left = x, Top = y, Right = x + def.W, Bottom = y + btnH },
                    def.Label, Active: active, IsEmojiFont: def.EmojiFont));
                x += def.W + gap;
            }
            curY += rowH + 4;

            // 2段目: 選択中注釈ツールのオプションメニュー
            if (optEntries.Count > 0)
            {
                int optX = Math.Clamp(rgt - optW, 8, Math.Max(8, cw - optW - 8));
                _optBarRect = new RECT { Left = optX, Top = curY, Right = optX + optW, Bottom = curY + rowH };
                int ox = optX + pad;
                int oy = curY + pad;
                foreach (var entry in optEntries)
                {
                    RECT rc = entry.IsSwatch
                        ? new RECT { Left = ox + 1, Top = curY + (rowH - 18) / 2, Right = ox + 19, Bottom = curY + (rowH - 18) / 2 + 18 }
                        : new RECT { Left = ox, Top = oy, Right = ox + entry.W, Bottom = oy + btnH };
                    _toolbarItems.Add(new ToolbarItem(
                        entry.Kind, entry.Tag, rc, entry.Label,
                        Active: entry.Active,
                        IsSwatch: entry.IsSwatch,
                        SwatchColorRef: entry.SwatchColorRef,
                        IsEmojiFont: entry.IsEmojiFont,
                        IsLabelOnly: entry.IsLabelOnly));
                    ox += entry.W + gap;
                }
                curY += rowH + 4;
            }
        }

        // 最下段: アクションバー（右下基準に ↻ F5更新 / ✎ 編集 / ✓ 確定 / ✕）
        int actX = Math.Clamp(rgt - actionW, 8, Math.Max(8, cw - actionW - 8));
        _actionBarRect = new RECT { Left = actX, Top = curY, Right = actX + actionW, Bottom = curY + rowH };
        int ax = actX + pad;
        int ay = curY + pad;
        foreach (var def in actionDefs)
        {
            _toolbarItems.Add(new ToolbarItem(
                def.Kind, 0,
                new RECT { Left = ax, Top = ay, Right = ax + def.W, Bottom = ay + btnH },
                def.Label));
            ax += def.W + gap;
        }
    }

    private readonly record struct OptionEntry(
        HitKind Kind,
        int Tag,
        int W,
        string Label,
        bool Active = false,
        bool IsSwatch = false,
        int SwatchColorRef = 0,
        bool IsEmojiFont = false,
        bool IsLabelOnly = false);

    private static List<OptionEntry> BuildOptionBarEntries()
    {
        var list = new List<OptionEntry>();

        void AddLabel(string text, int w) =>
            list.Add(new OptionEntry(HitKind.None, 0, w, text, IsLabelOnly: true));

        void AddStrokeColors()
        {
            for (int i = 0; i < StrokePalette.Length; i++)
            {
                bool active = string.Equals(_strokeColor, StrokePalette[i].Hex, StringComparison.OrdinalIgnoreCase);
                list.Add(new OptionEntry(HitKind.OptStrokeColor, i, 20, string.Empty, Active: active, IsSwatch: true, SwatchColorRef: StrokePalette[i].ColorRef));
            }
        }

        void AddStepper(string caption, int capW, string valueText, int valW, HitKind dec, HitKind inc)
        {
            AddLabel(caption, capW);
            list.Add(new OptionEntry(dec, 0, 24, "−"));
            AddLabel(valueText, valW);
            list.Add(new OptionEntry(inc, 0, 24, "+"));
        }

        switch (_activeTool)
        {
            case OverlayTool.Rectangle:
            case OverlayTool.Ellipse:
                AddLabel(_activeTool == OverlayTool.Rectangle ? "矩形" : "楕円", 36);
                AddStrokeColors();
                AddStepper("太さ", 32, $"{_strokeWidth}px", 36, HitKind.OptWidthDec, HitKind.OptWidthInc);
                list.Add(new OptionEntry(HitKind.OptFillToggle, 0, 74, _useFill ? "☑ 塗つぶし" : "☐ 塗つぶし", Active: _useFill));
                break;

            case OverlayTool.Arrow:
                AddLabel("矢印", 34);
                AddStrokeColors();
                AddStepper("太さ", 32, $"{_strokeWidth}px", 34, HitKind.OptWidthDec, HitKind.OptWidthInc);
                list.Add(new OptionEntry(HitKind.OptArrowHeadMode, (int)ArrowHeads.End, 40, "終点", Active: _arrowHeads == ArrowHeads.End));
                list.Add(new OptionEntry(HitKind.OptArrowHeadMode, (int)ArrowHeads.Start, 40, "始点", Active: _arrowHeads == ArrowHeads.Start));
                list.Add(new OptionEntry(HitKind.OptArrowHeadMode, (int)ArrowHeads.Both, 40, "両端", Active: _arrowHeads == ArrowHeads.Both));
                list.Add(new OptionEntry(HitKind.OptArrowTipStyle, 0, 74, FormatArrowTipLabel(_arrowHeadStyle)));
                break;

            case OverlayTool.Line:
            case OverlayTool.Freehand:
                AddLabel(_activeTool == OverlayTool.Line ? "線" : "ペン", 32);
                AddStrokeColors();
                AddStepper("太さ", 32, $"{_strokeWidth}px", 36, HitKind.OptWidthDec, HitKind.OptWidthInc);
                break;

            case OverlayTool.FreehandHighlight:
                AddLabel("蛍光ペン", 54);
                list.Add(new OptionEntry(HitKind.OptRainbowToggle, 0, 44, "🌈虹", Active: _highlightRainbow));
                for (int i = 0; i < HighlightPalette.Length; i++)
                {
                    bool active = !_highlightRainbow && string.Equals(_highlightColor, HighlightPalette[i].Hex, StringComparison.OrdinalIgnoreCase);
                    list.Add(new OptionEntry(HitKind.OptHighlightColor, i, 20, string.Empty, Active: active, IsSwatch: true, SwatchColorRef: HighlightPalette[i].ColorRef));
                }
                AddStepper("太さ", 32, $"{_highlightWidth}px", 36, HitKind.OptHighlightWidthDec, HitKind.OptHighlightWidthInc);
                AddStepper("透過", 32, $"{(int)Math.Round(_highlightAlpha * 100)}%", 38, HitKind.OptAlphaDec, HitKind.OptAlphaInc);
                break;

            case OverlayTool.Highlight:
                AddLabel("ハイライト", 64);
                for (int i = 0; i < HighlightPalette.Length; i++)
                {
                    bool active = string.Equals(_highlightColor, HighlightPalette[i].Hex, StringComparison.OrdinalIgnoreCase);
                    list.Add(new OptionEntry(HitKind.OptHighlightColor, i, 20, string.Empty, Active: active, IsSwatch: true, SwatchColorRef: HighlightPalette[i].ColorRef));
                }
                AddStepper("透明度", 44, $"{(int)Math.Round(_highlightAlpha * 100)}%", 38, HitKind.OptAlphaDec, HitKind.OptAlphaInc);
                break;

            case OverlayTool.Text:
                AddLabel("文字", 34);
                AddStrokeColors();
                AddStepper("サイズ", 40, $"{_fontSize}px", 36, HitKind.OptFontSizeDec, HitKind.OptFontSizeInc);
                list.Add(new OptionEntry(HitKind.OptFontCycle, 0, 72, TextFonts[_textFontIndex].Label + " ▾"));
                list.Add(new OptionEntry(HitKind.OptTextBgToggle, 0, 56, _textBgEnabled ? "☑ 背景" : "☐ 背景", Active: _textBgEnabled));
                if (_textBgEnabled)
                {
                    for (int i = 0; i < TextBgPalette.Length; i++)
                    {
                        bool active = string.Equals(_textBgColor, TextBgPalette[i].Hex, StringComparison.OrdinalIgnoreCase);
                        list.Add(new OptionEntry(HitKind.OptTextBgColor, i, 20, string.Empty, Active: active, IsSwatch: true, SwatchColorRef: TextBgPalette[i].ColorRef));
                    }
                }
                break;

            case OverlayTool.Emoji:
                AddLabel("絵文字", 44);
                for (int i = 0; i < EmojiChoices.Length; i++)
                {
                    list.Add(new OptionEntry(HitKind.OptEmojiPick, i, 28, EmojiChoices[i], Active: i == _emojiIndex, IsEmojiFont: true));
                }
                AddStepper("サイズ", 40, $"{_emojiSize}px", 38, HitKind.OptEmojiSizeDec, HitKind.OptEmojiSizeInc);
                break;

            case OverlayTool.Step:
                AddLabel("採番", 34);
                AddStepper("大きさ", 42, $"{_stepRadius * 2}px", 38, HitKind.OptStepSizeDec, HitKind.OptStepSizeInc);
                AddLabel("背景", 32);
                for (int i = 0; i < StepBgPalette.Length; i++)
                {
                    bool active = string.Equals(_stepCircleColor, StepBgPalette[i].Hex, StringComparison.OrdinalIgnoreCase);
                    list.Add(new OptionEntry(HitKind.OptStepBgColor, i, 20, string.Empty, Active: active, IsSwatch: true, SwatchColorRef: StepBgPalette[i].ColorRef));
                }
                AddLabel("文字", 32);
                list.Add(new OptionEntry(HitKind.OptStepTextColor, 0, 30, "白", Active: string.Equals(_stepTextColor, "#FFFFFF", StringComparison.OrdinalIgnoreCase)));
                list.Add(new OptionEntry(HitKind.OptStepTextColor, 1, 30, "黒", Active: !string.Equals(_stepTextColor, "#FFFFFF", StringComparison.OrdinalIgnoreCase)));
                break;

            case OverlayTool.Mosaic:
                AddLabel("モザイク", 56);
                AddStepper("粒度", 34, $"{_mosaicPixel}px", 36, HitKind.OptMosaicDec, HitKind.OptMosaicInc);
                break;
        }

        return list;
    }

    private static string FormatArrowTipLabel(ArrowHeadStyle style) => style switch
    {
        ArrowHeadStyle.Triangle30 => "三角30°▾",
        ArrowHeadStyle.Triangle45 => "三角45°▾",
        ArrowHeadStyle.FilledCircle => "●黒丸▾",
        ArrowHeadStyle.OpenCircle => "○白丸▾",
        ArrowHeadStyle.Square => "■四角▾",
        _ => "三角30°▾",
    };

    private static int HitTestToolbarIndex(int clientX, int clientY)
    {
        if (!_hasSelection || _dragMode != DragMode.None)
            return -1;

        for (int i = 0; i < _toolbarItems.Count; i++)
        {
            if (!_toolbarItems[i].IsLabelOnly && PointInRect(clientX, clientY, _toolbarItems[i].Rect))
                return i;
        }
        return -1;
    }

    private static bool IsPointOnAnyToolbarPanel(int clientX, int clientY) =>
        PointInRect(clientX, clientY, _annBarRect)
        || PointInRect(clientX, clientY, _optBarRect)
        || PointInRect(clientX, clientY, _actionBarRect);

    private static DragMode HitTestSelectionHandle(POINT screenPt)
    {
        if (!_hasSelection)
            return DragMode.None;

        int l = _selRect.Left, t = _selRect.Top, r = _selRect.Right, b = _selRect.Bottom;
        int mx = (l + r) / 2, my = (t + b) / 2;

        if (NearPoint(screenPt.X, screenPt.Y, l, t, HandleHitRadius)) return DragMode.ResizeNW;
        if (NearPoint(screenPt.X, screenPt.Y, r, t, HandleHitRadius)) return DragMode.ResizeNE;
        if (NearPoint(screenPt.X, screenPt.Y, l, b, HandleHitRadius)) return DragMode.ResizeSW;
        if (NearPoint(screenPt.X, screenPt.Y, r, b, HandleHitRadius)) return DragMode.ResizeSE;
        if (NearPoint(screenPt.X, screenPt.Y, mx, t, HandleHitRadius)) return DragMode.ResizeN;
        if (NearPoint(screenPt.X, screenPt.Y, mx, b, HandleHitRadius)) return DragMode.ResizeS;
        if (NearPoint(screenPt.X, screenPt.Y, l, my, HandleHitRadius)) return DragMode.ResizeW;
        if (NearPoint(screenPt.X, screenPt.Y, r, my, HandleHitRadius)) return DragMode.ResizeE;
        if (PointInRect(screenPt.X, screenPt.Y, _selRect)) return DragMode.Move;
        return DragMode.None;
    }

    private static IntPtr ResolveCursor(POINT screenPt)
    {
        if (_dragMode != DragMode.None)
        {
            return _dragMode switch
            {
                DragMode.Move => _moveCursor,
                DragMode.ResizeNW or DragMode.ResizeSE => _sizeNwSeCursor,
                DragMode.ResizeNE or DragMode.ResizeSW => _sizeNeSwCursor,
                DragMode.ResizeN or DragMode.ResizeS => _sizeNsCursor,
                DragMode.ResizeE or DragMode.ResizeW => _sizeWeCursor,
                _ => _crossCursor,
            };
        }

        if (_hasSelection)
        {
            ComputeToolbarLayout(_virtW, _virtH);
            if (HitTestToolbarIndex(screenPt.X - _virtX, screenPt.Y - _virtY) >= 0)
                return _handCursor;

            if (_activeTool != OverlayTool.Select && PointInRect(screenPt.X, screenPt.Y, _selRect))
                return _activeTool == OverlayTool.Text ? _ibeamCursor : _crossCursor;

            if (_activeTool == OverlayTool.Select)
            {
                return HitTestSelectionHandle(screenPt) switch
                {
                    DragMode.Move => _moveCursor,
                    DragMode.ResizeNW or DragMode.ResizeSE => _sizeNwSeCursor,
                    DragMode.ResizeNE or DragMode.ResizeSW => _sizeNeSwCursor,
                    DragMode.ResizeN or DragMode.ResizeS => _sizeNsCursor,
                    DragMode.ResizeE or DragMode.ResizeW => _sizeWeCursor,
                    _ => _crossCursor,
                };
            }
        }

        return _crossCursor;
    }

    private static void BeginLivePreview(IntPtr hWnd)
    {
        if (_f5LivePreview)
            return;

        CommitActiveTextEdit(hWnd);

        if (_dragMode != DragMode.None)
        {
            if (_dragMode == DragMode.Create && HasValidSelectionSize(_selRect))
                _hasSelection = true;
            _dragMode = DragMode.None;
            ReleaseCapture();
        }
        if (_isDrawingAnnotation)
        {
            _isDrawingAnnotation = false;
            _previewAnnotation = null;
            _previewFreehand = null;
            _previewFreehandHl = null;
            ReleaseCapture();
        }

        _f5LivePreview = true;
        _f5StartTick = Environment.TickCount64;
        SetLayeredWindowAttributes(hWnd, 0, 0, LWA_ALPHA);
    }

    private static void CompleteLivePreview(IntPtr hWnd)
    {
        if (!_f5LivePreview)
            return;

        long elapsed = Environment.TickCount64 - _f5StartTick;
        if (elapsed < 65)
            Thread.Sleep((int)(65 - elapsed));

        var fresh = CaptureRectToBgra(_virtX, _virtY, _virtW, _virtH);
        if (fresh is not null)
        {
            _latestOrigBgra = fresh;
            PrepareSnapshotBitmaps(fresh, _virtW, _virtH);
        }

        _f5LivePreview = false;
        _refreshFlashUntilTick = Environment.TickCount64 + 1400;
        SetLayeredWindowAttributes(hWnd, 0, 255, LWA_ALPHA);
        SetWindowPos(hWnd, HWND_TOPMOST, _virtX, _virtY, _virtW, _virtH, SWP_SHOWWINDOW);
        SetForegroundWindow(hWnd);
        SetFocus(hWnd);
        InvalidateRect(hWnd, IntPtr.Zero, false);
    }

    private static void StartInlineTextEdit(IntPtr hWnd, POINT screenPt)
    {
        CommitActiveTextEdit(hWnd);

        int editH = Math.Clamp(_fontSize + 10, 28, 84);
        int editW = Math.Clamp(_fontSize * 9, 180, 420);
        int cx = Math.Clamp(screenPt.X - _virtX, 4, Math.Max(4, _virtW - editW - 4));
        int cy = Math.Clamp(screenPt.Y - _virtY, 4, Math.Max(4, _virtH - editH - 4));
        _textOriginPt = new POINT { X = _virtX + cx, Y = _virtY + cy };

        IntPtr hInst = GetModuleHandle(null);
        _textEditHwnd = CreateChildControl(
            0,
            "EDIT",
            string.Empty,
            WS_CHILD | WS_VISIBLE | WS_BORDER | ES_LEFT | ES_AUTOHSCROLL,
            cx, cy, editW, editH,
            hWnd, IntPtr.Zero, hInst, IntPtr.Zero);

        if (_textEditHwnd != IntPtr.Zero)
        {
            if (_textEditFont != IntPtr.Zero)
                DeleteObject(_textEditFont);
            _textEditFont = CreateFont(
                -_fontSize, 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, TextFonts[_textFontIndex].GdiFace);
            if (_textEditFont != IntPtr.Zero)
                SendMessage(_textEditHwnd, WM_SETFONT, _textEditFont, (IntPtr)1);
            SetFocus(_textEditHwnd);
        }
    }

    private static void CommitActiveTextEdit(IntPtr hWnd)
    {
        if (_textEditHwnd == IntPtr.Zero)
            return;

        var sb = new StringBuilder(512);
        int len = GetWindowText(_textEditHwnd, sb, sb.Capacity);
        string text = len > 0 ? sb.ToString().Trim() : string.Empty;

        DestroyWindow(_textEditHwnd);
        _textEditHwnd = IntPtr.Zero;
        SetFocus(hWnd);

        if (!string.IsNullOrEmpty(text))
        {
            _annotations.Add(new TextAnnotation
            {
                Origin = new EditorPoint(_textOriginPt.X, _textOriginPt.Y),
                Text = text,
                StrokeColor = _strokeColor,
                FontSizePx = _fontSize,
                FontFamily = TextFonts[_textFontIndex].Css,
                FillColor = _textBgEnabled ? _textBgColor : null,
            });
        }
        InvalidateRect(hWnd, IntPtr.Zero, false);
    }

    private static void CancelActiveTextEdit(IntPtr hWnd)
    {
        if (_textEditHwnd == IntPtr.Zero)
            return;
        DestroyWindow(_textEditHwnd);
        _textEditHwnd = IntPtr.Zero;
        SetFocus(hWnd);
        InvalidateRect(hWnd, IntPtr.Zero, false);
    }

    private static void UndoLastAnnotation(IntPtr hWnd)
    {
        if (_annotations.Count == 0)
            return;
        var last = _annotations[^1];
        _annotations.RemoveAt(_annotations.Count - 1);
        if (last is StepAnnotation && _stepCounter > 1)
            _stepCounter--;
        InvalidateRect(hWnd, IntPtr.Zero, false);
    }

    private static void ClearAllAnnotations(IntPtr hWnd)
    {
        CancelActiveTextEdit(hWnd);
        if (_annotations.Count == 0 && _previewAnnotation is null)
            return;
        _annotations.Clear();
        _previewAnnotation = null;
        _previewFreehand = null;
        _previewFreehandHl = null;
        _stepCounter = 1;
        InvalidateRect(hWnd, IntPtr.Zero, false);
    }

    private static Annotation? BuildAnnotationPreview(OverlayTool tool, POINT start, POINT end)
    {
        int minX = Math.Min(start.X, end.X);
        int minY = Math.Min(start.Y, end.Y);
        int w = Math.Abs(end.X - start.X);
        int h = Math.Abs(end.Y - start.Y);
        var box = new BoundingBox(minX, minY, w, h);

        return tool switch
        {
            OverlayTool.Rectangle => new RectangleAnnotation
            {
                Box = box,
                StrokeColor = _strokeColor,
                StrokeWidth = _strokeWidth,
                FillColor = _useFill ? _strokeColor : null,
            },
            OverlayTool.Ellipse => new EllipseAnnotation
            {
                Box = box,
                StrokeColor = _strokeColor,
                StrokeWidth = _strokeWidth,
                FillColor = _useFill ? _strokeColor : null,
            },
            OverlayTool.Line => new LineAnnotation
            {
                Start = new EditorPoint(start.X, start.Y),
                End = new EditorPoint(end.X, end.Y),
                StrokeColor = _strokeColor,
                StrokeWidth = _strokeWidth,
            },
            OverlayTool.Arrow => new ArrowAnnotation
            {
                Start = new EditorPoint(start.X, start.Y),
                End = new EditorPoint(end.X, end.Y),
                StrokeColor = _strokeColor,
                StrokeWidth = _strokeWidth,
                Heads = _arrowHeads,
                HeadStyle = _arrowHeadStyle,
            },
            OverlayTool.Highlight => new HighlightAnnotation
            {
                Box = box,
                HighlightColor = _highlightColor,
                Alpha = _highlightAlpha,
                StrokeColor = _highlightColor,
            },
            OverlayTool.Mosaic => new MosaicAnnotation
            {
                Box = box,
                PixelSize = _mosaicPixel,
            },
            _ => null,
        };
    }

    private static void HandleToolbarItemClick(IntPtr hWnd, ToolbarItem item)
    {
        switch (item.Kind)
        {
            case HitKind.ActionConfirm:
                CommitActiveTextEdit(hWnd);
                if (HasValidSelectionSize(_selRect))
                {
                    _openEditorRequested = false;
                    _done = true;
                }
                break;

            case HitKind.ActionEdit:
                CommitActiveTextEdit(hWnd);
                if (HasValidSelectionSize(_selRect))
                {
                    _openEditorRequested = true;
                    _done = true;
                }
                break;

            case HitKind.ActionRefresh:
                _refreshBtnHeld = true;
                BeginLivePreview(hWnd);
                SetCapture(hWnd);
                break;

            case HitKind.ActionCancel:
                CancelActiveTextEdit(hWnd);
                _cancelled = true;
                _done = true;
                break;

            case HitKind.Undo:
                CancelActiveTextEdit(hWnd);
                UndoLastAnnotation(hWnd);
                break;

            case HitKind.ClearAll:
                ClearAllAnnotations(hWnd);
                break;

            case HitKind.ToolSelect: SelectOverlayTool(hWnd, OverlayTool.Select); break;
            case HitKind.ToolRect: SelectOverlayTool(hWnd, OverlayTool.Rectangle); break;
            case HitKind.ToolEllipse: SelectOverlayTool(hWnd, OverlayTool.Ellipse); break;
            case HitKind.ToolArrow: SelectOverlayTool(hWnd, OverlayTool.Arrow); break;
            case HitKind.ToolLine: SelectOverlayTool(hWnd, OverlayTool.Line); break;
            case HitKind.ToolFreehand: SelectOverlayTool(hWnd, OverlayTool.Freehand); break;
            case HitKind.ToolFreehandHighlight: SelectOverlayTool(hWnd, OverlayTool.FreehandHighlight); break;
            case HitKind.ToolHighlight: SelectOverlayTool(hWnd, OverlayTool.Highlight); break;
            case HitKind.ToolText: SelectOverlayTool(hWnd, OverlayTool.Text); break;
            case HitKind.ToolEmoji: SelectOverlayTool(hWnd, OverlayTool.Emoji); break;
            case HitKind.ToolStep: SelectOverlayTool(hWnd, OverlayTool.Step); break;
            case HitKind.ToolMosaic: SelectOverlayTool(hWnd, OverlayTool.Mosaic); break;

            // --- 各ツール専用オプション ---
            case HitKind.OptStrokeColor:
                if (item.Tag >= 0 && item.Tag < StrokePalette.Length)
                    _strokeColor = StrokePalette[item.Tag].Hex;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptWidthDec:
                _strokeWidth = Math.Max(1, _strokeWidth - 1);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptWidthInc:
                _strokeWidth = Math.Min(20, _strokeWidth + 1);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptFillToggle:
                _useFill = !_useFill;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptArrowHeadMode:
                _arrowHeads = (ArrowHeads)item.Tag;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptArrowTipStyle:
                _arrowHeadStyle = (ArrowHeadStyle)(((int)_arrowHeadStyle + 1) % 5);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptRainbowToggle:
                _highlightRainbow = !_highlightRainbow;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptHighlightColor:
                if (item.Tag >= 0 && item.Tag < HighlightPalette.Length)
                {
                    _highlightColor = HighlightPalette[item.Tag].Hex;
                    _highlightRainbow = false;
                }
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptHighlightWidthDec:
                _highlightWidth = Math.Max(6, _highlightWidth - 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptHighlightWidthInc:
                _highlightWidth = Math.Min(40, _highlightWidth + 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptAlphaDec:
                _highlightAlpha = Math.Max(0.10, Math.Round(_highlightAlpha - 0.10, 2));
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptAlphaInc:
                _highlightAlpha = Math.Min(1.0, Math.Round(_highlightAlpha + 0.10, 2));
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptFontSizeDec:
                _fontSize = Math.Max(10, _fontSize - 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptFontSizeInc:
                _fontSize = Math.Min(96, _fontSize + 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptFontCycle:
                _textFontIndex = (_textFontIndex + 1) % TextFonts.Length;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptTextBgToggle:
                _textBgEnabled = !_textBgEnabled;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptTextBgColor:
                if (item.Tag >= 0 && item.Tag < TextBgPalette.Length)
                    _textBgColor = TextBgPalette[item.Tag].Hex;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptEmojiPick:
                if (item.Tag >= 0 && item.Tag < EmojiChoices.Length)
                    _emojiIndex = item.Tag;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptEmojiSizeDec:
                _emojiSize = Math.Max(16, _emojiSize - 6);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptEmojiSizeInc:
                _emojiSize = Math.Min(160, _emojiSize + 6);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptStepSizeDec:
                _stepRadius = Math.Max(8, _stepRadius - 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptStepSizeInc:
                _stepRadius = Math.Min(60, _stepRadius + 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptStepBgColor:
                if (item.Tag >= 0 && item.Tag < StepBgPalette.Length)
                    _stepCircleColor = StepBgPalette[item.Tag].Hex;
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptStepTextColor:
                _stepTextColor = item.Tag == 0 ? "#FFFFFF" : "#111827";
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptMosaicDec:
                _mosaicPixel = Math.Max(2, _mosaicPixel - 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;

            case HitKind.OptMosaicInc:
                _mosaicPixel = Math.Min(32, _mosaicPixel + 2);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                break;
        }
    }

    private static void SelectOverlayTool(IntPtr hWnd, OverlayTool tool)
    {
        CommitActiveTextEdit(hWnd);
        _activeTool = tool;
        InvalidateRect(hWnd, IntPtr.Zero, false);
    }

    private static void UpdateDragGeometry(POINT pt)
    {
        int minX = _virtX, minY = _virtY, maxX = _virtX + _virtW, maxY = _virtY + _virtH;

        if (_dragMode == DragMode.Create)
        {
            _currentPt = pt;
            _selRect = BuildNormalizedRect(_startPt, _currentPt);
            return;
        }

        int dx = pt.X - _dragOriginPt.X;
        int dy = pt.Y - _dragOriginPt.Y;

        if (_dragMode == DragMode.Move)
        {
            int w = _dragStartRect.Right - _dragStartRect.Left;
            int h = _dragStartRect.Bottom - _dragStartRect.Top;
            int nl = Math.Clamp(_dragStartRect.Left + dx, minX, Math.Max(minX, maxX - w));
            int nt = Math.Clamp(_dragStartRect.Top + dy, minY, Math.Max(minY, maxY - h));
            _selRect = new RECT { Left = nl, Top = nt, Right = nl + w, Bottom = nt + h };
            return;
        }

        int l = _dragStartRect.Left;
        int t = _dragStartRect.Top;
        int r = _dragStartRect.Right;
        int b = _dragStartRect.Bottom;

        switch (_dragMode)
        {
            case DragMode.ResizeNW: l += dx; t += dy; break;
            case DragMode.ResizeN: t += dy; break;
            case DragMode.ResizeNE: r += dx; t += dy; break;
            case DragMode.ResizeE: r += dx; break;
            case DragMode.ResizeSE: r += dx; b += dy; break;
            case DragMode.ResizeS: b += dy; break;
            case DragMode.ResizeSW: l += dx; b += dy; break;
            case DragMode.ResizeW: l += dx; break;
        }

        l = Math.Clamp(l, minX, maxX);
        r = Math.Clamp(r, minX, maxX);
        t = Math.Clamp(t, minY, maxY);
        b = Math.Clamp(b, minY, maxY);

        _selRect = new RECT
        {
            Left = Math.Min(l, r),
            Top = Math.Min(t, b),
            Right = Math.Max(l, r),
            Bottom = Math.Max(t, b),
        };
    }

    private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr w, IntPtr l)
    {
        switch (msg)
        {
            case WM_SETCURSOR:
                GetCursorPos(out var curPt);
                SetCursor(ResolveCursor(curPt));
                return (IntPtr)1;

            case WM_TIMER:
                if (_refreshFlashUntilTick != 0 && Environment.TickCount64 > _refreshFlashUntilTick)
                {
                    _refreshFlashUntilTick = 0;
                    if (!_f5LivePreview)
                        InvalidateRect(hWnd, IntPtr.Zero, false);
                }
                return IntPtr.Zero;

            case WM_LBUTTONDBLCLK:
            {
                if (_hasSelection && !_f5LivePreview && _activeTool == OverlayTool.Select && HasValidSelectionSize(_selRect))
                {
                    GetCursorPos(out var pt);
                    ComputeToolbarLayout(_virtW, _virtH);
                    if (!IsPointOnAnyToolbarPanel(pt.X - _virtX, pt.Y - _virtY) && PointInRect(pt.X, pt.Y, _selRect))
                    {
                        _openEditorRequested = false;
                        _done = true;
                        return IntPtr.Zero;
                    }
                }
                return IntPtr.Zero;
            }

            case WM_LBUTTONDOWN:
            {
                if (_f5LivePreview)
                    return IntPtr.Zero;

                GetCursorPos(out var pt);
                _hoverPt = pt;
                int cx = pt.X - _virtX;
                int cy = pt.Y - _virtY;

                if (_textEditHwnd != IntPtr.Zero)
                    CommitActiveTextEdit(hWnd);

                SetFocus(hWnd);

                if (_hasSelection)
                {
                    ComputeToolbarLayout(_virtW, _virtH);
                    int idx = HitTestToolbarIndex(cx, cy);
                    if (idx >= 0)
                    {
                        HandleToolbarItemClick(hWnd, _toolbarItems[idx]);
                        return IntPtr.Zero;
                    }
                    if (IsPointOnAnyToolbarPanel(cx, cy))
                        return IntPtr.Zero;

                    // 注釈ツールが選択されているときは選択領域内で直接描画
                    if (_enableAnnotationsAndEdit && _activeTool != OverlayTool.Select)
                    {
                        if (PointInRect(pt.X, pt.Y, _selRect))
                        {
                            if (_activeTool == OverlayTool.Step)
                            {
                                _annotations.Add(new StepAnnotation
                                {
                                    Center = new EditorPoint(pt.X, pt.Y),
                                    Radius = _stepRadius,
                                    Number = _stepCounter++,
                                    CircleColor = _stepCircleColor,
                                    TextColor = _stepTextColor,
                                    StrokeColor = _stepCircleColor,
                                    StrokeWidth = 2,
                                });
                                InvalidateRect(hWnd, IntPtr.Zero, false);
                            }
                            else if (_activeTool == OverlayTool.Emoji)
                            {
                                _annotations.Add(new EmojiAnnotation
                                {
                                    Emoji = EmojiChoices[_emojiIndex],
                                    Center = new EditorPoint(pt.X, pt.Y),
                                    SizePx = _emojiSize,
                                });
                                InvalidateRect(hWnd, IntPtr.Zero, false);
                            }
                            else if (_activeTool == OverlayTool.Text)
                            {
                                StartInlineTextEdit(hWnd, pt);
                            }
                            else if (_activeTool == OverlayTool.Freehand)
                            {
                                _isDrawingAnnotation = true;
                                _previewFreehand = new FreehandAnnotation
                                {
                                    StrokeColor = _strokeColor,
                                    StrokeWidth = _strokeWidth,
                                    Points = [new EditorPoint(pt.X, pt.Y)],
                                };
                                _previewAnnotation = _previewFreehand;
                                SetCapture(hWnd);
                                InvalidateRect(hWnd, IntPtr.Zero, false);
                            }
                            else if (_activeTool == OverlayTool.FreehandHighlight)
                            {
                                _isDrawingAnnotation = true;
                                _previewFreehandHl = new FreehandHighlightAnnotation
                                {
                                    HighlightColor = _highlightColor,
                                    StrokeColor = _highlightColor,
                                    StrokeWidth = _highlightWidth,
                                    Alpha = _highlightAlpha,
                                    Rainbow = _highlightRainbow,
                                    Points = [new EditorPoint(pt.X, pt.Y)],
                                };
                                _previewAnnotation = _previewFreehandHl;
                                SetCapture(hWnd);
                                InvalidateRect(hWnd, IntPtr.Zero, false);
                            }
                            else
                            {
                                _isDrawingAnnotation = true;
                                _annStartPt = pt;
                                _previewAnnotation = BuildAnnotationPreview(_activeTool, pt, pt);
                                SetCapture(hWnd);
                                InvalidateRect(hWnd, IntPtr.Zero, false);
                            }
                        }
                        return IntPtr.Zero;
                    }

                    var hit = HitTestSelectionHandle(pt);
                    if (hit != DragMode.None)
                    {
                        _dragMode = hit;
                        _dragOriginPt = pt;
                        _dragStartRect = _selRect;
                        _hoverItemIndex = -1;
                        SetCapture(hWnd);
                        InvalidateRect(hWnd, IntPtr.Zero, false);
                        return IntPtr.Zero;
                    }
                }

                // 新規範囲ドラッグを開始（既存注釈もリセット）
                _annotations.Clear();
                _stepCounter = 1;
                _activeTool = OverlayTool.Select;
                _hasSelection = false;
                _dragMode = DragMode.Create;
                _startPt = pt;
                _currentPt = pt;
                _selRect = BuildNormalizedRect(pt, pt);
                _hoverItemIndex = -1;
                SetCapture(hWnd);
                InvalidateRect(hWnd, IntPtr.Zero, false);
                return IntPtr.Zero;
            }

            case WM_MOUSEMOVE:
            {
                if (_f5LivePreview)
                    return IntPtr.Zero;

                GetCursorPos(out _hoverPt);
                if (_isDrawingAnnotation)
                {
                    var clamped = new POINT
                    {
                        X = Math.Clamp(_hoverPt.X, _selRect.Left, _selRect.Right),
                        Y = Math.Clamp(_hoverPt.Y, _selRect.Top, _selRect.Bottom),
                    };
                    if (_previewFreehand is not null)
                    {
                        var last = _previewFreehand.Points[^1];
                        double dx = clamped.X - last.X;
                        double dy = clamped.Y - last.Y;
                        if (dx * dx + dy * dy >= 4.0)
                            _previewFreehand.Points.Add(new EditorPoint(clamped.X, clamped.Y));
                    }
                    else if (_previewFreehandHl is not null)
                    {
                        var last = _previewFreehandHl.Points[^1];
                        double dx = clamped.X - last.X;
                        double dy = clamped.Y - last.Y;
                        if (dx * dx + dy * dy >= 4.0)
                            _previewFreehandHl.Points.Add(new EditorPoint(clamped.X, clamped.Y));
                    }
                    else
                    {
                        _previewAnnotation = BuildAnnotationPreview(_activeTool, _annStartPt, clamped);
                    }
                    InvalidateRect(hWnd, IntPtr.Zero, false);
                    return IntPtr.Zero;
                }

                if (_dragMode != DragMode.None)
                {
                    UpdateDragGeometry(_hoverPt);
                }
                else if (_hasSelection)
                {
                    ComputeToolbarLayout(_virtW, _virtH);
                    _hoverItemIndex = HitTestToolbarIndex(_hoverPt.X - _virtX, _hoverPt.Y - _virtY);
                }
                else
                {
                    _hoverItemIndex = -1;
                }
                InvalidateRect(hWnd, IntPtr.Zero, false);
                return IntPtr.Zero;
            }

            case WM_LBUTTONUP:
            {
                if (_refreshBtnHeld)
                {
                    _refreshBtnHeld = false;
                    ReleaseCapture();
                    CompleteLivePreview(hWnd);
                    return IntPtr.Zero;
                }

                if (_isDrawingAnnotation)
                {
                    GetCursorPos(out var pt);
                    var clamped = new POINT
                    {
                        X = Math.Clamp(pt.X, _selRect.Left, _selRect.Right),
                        Y = Math.Clamp(pt.Y, _selRect.Top, _selRect.Bottom),
                    };
                    _isDrawingAnnotation = false;
                    ReleaseCapture();

                    if (_previewFreehand is not null)
                    {
                        if (_previewFreehand.Points.Count >= 2)
                            _annotations.Add(_previewFreehand);
                        _previewFreehand = null;
                        _previewAnnotation = null;
                    }
                    else if (_previewFreehandHl is not null)
                    {
                        if (_previewFreehandHl.Points.Count >= 2)
                            _annotations.Add(_previewFreehandHl);
                        _previewFreehandHl = null;
                        _previewAnnotation = null;
                    }
                    else
                    {
                        var finalized = BuildAnnotationPreview(_activeTool, _annStartPt, clamped);
                        if (finalized is not null)
                        {
                            var b = finalized.Bounds;
                            if (b.W >= 3 || b.H >= 3)
                                _annotations.Add(finalized);
                        }
                        _previewAnnotation = null;
                    }

                    InvalidateRect(hWnd, IntPtr.Zero, false);
                    return IntPtr.Zero;
                }

                if (_dragMode != DragMode.None)
                {
                    GetCursorPos(out var pt);
                    UpdateDragGeometry(pt);
                    var prevMode = _dragMode;
                    _dragMode = DragMode.None;
                    ReleaseCapture();

                    if (prevMode == DragMode.Create)
                    {
                        _hasSelection = HasValidSelectionSize(_selRect);
                        if (_hasSelection && _instantConfirm)
                        {
                            _openEditorRequested = false;
                            _done = true;
                            return IntPtr.Zero;
                        }
                    }
                    else
                    {
                        if (!HasValidSelectionSize(_selRect))
                            _selRect = _dragStartRect;
                        _hasSelection = HasValidSelectionSize(_selRect);
                    }

                    ComputeToolbarLayout(_virtW, _virtH);
                    _hoverItemIndex = HitTestToolbarIndex(pt.X - _virtX, pt.Y - _virtY);
                    InvalidateRect(hWnd, IntPtr.Zero, false);
                }
                return IntPtr.Zero;
            }

            case WM_RBUTTONUP:
                if (_refreshBtnHeld)
                    return IntPtr.Zero;
                CancelActiveTextEdit(hWnd);
                if (_isDrawingAnnotation)
                {
                    _isDrawingAnnotation = false;
                    _previewAnnotation = null;
                    _previewFreehand = null;
                    _previewFreehandHl = null;
                    ReleaseCapture();
                }
                if (_dragMode != DragMode.None)
                {
                    _dragMode = DragMode.None;
                    ReleaseCapture();
                }
                _cancelled = true;
                _done = true;
                return IntPtr.Zero;

            case WM_CAPTURECHANGED:
                if (_isDrawingAnnotation)
                {
                    _isDrawingAnnotation = false;
                    _previewAnnotation = null;
                    _previewFreehand = null;
                    _previewFreehandHl = null;
                    InvalidateRect(hWnd, IntPtr.Zero, false);
                }
                if (_dragMode != DragMode.None)
                {
                    if (_dragMode == DragMode.Create && HasValidSelectionSize(_selRect))
                        _hasSelection = true;
                    _dragMode = DragMode.None;
                    InvalidateRect(hWnd, IntPtr.Zero, false);
                }
                return IntPtr.Zero;

            case WM_KEYDOWN:
            {
                int vk = (int)w;
                if (vk == VK_ESCAPE)
                {
                    if (_textEditHwnd != IntPtr.Zero)
                    {
                        CancelActiveTextEdit(hWnd);
                        return IntPtr.Zero;
                    }
                    if (_dragMode != DragMode.None)
                    {
                        _dragMode = DragMode.None;
                        ReleaseCapture();
                    }
                    _cancelled = true;
                    _done = true;
                }
                else if (vk == VK_F5 && _textEditHwnd == IntPtr.Zero)
                {
                    BeginLivePreview(hWnd);
                }
                else if (vk == VK_Z && (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 && _textEditHwnd == IntPtr.Zero)
                {
                    UndoLastAnnotation(hWnd);
                }
                else if ((vk == VK_RETURN || vk == VK_SPACE) && _textEditHwnd == IntPtr.Zero && _hasSelection && HasValidSelectionSize(_selRect))
                {
                    _openEditorRequested = false;
                    _done = true;
                }
                return IntPtr.Zero;
            }

            case WM_KEYUP:
                if ((int)w == VK_F5 && _f5LivePreview && !_refreshBtnHeld)
                    CompleteLivePreview(hWnd);
                return IntPtr.Zero;

            case WM_PAINT:
            {
                IntPtr hdc = BeginPaint(hWnd, out var ps);
                try
                {
                    GetClientRect(hWnd, out var client);
                    int cw = client.Right - client.Left;
                    int ch = client.Bottom - client.Top;
                    if (cw <= 0 || ch <= 0)
                        return IntPtr.Zero;

                    IntPtr memDc = CreateCompatibleDC(hdc);
                    IntPtr memBmp = memDc != IntPtr.Zero ? CreateCompatibleBitmap(hdc, cw, ch) : IntPtr.Zero;
                    IntPtr oldBmp = (memDc != IntPtr.Zero && memBmp != IntPtr.Zero) ? SelectObject(memDc, memBmp) : IntPtr.Zero;
                    IntPtr oldFont = (memDc != IntPtr.Zero && _uiFont != IntPtr.Zero) ? SelectObject(memDc, _uiFont) : IntPtr.Zero;
                    try
                    {
                        if (memDc == IntPtr.Zero || memBmp == IntPtr.Zero)
                            return IntPtr.Zero;

                        if (_hasSnapshotBmps)
                            BitBlt(memDc, 0, 0, cw, ch, _dimDc, 0, 0, SRCCOPY);
                        else
                            FillRect(memDc, ref client, _dimFallbackBrush);

                        SetBkMode(memDc, TRANSPARENT);
                        SetTextColor(memDc, COLORREF_WHITE);

                        bool showSelection = _hasSelection || _dragMode == DragMode.Create;
                        if (showSelection)
                        {
                            int lft = Math.Clamp(_selRect.Left - _virtX, 0, cw);
                            int top = Math.Clamp(_selRect.Top - _virtY, 0, ch);
                            int rgt = Math.Clamp(_selRect.Right - _virtX, 0, cw);
                            int bot = Math.Clamp(_selRect.Bottom - _virtY, 0, ch);
                            int sw = Math.Max(0, rgt - lft);
                            int sh = Math.Max(0, bot - top);

                            if (_hasSnapshotBmps && sw > 0 && sh > 0)
                                BitBlt(memDc, lft, top, sw, sh, _origDc, lft, top, SRCCOPY);

                            if ((_annotations.Count > 0 || _previewAnnotation is not null) && sw > 0 && sh > 0)
                            {
                                int saved = SaveDC(memDc);
                                IntersectClipRect(memDc, lft, top, rgt, bot);
                                try
                                {
                                    if (_annotations.Count > 0)
                                        DrawAnnotationsOnDc(memDc, _annotations, _virtX, _virtY, cw, ch, _latestOrigBgra, _virtW, _virtH, _virtX, _virtY);
                                    if (_previewAnnotation is not null)
                                        DrawAnnotationsOnDc(memDc, [_previewAnnotation], _virtX, _virtY, cw, ch, _latestOrigBgra, _virtW, _virtH, _virtX, _virtY);
                                }
                                finally
                                {
                                    RestoreDC(memDc, saved);
                                }
                            }

                            IntPtr pen = CreatePen(PS_SOLID, 2, COLORREF_BORDER);
                            IntPtr oldP = SelectObject(memDc, pen);
                            IntPtr oldB = SelectObject(memDc, GetStockObject(NULL_BRUSH));
                            Rectangle(memDc, lft, top, rgt, bot);
                            SelectObject(memDc, oldB);
                            SelectObject(memDc, oldP);
                            DeleteObject(pen);

                            var label = _annotations.Count > 0
                                ? $"{sw} × {sh} px  •  注釈 {_annotations.Count}"
                                : $"{sw} × {sh} px";
                            int badgeW = Math.Max(110, label.Length * 9 + 20);
                            int bx = Math.Clamp(lft, 8, Math.Max(8, cw - badgeW - 8));
                            int by = top >= 32 ? top - 28 : Math.Min(ch - 28, bot + 6);
                            var badgeRect = new RECT { Left = bx, Top = by, Right = bx + badgeW, Bottom = by + 24 };
                            FillRect(memDc, ref badgeRect, _badgeBgBrush);
                            SetTextColor(memDc, COLORREF_WHITE);
                            if (_uiFont != IntPtr.Zero) SelectObject(memDc, _uiFont);
                            DrawText(memDc, label, label.Length, ref badgeRect, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);

                            if (_hasSelection && _dragMode == DragMode.None)
                            {
                                if (_activeTool == OverlayTool.Select)
                                    DrawResizeHandles(memDc, lft, top, rgt, bot);
                                ComputeToolbarLayout(cw, ch);
                                DrawFloatingToolbars(memDc);
                            }
                        }
                        else
                        {
                            int gx = _hoverPt.X - _virtX;
                            int gy = _hoverPt.Y - _virtY;
                            if (gx >= 0 && gx < cw && gy >= 0 && gy < ch)
                            {
                                IntPtr guidePen = CreatePen(PS_DOT, 1, COLORREF_GUIDE);
                                IntPtr oldP = SelectObject(memDc, guidePen);
                                MoveToEx(memDc, gx, 0, IntPtr.Zero);
                                LineTo(memDc, gx, ch);
                                MoveToEx(memDc, 0, gy, IntPtr.Zero);
                                LineTo(memDc, cw, gy);
                                SelectObject(memDc, oldP);
                                DeleteObject(guidePen);
                            }
                        }

                        DrawTopBanner(memDc, cw);
                        BitBlt(hdc, 0, 0, cw, ch, memDc, 0, 0, SRCCOPY);
                    }
                    finally
                    {
                        if (oldFont != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldFont);
                        if (oldBmp != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldBmp);
                        if (memBmp != IntPtr.Zero) DeleteObject(memBmp);
                        if (memDc != IntPtr.Zero) DeleteDC(memDc);
                    }
                }
                finally
                {
                    EndPaint(hWnd, ref ps);
                }
                return IntPtr.Zero;
            }
        }

        return DefWindowProc(hWnd, msg, w, l);
    }

    private static IntPtr CreateRoundPen(int width, int colorRef)
    {
        if (width <= 1)
            return CreatePen(PS_SOLID, 1, colorRef);
        var lb = new LOGBRUSH { lbStyle = BS_SOLID, lbColor = colorRef, lbHatch = IntPtr.Zero };
        return ExtCreatePen(PS_GEOMETRIC | PS_SOLID | PS_ENDCAP_ROUND | PS_JOIN_ROUND, (uint)width, ref lb, 0, IntPtr.Zero);
    }

    private static void DrawAnnotationsOnDc(
        IntPtr hdc,
        IReadOnlyList<Annotation> annotations,
        int originX,
        int originY,
        int canvasW,
        int canvasH,
        byte[]? sourceBgra,
        int srcW,
        int srcH,
        int srcOriginX,
        int srcOriginY)
    {
        foreach (var ann in annotations)
        {
            switch (ann)
            {
                case MosaicAnnotation mosaic:
                    DrawMosaicAnnotation(hdc, mosaic, originX, originY, canvasW, canvasH, sourceBgra, srcW, srcH, srcOriginX, srcOriginY);
                    break;

                case HighlightAnnotation hl:
                    DrawHighlightAnnotation(hdc, hl, originX, originY, canvasW, canvasH);
                    break;

                case FreehandHighlightAnnotation fhl when fhl.Points.Count >= 2:
                    DrawFreehandHighlightAnnotation(hdc, fhl, originX, originY, canvasW, canvasH);
                    break;

                case RectangleAnnotation rect:
                {
                    var nb = rect.Box.Normalized();
                    int l = (int)Math.Round(nb.X) - originX;
                    int t = (int)Math.Round(nb.Y) - originY;
                    int r = (int)Math.Round(nb.X + nb.W) - originX;
                    int b = (int)Math.Round(nb.Y + nb.H) - originY;
                    IntPtr pen = CreatePen(PS_SOLID, Math.Max(1, rect.StrokeWidth), HexToColorRef(rect.StrokeColor));
                    IntPtr fillBrush = rect.FillColor is not null ? CreateSolidBrush(HexToColorRef(rect.FillColor)) : IntPtr.Zero;
                    IntPtr oldP = SelectObject(hdc, pen);
                    IntPtr oldB = SelectObject(hdc, fillBrush != IntPtr.Zero ? fillBrush : GetStockObject(NULL_BRUSH));
                    Rectangle(hdc, l, t, r, b);
                    SelectObject(hdc, oldB);
                    SelectObject(hdc, oldP);
                    if (fillBrush != IntPtr.Zero) DeleteObject(fillBrush);
                    DeleteObject(pen);
                    break;
                }

                case EllipseAnnotation ell:
                {
                    var nb = ell.Box.Normalized();
                    int l = (int)Math.Round(nb.X) - originX;
                    int t = (int)Math.Round(nb.Y) - originY;
                    int r = (int)Math.Round(nb.X + nb.W) - originX;
                    int b = (int)Math.Round(nb.Y + nb.H) - originY;
                    IntPtr pen = CreatePen(PS_SOLID, Math.Max(1, ell.StrokeWidth), HexToColorRef(ell.StrokeColor));
                    IntPtr fillBrush = ell.FillColor is not null ? CreateSolidBrush(HexToColorRef(ell.FillColor)) : IntPtr.Zero;
                    IntPtr oldP = SelectObject(hdc, pen);
                    IntPtr oldB = SelectObject(hdc, fillBrush != IntPtr.Zero ? fillBrush : GetStockObject(NULL_BRUSH));
                    Ellipse(hdc, l, t, r, b);
                    SelectObject(hdc, oldB);
                    SelectObject(hdc, oldP);
                    if (fillBrush != IntPtr.Zero) DeleteObject(fillBrush);
                    DeleteObject(pen);
                    break;
                }

                case ArrowAnnotation arrow:
                    DrawArrowAnnotation(hdc, arrow, originX, originY);
                    break;

                case LineAnnotation line:
                {
                    int x1 = (int)Math.Round(line.Start.X) - originX;
                    int y1 = (int)Math.Round(line.Start.Y) - originY;
                    int x2 = (int)Math.Round(line.End.X) - originX;
                    int y2 = (int)Math.Round(line.End.Y) - originY;
                    IntPtr pen = CreateRoundPen(Math.Max(1, line.StrokeWidth), HexToColorRef(line.StrokeColor));
                    IntPtr oldP = SelectObject(hdc, pen);
                    MoveToEx(hdc, x1, y1, IntPtr.Zero);
                    LineTo(hdc, x2, y2);
                    SelectObject(hdc, oldP);
                    DeleteObject(pen);
                    break;
                }

                case FreehandAnnotation fh when fh.Points.Count >= 2:
                {
                    var pts = new POINT[fh.Points.Count];
                    for (int i = 0; i < fh.Points.Count; i++)
                    {
                        pts[i] = new POINT
                        {
                            X = (int)Math.Round(fh.Points[i].X) - originX,
                            Y = (int)Math.Round(fh.Points[i].Y) - originY,
                        };
                    }
                    IntPtr pen = CreateRoundPen(Math.Max(1, fh.StrokeWidth), HexToColorRef(fh.StrokeColor));
                    IntPtr oldP = SelectObject(hdc, pen);
                    Polyline(hdc, pts, pts.Length);
                    SelectObject(hdc, oldP);
                    DeleteObject(pen);
                    break;
                }

                case StepAnnotation step:
                {
                    int cx = (int)Math.Round(step.Center.X) - originX;
                    int cy = (int)Math.Round(step.Center.Y) - originY;
                    int r = Math.Max(8, (int)Math.Round(step.Radius));
                    int fontPx = Math.Clamp((int)Math.Round(r * 1.15), 11, 68);
                    IntPtr brush = CreateSolidBrush(HexToColorRef(step.CircleColor));
                    IntPtr pen = CreatePen(PS_SOLID, 2, COLORREF_WHITE);
                    IntPtr font = CreateFont(-fontPx, 0, 0, 0, FW_BOLD, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, "Yu Gothic UI");
                    IntPtr oldB = SelectObject(hdc, brush);
                    IntPtr oldP = SelectObject(hdc, pen);
                    IntPtr oldF = font != IntPtr.Zero ? SelectObject(hdc, font) : IntPtr.Zero;
                    try
                    {
                        Ellipse(hdc, cx - r, cy - r, cx + r, cy + r);
                        SetBkMode(hdc, TRANSPARENT);
                        SetTextColor(hdc, HexToColorRef(step.TextColor));
                        var rc = new RECT { Left = cx - r, Top = cy - r, Right = cx + r, Bottom = cy + r };
                        var numText = step.Number.ToString();
                        DrawText(hdc, numText, numText.Length, ref rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
                    }
                    finally
                    {
                        if (oldF != IntPtr.Zero) SelectObject(hdc, oldF);
                        if (font != IntPtr.Zero) DeleteObject(font);
                        SelectObject(hdc, oldP);
                        SelectObject(hdc, oldB);
                        DeleteObject(pen);
                        DeleteObject(brush);
                    }
                    break;
                }

                case EmojiAnnotation emoji when !string.IsNullOrEmpty(emoji.Emoji):
                {
                    int cx = (int)Math.Round(emoji.Center.X) - originX;
                    int cy = (int)Math.Round(emoji.Center.Y) - originY;
                    int size = Math.Clamp((int)Math.Round(emoji.SizePx), 12, 180);
                    int half = size / 2 + 8;
                    IntPtr font = CreateFont(-size, 0, 0, 0, FW_SEMIBOLD, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, "Segoe UI Emoji");
                    IntPtr oldF = font != IntPtr.Zero ? SelectObject(hdc, font) : IntPtr.Zero;
                    try
                    {
                        SetBkMode(hdc, TRANSPARENT);
                        SetTextColor(hdc, COLORREF_WHITE);
                        var rc = new RECT { Left = cx - half, Top = cy - half, Right = cx + half, Bottom = cy + half };
                        DrawText(hdc, emoji.Emoji, emoji.Emoji.Length, ref rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOCLIP | DT_NOPREFIX);
                    }
                    finally
                    {
                        if (oldF != IntPtr.Zero) SelectObject(hdc, oldF);
                        if (font != IntPtr.Zero) DeleteObject(font);
                    }
                    break;
                }

                case TextAnnotation txt when !string.IsNullOrEmpty(txt.Text):
                {
                    int x = (int)Math.Round(txt.Origin.X) - originX;
                    int y = (int)Math.Round(txt.Origin.Y) - originY;
                    int fontPx = Math.Clamp((int)Math.Round(txt.FontSizePx), 10, 120);
                    IntPtr font = CreateFont(
                        -fontPx, 0, 0, 0, FW_SEMIBOLD, 0, 0, 0,
                        DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, ResolveGdiFontFace(txt.FontFamily));
                    IntPtr oldF = font != IntPtr.Zero ? SelectObject(hdc, font) : IntPtr.Zero;
                    try
                    {
                        if (txt.FillColor is not null)
                        {
                            var measure = new RECT { Left = x, Top = y, Right = x + 1600, Bottom = y + 400 };
                            DrawText(hdc, txt.Text, txt.Text.Length, ref measure, DT_LEFT | DT_TOP | DT_CALCRECT | DT_NOPREFIX);
                            var bgRect = new RECT { Left = measure.Left - 4, Top = measure.Top - 2, Right = measure.Right + 4, Bottom = measure.Bottom + 2 };
                            IntPtr bgBrush = CreateSolidBrush(HexToColorRef(txt.FillColor));
                            try { FillRect(hdc, ref bgRect, bgBrush); }
                            finally { DeleteObject(bgBrush); }
                        }

                        SetBkMode(hdc, TRANSPARENT);
                        SetTextColor(hdc, HexToColorRef(txt.StrokeColor));
                        var rc = new RECT { Left = x, Top = y, Right = x + 1600, Bottom = y + 400 };
                        DrawText(hdc, txt.Text, txt.Text.Length, ref rc, DT_LEFT | DT_TOP | DT_NOCLIP | DT_NOPREFIX);
                    }
                    finally
                    {
                        if (oldF != IntPtr.Zero) SelectObject(hdc, oldF);
                        if (font != IntPtr.Zero) DeleteObject(font);
                    }
                    break;
                }
            }
        }
    }

    private static void DrawFreehandHighlightAnnotation(
        IntPtr hdc, FreehandHighlightAnnotation fhl, int originX, int originY, int canvasW, int canvasH)
    {
        var nb = fhl.Bounds;
        int strokeW = Math.Clamp(fhl.StrokeWidth, 4, 60);
        int pad = strokeW / 2 + 4;
        int bx = Math.Clamp((int)Math.Floor(nb.X) - originX - pad, 0, canvasW);
        int by = Math.Clamp((int)Math.Floor(nb.Y) - originY - pad, 0, canvasH);
        int br = Math.Clamp((int)Math.Ceiling(nb.X + nb.W) - originX + pad, 0, canvasW);
        int bb = Math.Clamp((int)Math.Ceiling(nb.Y + nb.H) - originY + pad, 0, canvasH);
        int bw = br - bx;
        int bh = bb - by;
        if (bw <= 0 || bh <= 0)
            return;

        IntPtr tmpDc = CreateCompatibleDC(hdc);
        IntPtr tmpBmp = tmpDc != IntPtr.Zero ? CreateCompatibleBitmap(hdc, bw, bh) : IntPtr.Zero;
        IntPtr oldBmp = (tmpDc != IntPtr.Zero && tmpBmp != IntPtr.Zero) ? SelectObject(tmpDc, tmpBmp) : IntPtr.Zero;
        try
        {
            if (tmpDc == IntPtr.Zero || tmpBmp == IntPtr.Zero)
                return;

            // 背景を複製して不透明描画してから AlphaBlend で戻すことで、重なりムラのない半透明蛍光ペンを実現
            BitBlt(tmpDc, 0, 0, bw, bh, hdc, bx, by, SRCCOPY);

            if (fhl.Rainbow)
            {
                int segCount = fhl.Points.Count - 1;
                for (int i = 0; i < segCount; i++)
                {
                    int colorIdx = (i * RainbowColorRefs.Length / Math.Max(1, segCount)) % RainbowColorRefs.Length;
                    IntPtr pen = CreateRoundPen(strokeW, RainbowColorRefs[colorIdx]);
                    IntPtr oldP = SelectObject(tmpDc, pen);
                    MoveToEx(tmpDc, (int)Math.Round(fhl.Points[i].X) - originX - bx, (int)Math.Round(fhl.Points[i].Y) - originY - by, IntPtr.Zero);
                    LineTo(tmpDc, (int)Math.Round(fhl.Points[i + 1].X) - originX - bx, (int)Math.Round(fhl.Points[i + 1].Y) - originY - by);
                    SelectObject(tmpDc, oldP);
                    DeleteObject(pen);
                }
            }
            else
            {
                var pts = new POINT[fhl.Points.Count];
                for (int i = 0; i < fhl.Points.Count; i++)
                {
                    pts[i] = new POINT
                    {
                        X = (int)Math.Round(fhl.Points[i].X) - originX - bx,
                        Y = (int)Math.Round(fhl.Points[i].Y) - originY - by,
                    };
                }
                IntPtr pen = CreateRoundPen(strokeW, HexToColorRef(fhl.HighlightColor));
                IntPtr oldP = SelectObject(tmpDc, pen);
                Polyline(tmpDc, pts, pts.Length);
                SelectObject(tmpDc, oldP);
                DeleteObject(pen);
            }

            var blend = new BLENDFUNCTION
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Clamp((int)Math.Round(fhl.Alpha * 255.0), 16, 240),
                AlphaFormat = 0,
            };
            AlphaBlend(hdc, bx, by, bw, bh, tmpDc, 0, 0, bw, bh, blend);
        }
        finally
        {
            if (oldBmp != IntPtr.Zero && tmpDc != IntPtr.Zero) SelectObject(tmpDc, oldBmp);
            if (tmpBmp != IntPtr.Zero) DeleteObject(tmpBmp);
            if (tmpDc != IntPtr.Zero) DeleteDC(tmpDc);
        }
    }

    private static void DrawArrowAnnotation(IntPtr hdc, ArrowAnnotation arrow, int originX, int originY)
    {
        double x1 = arrow.Start.X - originX;
        double y1 = arrow.Start.Y - originY;
        double x2 = arrow.End.X - originX;
        double y2 = arrow.End.Y - originY;
        int color = HexToColorRef(arrow.StrokeColor);
        int width = Math.Max(1, arrow.StrokeWidth);

        IntPtr pen = CreateRoundPen(width, color);
        IntPtr oldP = SelectObject(hdc, pen);
        try
        {
            double angle = Math.Atan2(y2 - y1, x2 - x1);
            double headLen = Math.Max(12.0, width * 4.2);
            double trim = arrow.HeadStyle is ArrowHeadStyle.Triangle30 or ArrowHeadStyle.Triangle45 ? headLen * 0.55 : 0.0;

            double sx = arrow.Heads is ArrowHeads.Start or ArrowHeads.Both ? x1 + Math.Cos(angle) * trim : x1;
            double sy = arrow.Heads is ArrowHeads.Start or ArrowHeads.Both ? y1 + Math.Sin(angle) * trim : y1;
            double ex = arrow.Heads is ArrowHeads.End or ArrowHeads.Both ? x2 - Math.Cos(angle) * trim : x2;
            double ey = arrow.Heads is ArrowHeads.End or ArrowHeads.Both ? y2 - Math.Sin(angle) * trim : y2;

            MoveToEx(hdc, (int)Math.Round(sx), (int)Math.Round(sy), IntPtr.Zero);
            LineTo(hdc, (int)Math.Round(ex), (int)Math.Round(ey));

            if (arrow.Heads is ArrowHeads.End or ArrowHeads.Both)
                DrawArrowTip(hdc, x2, y2, angle, width, color, arrow.HeadStyle);
            if (arrow.Heads is ArrowHeads.Start or ArrowHeads.Both)
                DrawArrowTip(hdc, x1, y1, angle + Math.PI, width, color, arrow.HeadStyle);
        }
        finally
        {
            SelectObject(hdc, oldP);
            DeleteObject(pen);
        }
    }

    private static void DrawArrowTip(
        IntPtr hdc, double tx, double ty, double angle, int width, int color, ArrowHeadStyle style)
    {
        double headLen = Math.Max(12.0, width * 4.2);
        IntPtr pen = CreatePen(PS_SOLID, Math.Max(2, width), color);
        IntPtr fillBrush = style == ArrowHeadStyle.OpenCircle
            ? CreateSolidBrush(COLORREF_WHITE)
            : CreateSolidBrush(color);
        IntPtr oldP = SelectObject(hdc, pen);
        IntPtr oldB = SelectObject(hdc, fillBrush);
        try
        {
            switch (style)
            {
                case ArrowHeadStyle.Triangle30:
                case ArrowHeadStyle.Triangle45:
                {
                    double spread = style == ArrowHeadStyle.Triangle30 ? Math.PI / 12.0 : Math.PI / 8.0;
                    var tri = new POINT[]
                    {
                        new() { X = (int)Math.Round(tx), Y = (int)Math.Round(ty) },
                        new() { X = (int)Math.Round(tx - headLen * Math.Cos(angle - spread)), Y = (int)Math.Round(ty - headLen * Math.Sin(angle - spread)) },
                        new() { X = (int)Math.Round(tx - headLen * Math.Cos(angle + spread)), Y = (int)Math.Round(ty - headLen * Math.Sin(angle + spread)) },
                    };
                    Polygon(hdc, tri, 3);
                    break;
                }

                case ArrowHeadStyle.FilledCircle:
                case ArrowHeadStyle.OpenCircle:
                {
                    int r = Math.Max(5, (int)Math.Round(width * 1.9));
                    int cx = (int)Math.Round(tx);
                    int cy = (int)Math.Round(ty);
                    Ellipse(hdc, cx - r, cy - r, cx + r, cy + r);
                    break;
                }

                case ArrowHeadStyle.Square:
                {
                    double half = Math.Max(5.0, width * 1.8);
                    double ca = Math.Cos(angle), sa = Math.Sin(angle);
                    var sq = new POINT[]
                    {
                        new() { X = (int)Math.Round(tx + (-half) * ca - (-half) * sa), Y = (int)Math.Round(ty + (-half) * sa + (-half) * ca) },
                        new() { X = (int)Math.Round(tx + (half) * ca - (-half) * sa), Y = (int)Math.Round(ty + (half) * sa + (-half) * ca) },
                        new() { X = (int)Math.Round(tx + (half) * ca - (half) * sa), Y = (int)Math.Round(ty + (half) * sa + (half) * ca) },
                        new() { X = (int)Math.Round(tx + (-half) * ca - (half) * sa), Y = (int)Math.Round(ty + (-half) * sa + (half) * ca) },
                    };
                    Polygon(hdc, sq, 4);
                    break;
                }
            }
        }
        finally
        {
            SelectObject(hdc, oldB);
            SelectObject(hdc, oldP);
            DeleteObject(fillBrush);
            DeleteObject(pen);
        }
    }

    private static void DrawHighlightAnnotation(
        IntPtr hdc, HighlightAnnotation hl, int originX, int originY, int canvasW, int canvasH)
    {
        var nb = hl.Box.Normalized();
        int l = Math.Clamp((int)Math.Round(nb.X) - originX, 0, canvasW);
        int t = Math.Clamp((int)Math.Round(nb.Y) - originY, 0, canvasH);
        int r = Math.Clamp((int)Math.Round(nb.X + nb.W) - originX, 0, canvasW);
        int b = Math.Clamp((int)Math.Round(nb.Y + nb.H) - originY, 0, canvasH);
        int w = r - l;
        int h = b - t;
        if (w <= 0 || h <= 0)
            return;

        IntPtr srcDc = CreateCompatibleDC(hdc);
        IntPtr bmp = srcDc != IntPtr.Zero ? CreateCompatibleBitmap(hdc, 1, 1) : IntPtr.Zero;
        IntPtr brush = CreateSolidBrush(HexToColorRef(hl.HighlightColor));
        IntPtr oldBmp = (srcDc != IntPtr.Zero && bmp != IntPtr.Zero) ? SelectObject(srcDc, bmp) : IntPtr.Zero;
        try
        {
            if (srcDc == IntPtr.Zero || bmp == IntPtr.Zero)
                return;
            var px = new RECT { Left = 0, Top = 0, Right = 1, Bottom = 1 };
            FillRect(srcDc, ref px, brush);
            var blend = new BLENDFUNCTION
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Clamp((int)Math.Round(hl.Alpha * 255.0), 16, 240),
                AlphaFormat = 0,
            };
            AlphaBlend(hdc, l, t, w, h, srcDc, 0, 0, 1, 1, blend);
        }
        finally
        {
            if (oldBmp != IntPtr.Zero && srcDc != IntPtr.Zero) SelectObject(srcDc, oldBmp);
            if (brush != IntPtr.Zero) DeleteObject(brush);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (srcDc != IntPtr.Zero) DeleteDC(srcDc);
        }
    }

    private static void DrawMosaicAnnotation(
        IntPtr hdc,
        MosaicAnnotation mosaic,
        int originX,
        int originY,
        int canvasW,
        int canvasH,
        byte[]? sourceBgra,
        int srcW,
        int srcH,
        int srcOriginX,
        int srcOriginY)
    {
        if (sourceBgra is null || srcW <= 0 || srcH <= 0)
            return;

        var nb = mosaic.Box.Normalized();
        int block = Math.Clamp(mosaic.PixelSize, 2, 32);
        int l = Math.Clamp((int)Math.Round(nb.X) - originX, 0, canvasW);
        int t = Math.Clamp((int)Math.Round(nb.Y) - originY, 0, canvasH);
        int r = Math.Clamp((int)Math.Round(nb.X + nb.W) - originX, 0, canvasW);
        int b = Math.Clamp((int)Math.Round(nb.Y + nb.H) - originY, 0, canvasH);
        if (r <= l || b <= t)
            return;

        for (int y = t; y < b; y += block)
        {
            int y2 = Math.Min(b, y + block);
            for (int x = l; x < r; x += block)
            {
                int x2 = Math.Min(r, x + block);
                long sumB = 0, sumG = 0, sumR = 0, count = 0;

                for (int py = y; py < y2; py++)
                {
                    int sy = py + originY - srcOriginY;
                    if (sy < 0 || sy >= srcH) continue;
                    int rowOff = sy * srcW * 4;
                    for (int px = x; px < x2; px++)
                    {
                        int sx = px + originX - srcOriginX;
                        if (sx < 0 || sx >= srcW) continue;
                        int idx = rowOff + sx * 4;
                        sumB += sourceBgra[idx];
                        sumG += sourceBgra[idx + 1];
                        sumR += sourceBgra[idx + 2];
                        count++;
                    }
                }

                if (count == 0)
                    continue;

                int avgB = (int)(sumB / count);
                int avgG = (int)(sumG / count);
                int avgR = (int)(sumR / count);
                int colorRef = (avgB << 16) | (avgG << 8) | avgR;
                IntPtr brush = CreateSolidBrush(colorRef);
                try
                {
                    var cell = new RECT { Left = x, Top = y, Right = x2, Bottom = y2 };
                    FillRect(hdc, ref cell, brush);
                }
                finally
                {
                    DeleteObject(brush);
                }
            }
        }
    }

    private static void DrawResizeHandles(IntPtr hdc, int lft, int top, int rgt, int bot)
    {
        int mx = (lft + rgt) / 2;
        int my = (top + bot) / 2;
        IntPtr pen = CreatePen(PS_SOLID, 1, COLORREF_BORDER);
        IntPtr oldP = SelectObject(hdc, pen);
        IntPtr oldB = SelectObject(hdc, _handleFillBrush);
        try
        {
            DrawSingleHandle(hdc, lft, top);
            DrawSingleHandle(hdc, mx, top);
            DrawSingleHandle(hdc, rgt, top);
            DrawSingleHandle(hdc, rgt, my);
            DrawSingleHandle(hdc, rgt, bot);
            DrawSingleHandle(hdc, mx, bot);
            DrawSingleHandle(hdc, lft, bot);
            DrawSingleHandle(hdc, lft, my);
        }
        finally
        {
            SelectObject(hdc, oldB);
            SelectObject(hdc, oldP);
            DeleteObject(pen);
        }
    }

    private static void DrawSingleHandle(IntPtr hdc, int cx, int cy) =>
        Rectangle(hdc, cx - HandleHalfSize, cy - HandleHalfSize, cx + HandleHalfSize + 1, cy + HandleHalfSize + 1);

    private static void DrawFloatingToolbars(IntPtr hdc)
    {
        SetBkMode(hdc, TRANSPARENT);

        if (_annBarRect.Right > _annBarRect.Left)
        {
            var bar = _annBarRect;
            FillRect(hdc, ref bar, _toolbarBgBrush);
        }
        if (_optBarRect.Right > _optBarRect.Left)
        {
            var bar = _optBarRect;
            FillRect(hdc, ref bar, _optionBgBrush);
        }
        if (_actionBarRect.Right > _actionBarRect.Left)
        {
            var bar = _actionBarRect;
            FillRect(hdc, ref bar, _toolbarBgBrush);
        }

        for (int i = 0; i < _toolbarItems.Count; i++)
        {
            var item = _toolbarItems[i];
            var rc = item.Rect;
            bool isHover = i == _hoverItemIndex;

            if (item.IsSwatch)
            {
                if (item.Active || isHover)
                {
                    var ring = new RECT { Left = rc.Left - 2, Top = rc.Top - 2, Right = rc.Right + 2, Bottom = rc.Bottom + 2 };
                    FillRect(hdc, ref ring, _handleFillBrush);
                }
                IntPtr swatchBrush = CreateSolidBrush(item.SwatchColorRef);
                try { FillRect(hdc, ref rc, swatchBrush); }
                finally { DeleteObject(swatchBrush); }
                continue;
            }

            if (item.IsLabelOnly)
            {
                if (_uiFont != IntPtr.Zero) SelectObject(hdc, _uiFont);
                SetTextColor(hdc, COLORREF_MUTED_TEXT);
                DrawText(hdc, item.Label, item.Label.Length, ref rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
                continue;
            }

            IntPtr bg = item.Kind switch
            {
                HitKind.ActionConfirm => isHover ? _btnConfirmHoverBrush : _btnConfirmBrush,
                HitKind.ActionEdit => isHover ? _btnEditHoverBrush : _btnEditBrush,
                HitKind.ActionRefresh => isHover ? _btnRefreshHoverBrush : _btnRefreshBrush,
                HitKind.ActionCancel => isHover ? _btnCancelHoverBrush : _btnCancelBrush,
                HitKind.ClearAll => (isHover && _annotations.Count > 0) ? _btnCancelHoverBrush : _toolIdleBrush,
                _ => item.Active
                    ? _toolActiveBrush
                    : (isHover ? _toolHoverBrush : _toolIdleBrush),
            };

            FillRect(hdc, ref rc, bg);
            IntPtr font = item.IsEmojiFont && _emojiUiFont != IntPtr.Zero ? _emojiUiFont : _uiFont;
            if (font != IntPtr.Zero) SelectObject(hdc, font);
            bool isDisabledAnnBtn = item.Kind is HitKind.Undo or HitKind.ClearAll && _annotations.Count == 0;
            SetTextColor(hdc, isDisabledAnnBtn ? COLORREF_MUTED_TEXT : COLORREF_WHITE);
            DrawText(hdc, item.Label, item.Label.Length, ref rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
        }
    }

    private static void DrawTopBanner(IntPtr hdc, int cw)
    {
        if (_uiFont != IntPtr.Zero)
            SelectObject(hdc, _uiFont);
        SetBkMode(hdc, TRANSPARENT);
        SetTextColor(hdc, COLORREF_WHITE);

        bool isFlashing = _refreshFlashUntilTick > Environment.TickCount64;
        string text = isFlashing
            ? RefreshedFlashText
            : (_hasSelection
                ? (_enableAnnotationsAndEdit ? AdjustHintText : SimpleAdjustHintText)
                : _hintText);

        int bannerW = Math.Min(cw - 32, Math.Max(460, text.Length * 12 + 32));
        int primaryCenterX = (-_virtX) + (_primaryWidth > 0 ? _primaryWidth / 2 : cw / 2);
        int bx = Math.Clamp(primaryCenterX - bannerW / 2, 16, Math.Max(16, cw - bannerW - 16));
        var bannerRect = new RECT { Left = bx, Top = 16, Right = bx + bannerW, Bottom = 48 };
        FillRect(hdc, ref bannerRect, isFlashing ? _flashBgBrush : _badgeBgBrush);
        DrawText(hdc, text, text.Length, ref bannerRect, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
    }

    private static (int x, int y, int w, int h, byte[]? latestOrigBgra, bool openEditor, List<Annotation> annotations)? RunModalOverlay(
        int vx, int vy, int vw, int vh, int primaryW, byte[]? origBgra, string? hintText, bool enableAnnotationsAndEdit, bool instantConfirm, CancellationToken ct)
    {
        _virtX = vx;
        _virtY = vy;
        _virtW = vw;
        _virtH = vh;
        _primaryWidth = primaryW;
        _enableAnnotationsAndEdit = enableAnnotationsAndEdit;
        _instantConfirm = instantConfirm;
        _latestOrigBgra = origBgra;
        _hintText = string.IsNullOrWhiteSpace(hintText) ? DefaultHintText : hintText;

        _hasSelection = false;
        _selRect = default;
        _dragMode = DragMode.None;
        _hoverItemIndex = -1;
        _annBarRect = default;
        _optBarRect = default;
        _actionBarRect = default;
        _toolbarItems.Clear();

        _activeTool = OverlayTool.Select;
        _annotations.Clear();
        _previewAnnotation = null;
        _previewFreehand = null;
        _previewFreehandHl = null;
        _isDrawingAnnotation = false;
        _stepCounter = 1;
        _textEditHwnd = IntPtr.Zero;

        _f5LivePreview = false;
        _refreshBtnHeld = false;
        _f5StartTick = 0;
        _refreshFlashUntilTick = 0;
        _openEditorRequested = false;
        _cancelled = false;
        _done = false;
        _startPt = default;
        _currentPt = default;
        GetCursorPos(out _hoverPt);

        ushort atom = EnsureClassRegistered();
        PrepareSnapshotBitmaps(origBgra, vw, vh);

        IntPtr hInst = GetModuleHandle(null);
        IntPtr hwnd = CreateWindowEx(
            WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
            (IntPtr)atom, null, WS_POPUP | WS_VISIBLE,
            vx, vy, vw, vh,
            IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            _latestOrigBgra = null;
            CleanupSnapshotBitmaps();
            throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
        }

        SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
        ShowWindow(hwnd, SW_SHOW);
        SetWindowPos(hwnd, HWND_TOPMOST, vx, vy, vw, vh, SWP_SHOWWINDOW);
        SetForegroundWindow(hwnd);
        SetFocus(hwnd);
        InvalidateRect(hwnd, IntPtr.Zero, false);

        UIntPtr timerId = SetTimer(hwnd, (UIntPtr)1, 30, IntPtr.Zero);

        byte[]? resultOrigBgra = null;
        List<Annotation> resultAnnotations = [];
        bool resultOpenEditor = false;
        try
        {
            while (!_done)
            {
                if (ct.IsCancellationRequested)
                {
                    _cancelled = true;
                    break;
                }

                if (_textEditHwnd == IntPtr.Zero && (GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0)
                {
                    _cancelled = true;
                    break;
                }

                bool f5Down = (GetAsyncKeyState(VK_F5) & 0x8000) != 0;
                bool lbtnDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
                if (_f5LivePreview)
                {
                    if (_refreshBtnHeld && !lbtnDown)
                    {
                        _refreshBtnHeld = false;
                        ReleaseCapture();
                        CompleteLivePreview(hwnd);
                    }
                    else if (!_refreshBtnHeld && !f5Down)
                    {
                        CompleteLivePreview(hwnd);
                    }
                }
                else if (f5Down && _textEditHwnd == IntPtr.Zero)
                {
                    BeginLivePreview(hwnd);
                }

                int r = GetMessage(out var msg, IntPtr.Zero, 0, 0);
                if (r == 0) { PostQuitMessage(0); break; }
                if (r < 0) break;

                if (_textEditHwnd != IntPtr.Zero && msg.hwnd == _textEditHwnd && msg.message == WM_KEYDOWN)
                {
                    int vk = (int)msg.wParam;
                    if (vk == VK_RETURN)
                    {
                        CommitActiveTextEdit(hwnd);
                        continue;
                    }
                    if (vk == VK_ESCAPE)
                    {
                        CancelActiveTextEdit(hwnd);
                        continue;
                    }
                }

                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            resultOrigBgra = _latestOrigBgra;
            resultOpenEditor = _openEditorRequested;
            resultAnnotations = _annotations.Select(a => a.Clone()).ToList();
        }
        finally
        {
            if (timerId != UIntPtr.Zero)
                KillTimer(hwnd, (UIntPtr)1);
            if (_textEditHwnd != IntPtr.Zero)
            {
                DestroyWindow(_textEditHwnd);
                _textEditHwnd = IntPtr.Zero;
            }
            if (_dragMode != DragMode.None || _isDrawingAnnotation || _refreshBtnHeld)
            {
                _dragMode = DragMode.None;
                _isDrawingAnnotation = false;
                _refreshBtnHeld = false;
                ReleaseCapture();
            }
            _f5LivePreview = false;
            _annotations.Clear();
            _previewAnnotation = null;
            _previewFreehand = null;
            _previewFreehandHl = null;
            _toolbarItems.Clear();
            ShowWindow(hwnd, SW_HIDE);
            DestroyWindow(hwnd);
            CleanupSnapshotBitmaps();
            _latestOrigBgra = null;
        }

        if (_cancelled || !_hasSelection)
            return null;

        int w = _selRect.Right - _selRect.Left;
        int h = _selRect.Bottom - _selRect.Top;
        return (w >= MinSelectionPixels && h >= MinSelectionPixels)
            ? (_selRect.Left, _selRect.Top, w, h, resultOrigBgra, resultOpenEditor, resultAnnotations)
            : null;
    }
}
