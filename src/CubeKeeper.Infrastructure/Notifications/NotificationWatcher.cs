using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Logs;
using CubeKeeper.Core.Notifications;
using CubeKeeper.Core.Server;
using CubeKeeper.Infrastructure.State;
using CubeKeeper.Infrastructure.Worlds;
using Microsoft.Extensions.Hosting;

namespace CubeKeeper.Infrastructure.Notifications;

/// <summary>
/// Convierte en avisos lo que pasa en el servidor: caídas, entradas y salidas de jugadores, y que BDS ha cambiado de
/// versión desde la última «Comprobar funciones».
/// </summary>
public sealed class NotificationWatcher(IServerController server, Notifier notifier, AppStateStore state) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        notifier.EnableNewDefaultKinds();
        server.StateChanged += OnState;
        server.LogEvent += OnLogEvent;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        server.StateChanged -= OnState;
        server.LogEvent -= OnLogEvent;
        return Task.CompletedTask;
    }

    private void OnState(ServerSnapshot snap)
    {
        RemindSelfTest(snap.RunningVersion);
        Notification? n = snap.Status switch
        {
            ServerStatus.Crashed => new Notification(NotificationKind.ServerDown, "El servidor se ha caído",
                $"Se ha cerrado inesperadamente ({snap.LastError}). CubeKeeper lo está volviendo a arrancar.", "crashed", NotificationPriority.High, "/consola"),
            ServerStatus.Failed => new Notification(NotificationKind.ServerDown, "El servidor está parado por fallos",
                snap.LastError ?? "Se ha caído varias veces seguidas y ya no se reintenta. Revisa la consola.", "failed", NotificationPriority.Urgent, "/consola"),
            _ => null,
        };
        if (n is not null)
        {
            _ = notifier.NotifyAsync(n);
        }
    }

    /// <summary>
    /// Una vez por versión: si ya se había comprobado con otra, avisa de volver a comprobar. Si no se ha comprobado nunca
    /// no avisa al móvil (ya lo dice el Panel).
    /// </summary>
    internal void RemindSelfTest(string? runningVersion)
    {
        var current = state.Current;
        if (SelfTestService.Remind(current.LastSelfTest, runningVersion) is not { Reason: SelfTestReminderReason.VersionChanged } reminder ||
            current.SelfTestReminderVersion == reminder.RunningVersion)
        {
            return;
        }
        state.Update(s => s with { SelfTestReminderVersion = reminder.RunningVersion });
        _ = notifier.NotifyAsync(new Notification(NotificationKind.Update, "Vuelve a comprobar las funciones",
            reminder.Text + " Entra en el mundo de pruebas y pulsa Comprobar.", $"selftest:{reminder.RunningVersion}", NotificationPriority.Default, "/comprobar"));
    }

    private void OnLogEvent(BdsLogEvent evt)
    {
        Notification? n = evt switch
        {
            PlayerConnected c => new Notification(NotificationKind.PlayerJoin, $"{c.Name} ha entrado", $"{c.Name} se ha conectado al servidor.", $"in:{c.Xuid}", NotificationPriority.Low, "/jugadores"),
            PlayerDisconnected d => new Notification(NotificationKind.PlayerJoin, $"{d.Name} ha salido", $"{d.Name} se ha desconectado.", $"out:{d.Xuid}", NotificationPriority.Low, "/jugadores"),
            _ => null,
        };
        if (n is not null)
        {
            _ = notifier.NotifyAsync(n);
        }
    }
}
