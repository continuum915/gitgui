using Avalonia.Logging;

namespace GitGui.UiTests.Support;

/// <summary>Collects binding warnings and errors Avalonia logs at runtime, so a test can fail on them.</summary>
internal static class BindingErrors
{
    private static readonly List<string> Entries = new();

    public static ILogSink Sink { get; } = new CapturingSink();

    public static void Clear()
    {
        lock (Entries)
        {
            Entries.Clear();
        }
    }

    public static void AssertNone()
    {
        var errors = Snapshot();
        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
    }

    public static IReadOnlyList<string> Snapshot()
    {
        lock (Entries)
        {
            return Entries.ToArray();
        }
    }

    private sealed class CapturingSink : ILogSink
    {
        public bool IsEnabled(LogEventLevel level, string area) =>
            level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Add(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
            Add(level, area, source, messageTemplate, propertyValues);

        private static void Add(LogEventLevel level, string area, object? source, string template, object?[] values)
        {
            // A null link in a path (nothing selected yet) is normal state, not a broken binding; compiled
            // bindings already reject unknown properties at build time.
            if (!(level >= LogEventLevel.Warning && area == LogArea.Binding)
                || values.Any(value => value is string text && text == "Value is null."))
            {
                return;
            }

            lock (Entries)
            {
                Entries.Add($"{level} {area} [{source?.GetType().Name}] {template} | {string.Join(", ", values)}");
            }
        }
    }
}
