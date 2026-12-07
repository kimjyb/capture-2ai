using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class AppThemeSettingsTests
{
    [Fact]
    public void Missing_preference_defaults_to_indigo_teal()
    {
        var store = new FakeSettingsStore();
        var settings = new SettingsService(store);

        Assert.Equal(AppThemes.IndigoTeal, settings.UiTheme);
    }

    [Theory]
    [InlineData("indigo-teal", AppThemes.IndigoTeal)]
    [InlineData("STUDIO-SLATE", AppThemes.StudioSlate)]
    [InlineData(" fluent-light ", AppThemes.FluentLight)]
    [InlineData("Dark-Studio", AppThemes.DarkStudio)]
    [InlineData("", AppThemes.IndigoTeal)]
    [InlineData("unknown-theme", AppThemes.IndigoTeal)]
    [InlineData(null, AppThemes.IndigoTeal)]
    public void Normalize_handles_supported_case_and_unknown_values(string? input, string expected)
    {
        Assert.Equal(expected, AppThemes.Normalize(input));
    }

    [Fact]
    public void Setting_UiTheme_persists_normalized_value_and_raises_event()
    {
        var store = new FakeSettingsStore();
        var settings = new SettingsService(store);
        string? raised = null;
        settings.UiThemeChanged += t => raised = t;

        settings.UiTheme = "DARK-STUDIO";

        Assert.Equal(AppThemes.DarkStudio, raised);
        Assert.Equal(AppThemes.DarkStudio, new SettingsService(store).UiTheme);

        settings.UiTheme = "invalid";

        Assert.Equal(AppThemes.IndigoTeal, raised);
        Assert.Equal(AppThemes.IndigoTeal, new SettingsService(store).UiTheme);
    }
}
