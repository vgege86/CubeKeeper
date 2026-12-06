using CubeKeeper.Core.Abstractions;

namespace CubeKeeper.Infrastructure.Process;

/// <summary>Búfer circular en memoria con las últimas líneas de consola.</summary>
public sealed class ConsoleLog : IConsoleLog
{
    private readonly int _capacity;
    private readonly Queue<ConsoleLine> _lines;
    private readonly Lock _lock = new();
    private readonly TimeProvider _time;
    private long _sequence;

    public ConsoleLog(TimeProvider time, int capacity = 2000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _time = time;
        _capacity = capacity;
        _lines = new Queue<ConsoleLine>(capacity);
    }

    public event Action<ConsoleLine>? LineAdded;

    public IReadOnlyList<ConsoleLine> Snapshot()
    {
        lock (_lock)
        {
            return [.. _lines];
        }
    }

    /// <summary>
    /// Las preguntas de posición (<c>querytarget</c>) y sus respuestas: el mapa en vivo las hace cada pocos segundos y
    /// taparían todo lo demás.
    /// </summary>
    internal static bool IsQuiet(ConsoleLineKind kind, string text) => kind switch
    {
        ConsoleLineKind.Command => text.StartsWith("querytarget ", StringComparison.Ordinal),
        ConsoleLineKind.Output => text.Contains("] Target data: [", StringComparison.Ordinal) || text.StartsWith("Target data: [", StringComparison.Ordinal),
        _ => false,
    };

    public ConsoleLine Append(ConsoleLineKind kind, string text)
    {
        ConsoleLine line;
        lock (_lock)
        {
            line = new ConsoleLine(++_sequence, _time.GetLocalNow(), kind, text, IsQuiet(kind, text));
            if (!line.Quiet)
            {
                if (_lines.Count == _capacity)
                {
                    _lines.Dequeue();
                }
                _lines.Enqueue(line);
            }
        }

        var handlers = LineAdded;
        if (handlers is not null)
        {
            foreach (var h in handlers.GetInvocationList().Cast<Action<ConsoleLine>>())
            {
                try
                {
                    h(line);
                }
                catch
                {
                    // Un suscriptor roto (por ejemplo, un circuito de Blazor cerrado) no debe afectar al resto.
                }
            }
        }
        return line;
    }
}
