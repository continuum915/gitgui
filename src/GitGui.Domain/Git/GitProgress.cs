using System.Globalization;

namespace GitGui.Domain.Git;

/// <summary>
/// One progress report from a long Git command: "Receiving objects" at 42%, 254 of 606 objects, 7.31 MiB at 14.47 MiB/s.
/// <paramref name="Percent"/> is null when Git gives none (a phase-only report, e.g. a server's "Analyzing objects…").
/// </summary>
public sealed record GitProgress(string Phase, int? Percent)
{
    /// <summary>Objects (or files) done in this phase, when Git counts them.</summary>
    public long? Done { get; init; }

    /// <summary>Objects (or files) in this phase, when Git counts them.</summary>
    public long? Total { get; init; }

    /// <summary>Amount transferred so far, as Git prints it ("7.31 MiB").</summary>
    public string? Transferred { get; init; }

    /// <summary>Transfer rate, as Git prints it ("14.47 MiB/s").</summary>
    public string? Rate { get; init; }

    /// <summary>True for the server's phases (Git's <c>remote:</c> lines).</summary>
    public bool Remote { get; init; }

    /// <summary>The remote's name for server phases ("origin"); "remote" when it is not known.</summary>
    public string? RemoteName { get; init; }

    /// <summary>True while Git writes the user's working tree (Pull's "Updating your files"): stopping now leaves it half-updated.</summary>
    public bool ChangesFiles { get; init; }

    /// <summary>"origin: Compressing objects 40% (2/5)", "Receiving objects 42% (254/606) · 7.3 MiB at 14.5 MiB/s", "origin: Analyzing objects…".</summary>
    public override string ToString()
    {
        var text = Remote ? $"{RemoteName ?? "remote"}: {Phase}" : Phase;
        if (Percent is { } percent)
        {
            text += $" {percent}%";
        }

        if (Done is { } done && Total is { } total)
        {
            text += $" ({done}/{total})";
        }

        return text + Throughput();
    }

    private string Throughput() => (Transferred, Rate) switch
    {
        ({ } size, { } rate) => $" · {Short(size)} at {Short(rate)}",
        ({ } size, null) => $" · {Short(size)}",
        (null, { } rate) => $" · {Short(rate)}",
        _ => string.Empty
    };

    // Git prints two decimals ("7.31 MiB"); one is enough in a status bar ("7.3 MiB").
    private static string Short(string amount)
    {
        var space = amount.IndexOf(' ', StringComparison.Ordinal);
        if (space <= 0 || !double.TryParse(amount[..space], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !amount[..space].Contains('.', StringComparison.Ordinal))
        {
            return amount;
        }

        return value.ToString("0.0", CultureInfo.InvariantCulture) + amount[space..];
    }
}
