using System.Diagnostics;
using GitGui.Application.Abstractions;
using GitGui.Domain.App;

namespace GitGui.Infrastructure.Platform;

/// <summary>
/// Opens a terminal in a folder: the one chosen in Settings, or detected. Detection on Windows: Windows Terminal when it
/// is installed, else PowerShell 7, else Windows PowerShell (always present). The folder goes over as a single argument
/// or as the working directory, never through a shell.
/// </summary>
public sealed class SystemTerminalLauncher : ITerminalLauncher
{
    public string? OpenAt(string path, TerminalChoice choice)
    {
        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException($"The folder {path} does not exist.");
        }

        var (start, note) = Plan(Path.GetFullPath(path), choice, Find);
        using var process = Process.Start(start);
        return note;
    }

    public string? Unavailable(TerminalChoice choice) => Unavailable(choice, Find);

    /// <summary>
    /// How the detected terminal is started for <paramref name="folder"/> (a full path); <paramref name="find"/> finds a
    /// program (null when it is not there). Public so the choice can be tested without starting anything.
    /// </summary>
    public static ProcessStartInfo StartInfo(string folder, Func<string, string?> find) => Detected(folder, find);

    /// <summary>
    /// How <paramref name="choice"/> is started for <paramref name="folder"/>, or the detected terminal with a note saying
    /// why when the choice can't be used.
    /// </summary>
    public static (ProcessStartInfo Start, string? Note) Plan(string folder, TerminalChoice choice, Func<string, string?> find)
    {
        if (choice == TerminalChoice.AutoDetect)
        {
            return (Detected(folder, find), null);
        }

        var reason = Unavailable(choice, find)
            ?? (choice == TerminalChoice.WindowsTerminal && folder.Contains(';') ? "it can't open a folder whose path contains ';'" : null);
        return reason is null
            ? (Chosen(folder, choice, find), null)
            : (Detected(folder, find), $"{choice.Label()} couldn't be used ({reason}), so the detected terminal opened instead. Choose another in Settings → General.");
    }

    /// <summary>Why <paramref name="choice"/> can't be used, or null; <paramref name="find"/> as for <see cref="StartInfo"/>.</summary>
    public static string? Unavailable(TerminalChoice choice, Func<string, string?> find) => choice switch
    {
        TerminalChoice.AutoDetect => null,
        _ when !OperatingSystem.IsWindows() => "only on Windows",
        TerminalChoice.WindowsTerminal => find("wt.exe") is null ? "wt.exe wasn't found" : null,
        TerminalChoice.PowerShell7 => find("pwsh.exe") is null ? "pwsh.exe wasn't found" : null,
        TerminalChoice.GitBash => find("git-bash.exe") is null ? "git-bash.exe wasn't found" : null,
        _ => null
    };

    private static ProcessStartInfo Chosen(string folder, TerminalChoice choice, Func<string, string?> find)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return choice switch
        {
            TerminalChoice.WindowsTerminal => Start(find("wt.exe")!, folder, "-d", folder),
            TerminalChoice.PowerShell7 => Start(find("pwsh.exe")!, folder, "-NoLogo"),
            TerminalChoice.WindowsPowerShell => Start(Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"), folder, "-NoLogo"),
            TerminalChoice.GitBash => Start(find("git-bash.exe")!, folder, $"--cd={folder}"),
            TerminalChoice.CommandPrompt => Start(Path.Combine(system, "cmd.exe"), folder),
            _ => Detected(folder, find)
        };
    }

    private static ProcessStartInfo Detected(string folder, Func<string, string?> findOnPath)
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

    // Git Bash is rarely on PATH: it sits in Git's install folder, above the folder git.exe was found in (cmd\git.exe or
    // mingw64\bin\git.exe), else in Program Files.
    private static string? Find(string program)
    {
        var found = FindOnPath(program);
        if (found is not null || program != "git-bash.exe")
        {
            return found;
        }

        var candidates = new List<string>();
        if (FindOnPath("git.exe") is { } git && Path.GetDirectoryName(git) is { } bin)
        {
            candidates.Add(Path.Combine(bin, "..", "git-bash.exe"));
            candidates.Add(Path.Combine(bin, "..", "..", "git-bash.exe"));
        }

        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "git-bash.exe"));
        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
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
