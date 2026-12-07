using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Geometry;
using Capture2AI.Services;
using Capture2AI.Shared.Abstractions;
using Xunit;

namespace Capture2AI.Shared.Tests;

public sealed class CaptureFrameEffectsTests
{
    private static byte[] MakeSolidBgra(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = a;
        }
        return pixels;
    }

    [Fact]
    public void Apply_None_returns_original_buffer_and_dimensions()
    {
        var src = MakeSolidBgra(8, 6, 250, 240, 230);
        var options = new CaptureFrameOptions(CaptureFrameMode.None, 50, "#112233", false);

        var result = CaptureFrameEffects.Apply(src, 8, 6, options);

        Assert.Same(src, result.Pixels);
        Assert.Equal(8, result.Width);
        Assert.Equal(6, result.Height);
    }

    [Fact]
    public void Apply_Border_expands_canvas_draws_border_color_and_preserves_inner_pixels()
    {
        var src = MakeSolidBgra(12, 10, 255, 255, 255);
        // 内側左上に固有色の目印を打つ
        src[0] = 10; src[1] = 20; src[2] = 30; src[3] = 255;

        var options = new CaptureFrameOptions(CaptureFrameMode.Border, Strength: 40, ColorHex: "#3366CC", AlwaysApply: true);
        int thickness = CaptureFrameOptions.GetBorderThickness(40);

        var result = CaptureFrameEffects.Apply(src, 12, 10, options);

        Assert.Equal(12 + thickness * 2, result.Width);
        Assert.Equal(10 + thickness * 2, result.Height);

        // 上辺中央の枠線ピクセルが指定色（R=0x33, G=0x66, B=0xCC, A=255）になっていること
        int topEdgeIdx = (0 * result.Width + result.Width / 2) * 4;
        Assert.Equal(0xCC, result.Pixels[topEdgeIdx]);
        Assert.Equal(0x66, result.Pixels[topEdgeIdx + 1]);
        Assert.Equal(0x33, result.Pixels[topEdgeIdx + 2]);
        Assert.Equal(255, result.Pixels[topEdgeIdx + 3]);

        // 元画像の (0,0) が (thickness, thickness) に無劣化で配置されていること
        int innerIdx = (thickness * result.Width + thickness) * 4;
        Assert.Equal(10, result.Pixels[innerIdx]);
        Assert.Equal(20, result.Pixels[innerIdx + 1]);
        Assert.Equal(30, result.Pixels[innerIdx + 2]);
        Assert.Equal(255, result.Pixels[innerIdx + 3]);
    }

    [Fact]
    public void Apply_Shadow_expands_canvas_creates_soft_shadow_and_preserves_inner_pixels()
    {
        var src = MakeSolidBgra(20, 16, 255, 255, 255);
        src[0] = 44; src[1] = 88; src[2] = 132; src[3] = 255;

        var options = new CaptureFrameOptions(CaptureFrameMode.Shadow, Strength: 50, ColorHex: "#1E293B", AlwaysApply: true);
        var (_, _, _, pad) = CaptureFrameOptions.GetShadowParameters(50);

        var result = CaptureFrameEffects.Apply(src, 20, 16, options);

        Assert.Equal(20 + pad * 2, result.Width);
        Assert.Equal(16 + pad * 2, result.Height);

        // 元画像の (0,0) が (pad, pad) に無劣化で保持されていること
        int innerIdx = (pad * result.Width + pad) * 4;
        Assert.Equal(44, result.Pixels[innerIdx]);
        Assert.Equal(88, result.Pixels[innerIdx + 1]);
        Assert.Equal(132, result.Pixels[innerIdx + 2]);
        Assert.Equal(255, result.Pixels[innerIdx + 3]);

        // 画像直下（影が落ちる位置）に半透明の影ピクセルが生成されていること
        int belowIdx = ((pad + 16 + 3) * result.Width + (pad + 10)) * 4;
        Assert.Equal(0x3B, result.Pixels[belowIdx]);
        Assert.Equal(0x29, result.Pixels[belowIdx + 1]);
        Assert.Equal(0x1E, result.Pixels[belowIdx + 2]);
        Assert.InRange(result.Pixels[belowIdx + 3], 10, 200);

        // キャンバス最外周の四隅は影が十分減衰して透過に近いこと
        Assert.Equal(0, result.Pixels[3]);
    }

    [Fact]
    public void Premultiplied_and_straight_alpha_roundtrip_preserves_color()
    {
        var straight = new byte[] { 200, 100, 50, 128, 10, 20, 30, 255, 99, 88, 77, 0 };

        var premul = CaptureFrameEffects.ToPremultipliedBgra(straight);
        Assert.Equal(100, premul[0]);
        Assert.Equal(50, premul[1]);
        Assert.Equal(25, premul[2]);
        Assert.Equal(128, premul[3]);
        Assert.Equal(0, premul[8]);

        var restored = CaptureFrameEffects.ToStraightBgra(premul);
        Assert.InRange(restored[0], 198, 202);
        Assert.InRange(restored[1], 98, 102);
        Assert.InRange(restored[2], 48, 52);
        Assert.Equal(128, restored[3]);
        Assert.Equal(10, restored[4]);
        Assert.Equal(20, restored[5]);
        Assert.Equal(30, restored[6]);
        Assert.Equal(255, restored[7]);
    }

    [Fact]
    public void Color_normalization_and_settings_persistence_work()
    {
        Assert.Equal("#AABBCC", CaptureFrameOptions.NormalizeColorHex("#abc"));
        Assert.Equal(CaptureFrameOptions.DefaultColorHex, CaptureFrameOptions.NormalizeColorHex("invalid"));

        var store = new FakeSettingsStore();
        var settings = new SettingsService(store);

        Assert.Equal(CaptureFrameMode.None, settings.CaptureFrameMode);
        Assert.Equal(CaptureFrameOptions.DefaultStrength, settings.CaptureFrameStrength);
        Assert.Equal(CaptureFrameOptions.DefaultColorHex, settings.CaptureFrameColor);
        Assert.False(settings.CaptureFrameAlwaysApply);

        settings.CaptureFrameMode = CaptureFrameMode.Border;
        settings.CaptureFrameStrength = 180; // クランプ検証
        settings.CaptureFrameColor = "#0f172a";
        settings.CaptureFrameAlwaysApply = true;

        var reloaded = new SettingsService(store).GetCaptureFrameOptions();
        Assert.Equal(CaptureFrameMode.Border, reloaded.Mode);
        Assert.Equal(CaptureFrameOptions.MaxStrength, reloaded.Strength);
        Assert.Equal("#0F172A", reloaded.ColorHex);
        Assert.True(reloaded.AlwaysApply);
    }

    [Fact]
    public async Task Workflow_applies_frame_to_output_when_AlwaysApply_is_enabled_while_sending_raw_png_to_OCR()
    {
        var rawPng = new byte[] { 1, 2, 3, 4 };
        var decoratedPng = new byte[] { 9, 8, 7, 6, 5 };

        var settings = new SettingsService(new FakeSettingsStore())
        {
            AutoOcr = true,
            CaptureFrameMode = CaptureFrameMode.Shadow,
            CaptureFrameStrength = 60,
            CaptureFrameColor = "#112233",
            CaptureFrameAlwaysApply = true,
        };

        var ocr = new CapturingOcrBackend();
        var decorator = new StubFrameDecorator(decoratedPng);
        var historyDir = Path.Combine(Path.GetTempPath(), $"ctc-frame-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(historyDir);
        try
        {
            var history = new HistoryService(new NullThumbnailer(), new StubAppDataPaths(historyDir));
            var workflow = new CaptureWorkflowService(
                new StubTextClipboard(),
                new StubScreenCapture(rawPng),
                new StubClipboardMonitor(),
                new StubImageClipboard(),
                ocr,
                auth: null,
                history,
                settings,
                frameDecorator: decorator);

            var outcome = await workflow.RunAsync(_ => { }, delaySeconds: 0, CancellationToken.None);

            Assert.True(outcome.Success);
            Assert.Equal(1, decorator.CallCount);
            Assert.Equal(CaptureFrameMode.Shadow, decorator.LastOptions?.Mode);
            // AI OCR には枠線・影前の元画像が渡されること
            Assert.Same(rawPng, ocr.LastImage);
            // 結果の CapturedPng には装飾済み画像が、RawCapturedPng には元画像が入ること
            Assert.Same(decoratedPng, outcome.CapturedPng);
            Assert.Same(rawPng, outcome.RawCapturedPng);
        }
        finally
        {
            Directory.Delete(historyDir, recursive: true);
        }
    }

    [Fact]
    public async Task Workflow_image_only_copies_decorated_png_when_AlwaysApply_is_enabled_and_skips_when_disabled()
    {
        var rawPng = new byte[] { 10, 20, 30 };
        var decoratedPng = new byte[] { 99, 88, 77, 66 };
        var imgClip = new StubImageClipboard();
        var decorator = new StubFrameDecorator(decoratedPng);
        var settings = new SettingsService(new FakeSettingsStore())
        {
            AutoOcr = false,
            CaptureFrameMode = CaptureFrameMode.Border,
            CaptureFrameAlwaysApply = true,
        };

        var historyDir = Path.Combine(Path.GetTempPath(), $"ctc-frame-imgonly-{Guid.NewGuid():N}");
        Directory.CreateDirectory(historyDir);
        try
        {
            var history = new HistoryService(new NullThumbnailer(), new StubAppDataPaths(historyDir));
            var workflow = new CaptureWorkflowService(
                new StubTextClipboard(),
                new StubScreenCapture(rawPng),
                new StubClipboardMonitor(),
                imgClip,
                new CapturingOcrBackend(),
                auth: null,
                history,
                settings,
                frameDecorator: decorator);

            var styledOutcome = await workflow.RunAsync(_ => { }, delaySeconds: 0, CancellationToken.None);
            Assert.True(styledOutcome.Success);
            Assert.Same(decoratedPng, imgClip.LastCopied);
            Assert.Same(decoratedPng, styledOutcome.CapturedPng);
            Assert.Same(rawPng, styledOutcome.RawCapturedPng);

            // AlwaysApply をオフにするとデコーダは呼ばれず元画像がコピーされる
            settings.CaptureFrameAlwaysApply = false;
            var rawOutcome = await workflow.RunAsync(_ => { }, delaySeconds: 0, CancellationToken.None);
            Assert.True(rawOutcome.Success);
            Assert.Equal(1, decorator.CallCount);
            Assert.Same(rawPng, imgClip.LastCopied);
            Assert.Same(rawPng, rawOutcome.CapturedPng);
        }
        finally
        {
            Directory.Delete(historyDir, recursive: true);
        }
    }

    [Fact]
    public async Task Workflow_OpenEditor_skips_OCR_translates_annotations_for_frame_and_loads_into_EditorSession()
    {
        var rawPng = new byte[] { 1, 2, 3, 4 };
        var decoratedPng = new byte[] { 5, 6, 7, 8, 9 };
        var rectAnn = new RectangleAnnotation { Box = new BoundingBox(10, 20, 50, 30), StrokeColor = "#E53935" };
        var stepAnn = new StepAnnotation { Center = new Point(40, 50), Number = 2, Radius = 15 };

        var settings = new SettingsService(new FakeSettingsStore())
        {
            AutoOcr = true,
            CaptureFrameMode = CaptureFrameMode.Border,
            CaptureFrameStrength = 40,
            CaptureFrameAlwaysApply = true,
        };
        var expectedOffset = settings.GetCaptureFrameOptions().GetContentOffset();
        Assert.True(expectedOffset.OffsetX > 0);

        var ocr = new CapturingOcrBackend();
        var decorator = new StubFrameDecorator(decoratedPng);
        var capture = new StubRegionOptionsCapture(new RegionCaptureResult(rawPng, OpenEditor: true, Annotations: [rectAnn, stepAnn]));

        var historyDir = Path.Combine(Path.GetTempPath(), $"ctc-open-editor-{Guid.NewGuid():N}");
        Directory.CreateDirectory(historyDir);
        try
        {
            var history = new HistoryService(new NullThumbnailer(), new StubAppDataPaths(historyDir));
            var workflow = new CaptureWorkflowService(
                new StubTextClipboard(),
                capture,
                new StubClipboardMonitor(),
                new StubImageClipboard(),
                ocr,
                auth: null,
                history,
                settings,
                frameDecorator: decorator);

            var outcome = await workflow.RunAsync(_ => { }, delaySeconds: 0, CancellationToken.None);

            Assert.True(outcome.Success);
            Assert.True(outcome.OpenEditor);
            Assert.Null(ocr.LastImage); // 編集ボタン時は OCR を実行せず即遷移
            Assert.Same(decoratedPng, outcome.CapturedPng);
            Assert.NotNull(outcome.Annotations);
            Assert.Equal(2, outcome.Annotations!.Count);

            var movedRect = Assert.IsType<RectangleAnnotation>(outcome.Annotations[0]);
            Assert.Equal(10 + expectedOffset.OffsetX, movedRect.Box.X);
            Assert.Equal(20 + expectedOffset.OffsetY, movedRect.Box.Y);

            // EditorSessionService へ引き継ぐと注釈と採番カウンタがそのまま反映される
            var session = new EditorSessionService();
            session.Load(outcome.CapturedPng!, "Capture", outcome.Annotations);
            var tab = session.ConsumePendingIntoTab();
            Assert.NotNull(tab);
            Assert.Equal(2, tab!.Document.Annotations.Count);
            Assert.Equal(3, tab.Document.StepCounter);
        }
        finally
        {
            Directory.Delete(historyDir, recursive: true);
        }
    }

    [Fact]
    public async Task Workflow_InstantCopy_passes_mode_copies_image_directly_and_skips_OCR()
    {
        var store = new FakeSettingsStore();
        var settings = new SettingsService(store);
        Assert.Equal(RegionCaptureMode.Annotate, settings.RegionCaptureMode);

        settings.AutoOcr = true;
        settings.RegionCaptureMode = RegionCaptureMode.InstantCopy;
        Assert.Equal(RegionCaptureMode.InstantCopy, new SettingsService(store).RegionCaptureMode);

        var rawPng = new byte[] { 7, 8, 9, 10 };
        var imgClip = new StubImageClipboard();
        var ocr = new CapturingOcrBackend();
        var capture = new StubRegionOptionsCapture(new RegionCaptureResult(rawPng));

        var historyDir = Path.Combine(Path.GetTempPath(), $"ctc-instant-copy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(historyDir);
        try
        {
            var history = new HistoryService(new NullThumbnailer(), new StubAppDataPaths(historyDir));
            var workflow = new CaptureWorkflowService(
                new StubTextClipboard(),
                capture,
                new StubClipboardMonitor(),
                imgClip,
                ocr,
                auth: null,
                history,
                settings);

            var outcome = await workflow.RunAsync(_ => { }, delaySeconds: 0, CancellationToken.None);

            Assert.True(outcome.Success);
            Assert.True(outcome.ImageOnly);
            Assert.False(outcome.OpenEditor);
            Assert.Equal(RegionCaptureMode.InstantCopy, capture.LastMode);
            Assert.Null(ocr.LastImage); // 直接コピーモードでは OCR を実行しない
            Assert.Same(rawPng, imgClip.LastCopied);
            Assert.Same(rawPng, outcome.CapturedPng);
        }
        finally
        {
            Directory.Delete(historyDir, recursive: true);
        }
    }

    private sealed class StubRegionOptionsCapture(RegionCaptureResult result) : IScreenCaptureService
    {
        public RegionCaptureMode? LastMode { get; private set; }
        public Task<byte[]?> CaptureRegionAsync(CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(result.Png);
        public Task<RegionCaptureResult?> CaptureRegionWithOptionsAsync(CancellationToken cancellationToken = default) => Task.FromResult<RegionCaptureResult?>(result);
        public Task<RegionCaptureResult?> CaptureRegionWithOptionsAsync(RegionCaptureMode mode, CancellationToken cancellationToken = default)
        {
            LastMode = mode;
            return Task.FromResult<RegionCaptureResult?>(result);
        }
        public Task<byte[]?> CaptureFullScreenAsync(CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(null);
        public Task<byte[]?> CaptureForegroundWindowAsync(CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(null);
    }

    private sealed class StubFrameDecorator(byte[] output) : IImageFrameDecorator
    {
        public int CallCount { get; private set; }
        public CaptureFrameOptions? LastOptions { get; private set; }

        public Task<byte[]> ApplyAsync(byte[] png, CaptureFrameOptions options, CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastOptions = options;
            return Task.FromResult(output);
        }
    }

    private sealed class CapturingOcrBackend : IOcrBackend
    {
        public byte[]? LastImage { get; private set; }

        public Task<string> ExtractTextAsync(byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        {
            LastImage = pngImage;
            return Task.FromResult("Hello");
        }

        public Task<string> AnalyzeImageAsync(byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
            => Task.FromResult("# Analysis");

        public Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken cancellationToken = default)
            => Task.FromResult(text);

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class StubScreenCapture(byte[] png) : IScreenCaptureService
    {
        public Task<byte[]?> CaptureRegionAsync(CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(png);
        public Task<byte[]?> CaptureFullScreenAsync(CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(png);
        public Task<byte[]?> CaptureForegroundWindowAsync(CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(png);
    }

    private sealed class StubTextClipboard : ITextClipboard
    {
        public Task SetTextAsync(string text) => Task.CompletedTask;
        public Task<string?> GetTextAsync() => Task.FromResult<string?>(null);
    }

    private sealed class StubImageClipboard : IImageClipboardService
    {
        public byte[]? LastCopied { get; private set; }
        public Task<bool> SetImageAsync(byte[] pngBytes) { LastCopied = pngBytes; return Task.FromResult(true); }
        public Task<byte[]?> GetImageAsync() => Task.FromResult(LastCopied);
    }

    private sealed class StubClipboardMonitor : IClipboardMonitor
    {
        public void Start() { }
        public void Stop() { }
        public void SuppressNextText(string text) { }
        public void MarkImageSeen(byte[] pngBytes) { }
        public void PauseImageCapture() { }
        public void ResumeImageCapture() { }
    }

    private sealed class StubAppDataPaths(string dir) : IAppDataPaths
    {
        public string AppDataDirectory => dir;
    }

    private sealed class NullThumbnailer : IImageThumbnailer
    {
        public Task<byte[]?> CreateThumbnailAsync(byte[] pngBytes, int maxWidth) => Task.FromResult<byte[]?>(null);
    }
}
