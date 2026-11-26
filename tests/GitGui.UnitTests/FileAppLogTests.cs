using GitGui.Application.Logging;
using GitGui.Infrastructure.Platform;

namespace GitGui.UnitTests;

public sealed class FileAppLogTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"gitgui-log-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Lines_are_timestamped_levelled_and_kept_on_one_line()
    {
        var path = Path.Combine(_directory, "app.log");
        using (var log = new FileAppLog(path))
        {
            log.Write(AppLogLevel.Warning, "first\r\nsecond");
            log.Write(AppLogLevel.Info, "third");
        }

        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z WARNING first second$", lines[0]);
        Assert.EndsWith("INFO    third", lines[1]);
    }

    [Fact]
    public void The_file_rolls_over_when_it_grows_past_the_limit()
    {
        var path = Path.Combine(_directory, "app.log");
        using (var log = new FileAppLog(path, maxBytes: 200))
        {
            for (var i = 0; i < 20; i++)
            {
                log.Write(AppLogLevel.Info, $"entry number {i} with some padding text");
            }
        }

        Assert.True(File.Exists(path + ".1"));
        Assert.True(new FileInfo(path).Length <= 400);
        Assert.Contains("entry number 19", File.ReadAllText(path));
    }

    [Fact]
    public void An_unwritable_location_never_throws()
    {
        Directory.CreateDirectory(_directory);
        var blocker = Path.Combine(_directory, "file-not-folder");
        File.WriteAllText(blocker, "x");

        var log = new FileAppLog(Path.Combine(blocker, "app.log"));
        var exception = Record.Exception(() =>
        {
            log.Write(AppLogLevel.Error, "lost line");
            log.Dispose();
        });

        Assert.Null(exception);
    }

    [Fact]
    public async Task Writing_does_not_block_the_caller()
    {
        var path = Path.Combine(_directory, "app.log");
        using var log = new FileAppLog(path);

        var elapsed = await Task.Run(() =>
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 2000; i++)
            {
                log.Write(AppLogLevel.Info, "line");
            }

            return started.Elapsed;
        });

        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"took {elapsed}");
    }
}
