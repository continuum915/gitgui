using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>
/// Dialog plumbing only: the clipboard for "Copy details", the folder picker for "Open repository", and
/// initial focus. Dialog behaviour lives in DialogViewModel and the body view models.
/// </summary>
public partial class DialogView : UserControl
{
    public DialogView()
    {
        InitializeComponent();
    }

    private async void CopyDetails_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            try
            {
                await clipboard.SetTextAsync(text);
            }
            catch (Exception)
            {
                // The text stays selectable in the box; a busy clipboard is not worth an error dialog.
            }
        }
    }

    // The form opens the chosen folder and reports picker failures; the view only supplies the picker.
    private void Browse_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: OpenRepositoryForm form } && TopLevel.GetTopLevel(this) is { } top)
        {
            form.BrowseCommand.Execute(new Func<Task<string?>>(() => PickFolderAsync(top.StorageProvider)));
        }
    }

    // Typing goes straight into the box (the path, or a stash message), with any text selected so it can be replaced.
    private void OpenPath_OnAttached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (box.IsAttachedToVisualTree())
                {
                    box.Focus();
                    box.SelectAll();
                }
            });
        }
    }

    private void BrowseLocation_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: CreateTargetForm form } && TopLevel.GetTopLevel(this) is { } top)
        {
            form.BrowseCommand.Execute(new Func<Task<string?>>(() => PickFolderAsync(top.StorageProvider, "Choose where the repository goes")));
        }
    }

    // Focus the URL box and offer a Git URL from the clipboard; the form decides whether to take it.
    private async void CloneUrl_OnAttached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        OpenPath_OnAttached(sender, e);
        if (sender is not Control { DataContext: CloneForm form } || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        try
        {
            form.OfferClipboard(await clipboard.TryGetTextAsync());
        }
        catch (Exception)
        {
            // A busy or unreadable clipboard just means no prefill.
        }
    }

    private static async Task<string?> PickFolderAsync(IStorageProvider storage, string title = "Choose a repository folder")
    {
        var folders = await storage.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return PickedFolder.LocalPath(folders.FirstOrDefault()?.Path);
    }
}
