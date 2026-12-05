using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Logs;
using CubeKeeper.Infrastructure.Backups;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Worlds;

/// <summary>
/// Cada vez que arranca el mundo de pruebas, le aplica sus reglas (siempre de día, sin lluvia ni monstruos…).
/// Se repite en cada arranque por si alguien las cambió jugando.
/// </summary>
public sealed class TestWorldRules(IServerController server, BackupService backups, ILogger<TestWorldRules> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        server.LogEvent += OnLogEvent;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        server.LogEvent -= OnLogEvent;
        return Task.CompletedTask;
    }

    private void OnLogEvent(BdsLogEvent e)
    {
        if (e is ServerStarted)
        {
            _ = ApplyAsync();
        }
    }

    internal async Task ApplyAsync(CancellationToken ct = default)
    {
        try
        {
            if (await backups.GetWorldNameAsync(ct).ConfigureAwait(false) != WorldService.TestWorldName)
            {
                return;
            }
            foreach (var command in WorldService.TestWorldCommands)
            {
                await server.SendCommandAsync(command, ct).ConfigureAwait(false);
            }
            logger.LogInformation("Reglas del mundo de pruebas aplicadas");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            logger.LogWarning(ex, "No se pudieron aplicar las reglas del mundo de pruebas");
        }
    }
}
