using System.Collections.ObjectModel;
using Qx.Presentation.Collections;
using Qx.Presentation.Threading;

namespace Qx.Presentation.Services.Output;

public sealed record OutputLine(long Sequence, string Text, OutputLevel Level, DateTimeOffset At);

public sealed class OutputBuffer
{
    public const int Capacity = 5000;
    public const int TrimBlock = 500;

    readonly Queue<OutputLine> _incoming = new();
    readonly Lock _gate = new();
    readonly ResettableCollection<OutputLine> _lines = [];
    readonly CoalescingSignal _drain;
    readonly TimeProvider _time;
    long _sequence;
    long _cleared_through;

    public OutputBuffer(IUiDispatcher dispatcher, TimeProvider time)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _drain = new CoalescingSignal(dispatcher, Drain, UiPriority.Background);
        Lines = new ReadOnlyObservableCollection<OutputLine>(_lines);
    }

    public ReadOnlyObservableCollection<OutputLine> Lines { get; }

    public event Action<IReadOnlyList<OutputLine>>? Appended;

    public event Action<int>? Trimmed;

    public event Action? Cleared;

    public void Write(string text, OutputLevel level)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_gate)
        {
            _incoming.Enqueue(new OutputLine(Interlocked.Increment(ref _sequence), text, level, _time.GetUtcNow()));
            while (_incoming.Count > Capacity)
                _incoming.Dequeue();
        }
        _drain.Raise();
    }

    public void Clear()
    {
        Volatile.Write(ref _cleared_through, Volatile.Read(ref _sequence));
        _lines.Clear();
        Cleared?.Invoke();
    }

    public string Text() => string.Join(Environment.NewLine, _lines.Select(line => line.Text));

    void Drain()
    {
        long cleared = Volatile.Read(ref _cleared_through);
        List<OutputLine> batch = [];
        lock (_gate)
        {
            while (_incoming.TryDequeue(out OutputLine? line))
            {
                if (line.Sequence > cleared)
                    batch.Add(line);
            }
        }
        if (batch.Count == 0)
            return;
        int removed = 0;
        if (_lines.Count + batch.Count > Capacity)
        {
            int overflow = _lines.Count + batch.Count - Capacity;
            removed = Math.Min(_lines.Count, ((overflow + TrimBlock - 1) / TrimBlock) * TrimBlock);
            var kept = new List<OutputLine>(_lines.Count - removed + batch.Count);
            for (int index = removed; index < _lines.Count; index++)
                kept.Add(_lines[index]);
            kept.AddRange(batch);
            _lines.ReplaceAll(kept);
        }
        else
        {
            foreach (OutputLine line in batch)
                _lines.Add(line);
        }
        Appended?.Invoke(batch);
        if (removed > 0)
            Trimmed?.Invoke(removed);
    }
}
