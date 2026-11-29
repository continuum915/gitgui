namespace GitGui.App.Views;

/// <summary>The local path of a folder the system picker returned.</summary>
public static class PickedFolder
{
    /// <summary>
    /// The folder's path, or null when it has none on this computer (a virtual or remote location). A drive root can come
    /// back as a relative URI ("J:"), which has no <see cref="Uri.LocalPath"/>; its text is the path, and the dialogs read
    /// a bare drive as that drive's root.
    /// </summary>
    public static string? LocalPath(Uri? uri) => uri switch
    {
        null => null,
        { IsAbsoluteUri: false } relative => relative.OriginalString is { Length: > 0 } text ? text : null,
        { IsFile: true } file => file.LocalPath,
        _ => null
    };
}
