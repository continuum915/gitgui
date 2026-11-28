using System.Diagnostics;
using GitGui.Application.Abstractions;

namespace GitGui.Infrastructure.Platform;

/// <summary>
/// Opens folders in Explorer on Windows (the desktop's file manager elsewhere). The path goes over as a single argument,
/// never through a shell, so spaces and commas in folder names are safe.
/// </summary>
public sealed class SystemFileExplorer : IFileExplorer
{
    public void OpenFolder(string path)
    {
        // Explorer opens "Documents" instead of failing when it is given a folder that is gone.
        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException($"The folder {path} does not exist.");
        }

        var program = OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        start.ArgumentList.Add(Path.GetFullPath(path));
        using var process = Process.Start(start);
    }
}
