using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace GitGui.App.Views;

/// <summary>The switch dialog's body; code-behind only copies a URL form to the clipboard.</summary>
public partial class IdentitySwitchView : UserControl
{
    public IdentitySwitchView()
    {
        InitializeComponent();
    }

    private async void CopyUrl_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            try
            {
                await clipboard.SetTextAsync(text);
            }
            catch (Exception)
            {
                // The form stays selectable; a busy clipboard is not worth an error.
            }
        }
    }
}
