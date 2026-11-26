using System.Text;

namespace GitGui.Infrastructure.Git;

internal sealed class BoundedOutputReader
{
    private readonly StreamReader _reader;
    private readonly int? _limit;
    private readonly Action _onLimitExceeded;
    private readonly Action<string>? _onLine;
    private readonly StringBuilder _line = new();

    public BoundedOutputReader(StreamReader reader, int? limit, Action onLimitExceeded, Action<string>? onLine = null)
    {
        _reader = reader;
        _limit = limit;
        _onLimitExceeded = onLimitExceeded;
        _onLine = onLine;
    }

    public bool Exceeded { get; private set; }

    /// <summary>Reads until the stream closes (process exit/termination) or the limit is hit.</summary>
    public async Task<string> ReadAsync()
    {
        var text = new StringBuilder();
        var buffer = new char[8192];

        while (true)
        {
            var count = await _reader.ReadAsync(buffer.AsMemory());
            if (count == 0)
            {
                Emit();
                return text.ToString();
            }

            Report(buffer, count);
            if (_limit is { } limit && text.Length + count > limit)
            {
                text.Append(buffer, 0, limit - text.Length);
                Exceeded = true;
                _onLimitExceeded();
                return text.ToString();
            }

            text.Append(buffer, 0, count);
        }
    }

    // Lines end at CR or LF: Git redraws a progress line by writing CR and the new text.
    private void Report(char[] buffer, int count)
    {
        if (_onLine is null)
        {
            return;
        }

        for (var i = 0; i < count; i++)
        {
            if (buffer[i] is '\r' or '\n')
            {
                Emit();
            }
            else
            {
                _line.Append(buffer[i]);
            }
        }
    }

    private void Emit()
    {
        if (_onLine is not null && _line.Length > 0)
        {
            _onLine(_line.ToString());
            _line.Clear();
        }
    }
}
