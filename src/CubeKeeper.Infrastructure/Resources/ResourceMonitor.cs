using CubeKeeper.Core.Abstractions;
using CubeKeeper.Core.Notifications;
using CubeKeeper.Core.Resources;
using CubeKeeper.Infrastructure.Notifications;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CubeKeeper.Infrastructure.Resources;

/// <summary>Una medida: CPU y memoria de bedrock_server, y memoria del contenedor frente a su límite.</summary>
public sealed record ResourceSample(DateTimeOffset At, double? ServerCpuPercent, long? ServerMemory, long? ContainerMemory, long? ContainerLimit)
{
    public double? ContainerMemoryPercent => ContainerMemory is { } m && ContainerLimit is { } l && l > 0 ? m * 100.0 / l : null;
}

/// <summary>
/// Mide cada 30 s el uso de CPU y memoria (de /proc y de los cgroups, v1 o v2) y guarda las últimas 24 h en memoria.
/// Avisa una vez (hasta que baje) si la memoria del contenedor pasa del 90 % de su límite varias medidas seguidas (o,
/// sin límite, si al NAS le queda menos del 10 % libre), o si el servidor está al máximo de CPU 5 minutos seguidos.
/// </summary>
public sealed class ResourceMonitor(IServerController server, TimeProvider time, ILogger<ResourceMonitor> logger, Notifier? notifier = null) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    private const int Keep = 24 * 60 * 2; // 24 h de medidas cada 30 s
    private const double TicksPerSecond = 100; // USER_HZ en Linux
    private const double AlertPercent = 90;
    private const double ClearPercent = 80;
    private const int AlertAfter = 3;
    private const double CpuAlertPercent = 90;
    private const double CpuClearPercent = 70;
    private const int CpuAlertAfter = 10; // 5 minutos

    private readonly Queue<ResourceSample> _history = new();
    private readonly Lock _lock = new();
    private (int Pid, long Ticks, DateTimeOffset At)? _lastCpu;
    private readonly Alarm _memoryAlarm = new(AlertPercent, ClearPercent, AlertAfter);
    private readonly Alarm _hostMemoryAlarm = new(AlertPercent, ClearPercent, AlertAfter);
    private readonly Alarm _cpuAlarm = new(CpuAlertPercent, CpuClearPercent, CpuAlertAfter);

    /// <summary>Raíces de /proc y de los cgroups (cambiables en las pruebas).</summary>
    public string ProcRoot { get; init; } = "/proc";

    public string CgroupRoot { get; init; } = "/sys/fs/cgroup";

    /// <summary>False fuera de Linux (en desarrollo en Windows): no hay nada que medir.</summary>
    public bool Supported => Directory.Exists(ProcRoot);

    public event Action? Sampled;

    public IReadOnlyList<ResourceSample> History(TimeSpan window)
    {
        var since = time.GetUtcNow() - window;
        lock (_lock)
        {
            return _history.Where(s => s.At >= since).ToList();
        }
    }

    public ResourceSample? Latest
    {
        get
        {
            lock (_lock)
            {
                return _history.Count > 0 ? _history.Last() : null;
            }
        }
    }

    /// <summary>CPU disponibles para el contenedor (su límite, o las del equipo).</summary>
    public double Cpus => ReadCpuLimit() ?? Environment.ProcessorCount;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Supported)
        {
            return;
        }
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            do
            {
                await SampleAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal async Task<ResourceSample> SampleAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        double? cpu = null;
        long? rss = null;
        if (server.Snapshot.ProcessId is int pid)
        {
            rss = ProcFs.ParseRssBytes(Read(Path.Combine(ProcRoot, pid.ToString(System.Globalization.CultureInfo.InvariantCulture), "status")) ?? "");
            var ticks = ProcFs.ParseCpuTicks(Read(Path.Combine(ProcRoot, pid.ToString(System.Globalization.CultureInfo.InvariantCulture), "stat")) ?? "");
            if (ticks is long t)
            {
                if (_lastCpu is { } last && last.Pid == pid && now > last.At && t >= last.Ticks)
                {
                    var seconds = (now - last.At).TotalSeconds;
                    cpu = Math.Clamp((t - last.Ticks) / TicksPerSecond / seconds / Cpus * 100, 0, 100);
                }
                _lastCpu = (pid, t, now);
            }
        }
        else
        {
            _lastCpu = null;
        }
        var (memory, limit) = ReadContainerMemory();
        var sample = new ResourceSample(now, cpu, rss, memory, limit);
        lock (_lock)
        {
            _history.Enqueue(sample);
            while (_history.Count > Keep)
            {
                _history.Dequeue();
            }
        }
        Sampled?.Invoke();
        await CheckAlertAsync(sample, ct).ConfigureAwait(false);
        return sample;
    }

    private async Task CheckAlertAsync(ResourceSample sample, CancellationToken ct)
    {
        if (sample.ContainerMemoryPercent is double percent)
        {
            if (_memoryAlarm.Check(percent))
            {
                logger.LogWarning("Memoria del contenedor al {Percent:0}% de su límite", percent);
                _memoryAlarm.Sent(await NotifyAsync("El servidor se está quedando sin memoria",
                    $"El contenedor usa el {percent:0}% de su límite de memoria. Reinicia el servidor (o activa el reinicio programado) " +
                    "o sube el límite de memoria de la app en TrueNAS: si lo alcanza, el sistema lo cierra de golpe.", "memory", ct).ConfigureAwait(false));
            }
        }
        else if (ProcFs.ParseMemInfo(Read(Path.Combine(ProcRoot, "meminfo")) ?? "") is { } host)
        {
            // Sin límite en el contenedor: lo que importa es lo que le queda libre al NAS.
            var used = (1 - (double)host.Available / host.Total) * 100;
            if (_hostMemoryAlarm.Check(used))
            {
                logger.LogWarning("Al NAS le queda el {Free:0}% de memoria libre", 100 - used);
                _hostMemoryAlarm.Sent(await NotifyAsync("El NAS se está quedando sin memoria",
                    $"Solo le queda el {100 - used:0}% de la memoria libre. Reinicia el servidor o mira qué otra app está gastando " +
                    "memoria; ponerle un límite de memoria a la app de CubeKeeper en TrueNAS protege al resto del NAS.", "memory-host", ct).ConfigureAwait(false));
            }
        }
        if (sample.ServerCpuPercent is double cpu && _cpuAlarm.Check(cpu))
        {
            logger.LogWarning("El servidor lleva varios minutos al {Cpu:0}% de CPU", cpu);
            _cpuAlarm.Sent(await NotifyAsync("El servidor va al límite",
                $"Lleva 5 minutos usando el {cpu:0}% de la CPU disponible: el juego irá a tirones. Suele ser una granja con " +
                "muchos animales u objetos, o demasiada distancia de simulación; reiniciar ayuda un rato.", "cpu", ct).ConfigureAwait(false));
        }
    }

    /// <summary>True si el aviso ya no hace falta repetirlo (enviado, o los avisos no están configurados).</summary>
    private async Task<bool> NotifyAsync(string title, string message, string key, CancellationToken ct)
    {
        if (notifier is null)
        {
            return true;
        }
        var result = await notifier.NotifyAsync(new Notification(NotificationKind.Maintenance, title, message, key, NotificationPriority.High, "/"), ct).ConfigureAwait(false);
        return result.Sent || !notifier.Configured;
    }

    /// <summary>Un valor que avisa tras pasar del umbral varias medidas seguidas, y no vuelve a avisar hasta bajar del de calma.</summary>
    private sealed class Alarm(double alertAt, double clearAt, int after)
    {
        private int _count;
        private bool _alerted;

        /// <summary>True si toca avisar ahora.</summary>
        public bool Check(double value)
        {
            if (value < clearAt)
            {
                _count = 0;
                _alerted = false;
                return false;
            }
            _count = value >= alertAt ? _count + 1 : 0;
            return _count >= after && !_alerted;
        }

        public void Sent(bool done) => _alerted = done;
    }

    private (long? Memory, long? Limit) ReadContainerMemory()
    {
        // cgroup v2 (TrueNAS SCALE) y, si no, v1. Como «docker stats», sin la caché de archivos que se puede liberar.
        if (Read(Path.Combine(CgroupRoot, "memory.current")) is { } current)
        {
            var used = ProcFs.ParseLimit(current);
            var inactive = ProcFs.ParseStat(Read(Path.Combine(CgroupRoot, "memory.stat")) ?? "", "inactive_file") ?? 0;
            return (used is long u ? Math.Max(0, u - inactive) : null, ProcFs.ParseLimit(Read(Path.Combine(CgroupRoot, "memory.max")) ?? "max"));
        }
        if (Read(Path.Combine(CgroupRoot, "memory", "memory.usage_in_bytes")) is { } usage)
        {
            var used = ProcFs.ParseLimit(usage);
            var inactive = ProcFs.ParseStat(Read(Path.Combine(CgroupRoot, "memory", "memory.stat")) ?? "", "total_inactive_file") ?? 0;
            return (used is long u ? Math.Max(0, u - inactive) : null, ProcFs.ParseLimit(Read(Path.Combine(CgroupRoot, "memory", "memory.limit_in_bytes")) ?? "max"));
        }
        return (null, null);
    }

    private double? ReadCpuLimit()
    {
        if (Read(Path.Combine(CgroupRoot, "cpu.max")) is { } max)
        {
            return ProcFs.ParseCpuMax(max);
        }
        if (Read(Path.Combine(CgroupRoot, "cpu", "cpu.cfs_quota_us")) is { } quota &&
            Read(Path.Combine(CgroupRoot, "cpu", "cpu.cfs_period_us")) is { } period)
        {
            return ProcFs.ParseCpuMax($"{quota.Trim().Replace("-1", "max", StringComparison.Ordinal)} {period.Trim()}");
        }
        return null;
    }

    private static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
