namespace Meerkat.Plugins.Rollout.Programs;

/// <summary>The lines a program printed, the last ones where it printed too many. Safe to read while it runs.</summary>
public sealed class OutputLog
{
    public const int MaxLines = 2000;
    public const int MaxCharacters = 200_000;

    private readonly Lock _lock = new();
    private readonly Queue<string> _lines = new();
    private int _characters;
    private int _version;
    private bool _isTruncated;

    /// <summary>Moves on with every line, so that a reader knows whether there is something new.</summary>
    public int Version
    {
        get
        {
            lock (_lock)
            {
                return _version;
            }
        }
    }

    /// <summary>Whether lines were dropped.</summary>
    public bool IsTruncated
    {
        get
        {
            lock (_lock)
            {
                return _isTruncated;
            }
        }
    }

    public string Text
    {
        get
        {
            lock (_lock)
            {
                return string.Join('\n', _lines);
            }
        }
    }

    public void Add(string line)
    {
        lock (_lock)
        {
            _lines.Enqueue(line);
            _characters += line.Length;
            while (_lines.Count > MaxLines || _characters > MaxCharacters)
            {
                _characters -= _lines.Dequeue().Length;
                _isTruncated = true;
            }

            _version++;
        }
    }
}
