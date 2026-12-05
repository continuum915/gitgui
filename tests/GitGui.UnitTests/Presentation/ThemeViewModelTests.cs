using Avalonia.Styling;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class ThemeViewModelTests
{
    private readonly Ui _ui = new();

    [Fact]
    public async Task Loading_applies_the_saved_theme_without_saving_it_again()
    {
        _ui.H.Git.State = new AppState(null, []) { Settings = new AppSettings { Theme = ThemePreference.Dark } };

        await _ui.Theme.LoadAsync();

        Assert.Equal(ThemePreference.Dark, _ui.Theme.Preference);
        Assert.Equal(ThemeVariant.Dark, _ui.Theme.Variant);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Fact]
    public async Task Choosing_a_theme_after_loading_saves_it()
    {
        await _ui.Theme.LoadAsync();

        _ui.Theme.Preference = ThemePreference.Light;

        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count == 1);
        Assert.Equal(ThemePreference.Light, _ui.H.Git.SavedStates[0].Settings!.Theme);
    }

    [Fact]
    public void A_choice_made_before_loading_is_applied_but_not_saved_over_the_file()
    {
        _ui.Theme.Preference = ThemePreference.Dark;

        Assert.Equal(ThemeVariant.Dark, _ui.Theme.Variant);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Theory]
    [InlineData(ThemePreference.System, "Default")]
    [InlineData(ThemePreference.Dark, "Dark")]
    [InlineData(ThemePreference.Light, "Light")]
    public void Each_choice_maps_to_a_theme_variant(ThemePreference preference, string variant)
    {
        _ui.Theme.Preference = preference;

        Assert.Equal(variant, _ui.Theme.Variant.Key.ToString());
    }

    [Fact]
    public async Task A_failed_save_shows_a_warning()
    {
        await _ui.Theme.LoadAsync();
        _ui.H.Git.SaveFailure = new IOException("read-only");

        _ui.Theme.Preference = ThemePreference.Dark;

        await Ui.UntilAsync(() => _ui.State.Warning is not null);
        Assert.Contains("read-only", _ui.State.Warning);
    }

    [Fact]
    public void Choices_are_system_dark_light_in_that_order()
    {
        Assert.Equal([ThemePreference.System, ThemePreference.Dark, ThemePreference.Light], _ui.Theme.Choices);
    }
}
