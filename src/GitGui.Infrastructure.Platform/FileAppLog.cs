using System.Threading.Channels;
using GitGui.Application.Logging;

namespace GitGui.Infrastructure.Platform;

/// <summary>
/// Appends log lines to a file from a background thread, so callers (including the UI thread) never wait on
/// disk. Rolls to <c>.1</c> when the file passes a size limit. Every failure is swallowed: logging must
/// never break the app.
/// </summary>
public sealed class FileAppLog : IAppLog, IDisposable
{
    private const long DefaultMaxBytes = 1_000_000;

    private readonly string _path;
    private readonly long _maxBytes;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writer;

    public FileAppLog(string? path = null, long maxBytes = DefaultMaxBytes)
    {
        _path = path ?? StatePaths.File("gitgui.log");
        _maxBytes = maxBytes;
        _writer = Task.Run(WriteLoopAsync);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
    }

    public string FilePath => _path;

    public void Write(AppLogLevel level, string message)
    {
        var text = message.ReplaceLineEndings(" ");
        _lines.Writer.TryWrite($"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} {level.ToString().ToUpperInvariant(),-7} {text}");
    }

    /// <summary>Waits (briefly) for queued lines to reach the file.</summary>
    public void Dispose()
    {
        _lines.Writer.TryComplete();
        try
        {
            _writer.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            await foreach (var line in _lines.Reader.ReadAllAsync())
            {
                Append(line);
            }
        }
        catch (Exception)
        {
            // Never let the log take the process down.
        }
    }

    private void Append(string line)
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (File.Exists(_path) && new FileInfo(_path).Length > _maxBytes)
            {
                File.Move(_path, _path + ".1", overwrite: true);
            }

            File.AppendAllText(_path, line + Environment.NewLine);
        }
        catch (Exception)
        {
            // An unwritable folder or a locked file only means this line is lost.
        }
    }
}
