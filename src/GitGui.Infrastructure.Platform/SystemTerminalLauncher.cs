using System.Diagnostics;
using GitGui.Application.Abstractions;

namespace GitGui.Infrastructure.Platform;

/// <summary>
/// Opens a terminal in a folder. On Windows: Windows Terminal when it is installed, else PowerShell 7, else Windows
/// PowerShell (always present). The folder goes over as a single argument or as the working directory, never through
/// a shell. Which terminal to use is detected for now; a setting for it is planned.
/// </summary>
public sealed class SystemTerminalLauncher : ITerminalLauncher
{
    public void OpenAt(string path)
    {
        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException($"The folder {path} does not exist.");
        }

        using var process = Process.Start(StartInfo(Path.GetFullPath(path), FindOnPath));
    }

    /// <summary>
    /// How the terminal is started for <paramref name="folder"/> (a full path); <paramref name="findOnPath"/> finds a
    /// program on PATH (null when it is not there). Public so the choice can be tested without starting anything.
    /// </summary>
    public static ProcessStartInfo StartInfo(string folder, Func<string, string?> findOnPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return Windows(folder, findOnPath);
        }

        if (OperatingSystem.IsMacOS())
        {
            return Start("open", folder, "-a", "Terminal", folder);
        }

        return findOnPath("x-terminal-emulator") is { } emulator
            ? Start(emulator, folder)
            : throw new InvalidOperationException("No terminal was found (x-terminal-emulator is not on PATH).");
    }

    private static ProcessStartInfo Windows(string folder, Func<string, string?> findOnPath)
    {
        // Windows Terminal splits its command line on ';' even inside quotes, so such a folder goes to PowerShell instead.
        if (!folder.Contains(';') && findOnPath("wt.exe") is { } terminal)
        {
            return Start(terminal, folder, "-d", folder);
        }

        if (findOnPath("pwsh.exe") is { } pwsh)
        {
            return Start(pwsh, folder, "-NoLogo");
        }

        // By full path, so a powershell.exe earlier on PATH is not picked up.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return Start(Path.Combine(windows, "WindowsPowerShell", "v1.0", "powershell.exe"), folder, "-NoLogo");
    }

    // The app has no console, so a console program started without shell execution gets a window of its own.
    private static ProcessStartInfo Start(string program, string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = folder };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    // PATH only: the current directory is never searched.
    private static string? FindOnPath(string program)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(Environment.ExpandEnvironmentVariables(folder.Trim('"')), program);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry: skip it.
            }
        }

        return null;
    }
}
