using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class CaptureHotkeySettingsTests
{
    [Fact]
    public void Missing_preference_uses_the_host_default()
    {
        var store = new FakeSettingsStore();

        Assert.Equal(SettingsService.PrintScreenHotkey, new SettingsService(store, SettingsService.PrintScreenHotkey).CaptureHotkey);
        Assert.Empty(new SettingsService(store).CaptureHotkey);
    }

    [Fact]
    public void Saved_shortcut_and_explicit_disable_survive_reload()
    {
        var store = new FakeSettingsStore();
        var settings = new SettingsService(store) { CaptureHotkey = "Ctrl+Shift+S" };

        Assert.Equal("Ctrl+Shift+S", new SettingsService(store, SettingsService.PrintScreenHotkey).CaptureHotkey);

        settings.CaptureHotkey = "";

        Assert.Empty(new SettingsService(store, SettingsService.PrintScreenHotkey).CaptureHotkey);
    }
}
