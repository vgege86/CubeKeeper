using System.Text.RegularExpressions;

namespace CubeKeeper.Infrastructure.Process;

/// <summary>
/// Respuesta de BDS a una orden de juego (tp, structure, give…). El texto exacto cambia entre versiones, así que se
/// toma la primera línea que no sea un evento suelto del servidor y solo se mira si es un error.
/// </summary>
public static partial class ConsoleReplies
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Envía la orden y lanza <see cref="InvalidOperationException"/> si la respuesta es un error.</summary>
    public static async Task<string> RunCheckedAsync(this ConsoleCommandRunner console, string command, string what, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(console);
        var line = await console.RunAsync(command, lines => lines.FirstOrDefault(IsReply), Timeout, ct).ConfigureAwait(false);
        if (IsFailure(line))
        {
            throw new InvalidOperationException($"No se pudo {what}: {line}");
        }
        return line;
    }

    public static bool IsReply(string line) =>
        !string.IsNullOrWhiteSpace(line) && !line.StartsWith("Player ", StringComparison.Ordinal) &&
        !line.Contains("AutoCompaction", StringComparison.OrdinalIgnoreCase);

    public static bool IsFailure(string line) => Failure().IsMatch(line);

    [GeneratedRegex(@"unable|not found|error|unknown|cannot|can't|could not|couldn't|invalid|failed|syntax|no targets|not loaded|too large|does not exist|blocks in the way", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Failure();
}
