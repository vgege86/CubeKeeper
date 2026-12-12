using CubeKeeper.Core.Abstractions;
using CubeKeeper.Infrastructure.Configuration;
using CubeKeeper.Infrastructure.Health;
using CubeKeeper.Infrastructure.Persistence;
using CubeKeeper.Infrastructure.Process;
using CubeKeeper.Infrastructure.State;
using CubeKeeper.Infrastructure.Versions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CubeKeeper.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCubeKeeperInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CubeKeeperOptions>().Bind(configuration.GetSection(CubeKeeperOptions.SectionName));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<DataPaths>();
        services.AddSingleton<AppStateStore>();
        services.AddSingleton<VersionPin>();
        services.AddSingleton<IConsoleLog>(sp => new ConsoleLog(sp.GetRequiredService<TimeProvider>()));

        var userAgent = $"CubeKeeper/{typeof(DependencyInjection).Assembly.GetName().Version?.ToString(3)}";
        services.AddHttpClient<IVersionSource, VersionResolver>(c =>
        {
            c.Timeout = TimeSpan.FromSeconds(30);
            c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        });
        services.AddHttpClient<IServerInstaller, ServerInstaller>(c =>
        {
            c.Timeout = TimeSpan.FromMinutes(15);
            c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        });
        // El instalador es "transient" como cliente tipado; el supervisor (singleton) necesita uno estable.
        services.AddSingleton<ServerSupervisor>(sp => ActivatorUtilitiesCreate(sp));
        services.AddSingleton<IServerController>(sp => sp.GetRequiredService<ServerSupervisor>());
        services.AddHostedService<ServerSupervisorHost>();

        // Fábrica para los servicios singleton (jugadores) y contexto con ámbito para Identity.
        services.AddDbContextFactory<CubeKeeperDbContext>((sp, o) =>
            o.UseSqlite($"Data Source={sp.GetRequiredService<DataPaths>().Database}"));
        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<CubeKeeperDbContext>>().CreateDbContext());

        services.AddSingleton<Players.PlayerTrackingService>();
        services.AddSingleton<IPlayerPresence>(sp => sp.GetRequiredService<Players.PlayerTrackingService>());
        services.AddHostedService(sp => sp.GetRequiredService<Players.PlayerTrackingService>());
        services.AddSingleton<Players.PlayerStatsService>();
        services.AddSingleton<Settings.PropertiesEditor>();
        services.AddSingleton<ConsoleCommandRunner>();
        services.AddSingleton<Backups.BackupService>();
        services.AddSingleton<Storage.StorageService>();
        services.AddSingleton<Backups.BackupVerifier>();
        services.AddHostedService<Backups.BackupVerifyScheduler>();
        // Program la registra antes como proveedor de registro: aquí solo si no lo está (pruebas).
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton<Diagnostics.RecentLogs>(services);
        services.AddSingleton<Diagnostics.DiagnosticsService>();
        services.AddHostedService<Storage.StorageMonitor>();
        services.AddSingleton<Updates.UpdateService>();
        services.AddSingleton<Access.AccessActionTokens>();
        services.AddSingleton<Access.AccessService>();
        services.AddHostedService(sp => sp.GetRequiredService<Access.AccessService>());
        services.AddSingleton<Game.GameControlService>();
        services.AddSingleton<Worlds.WorldService>();
        services.AddSingleton<Worlds.StructureService>();
        services.AddSingleton<Worlds.StructurePlacer>();
        services.AddSingleton<Worlds.StructureLibrary>();
        services.AddSingleton<Worlds.StructurePreviewCache>();
        services.AddSingleton<Worlds.SelfTestService>();
        services.AddSingleton<Players.PlayerPositionService>();
        services.AddSingleton<Game.TeleportService>();
        services.AddSingleton<Players.LivePositions>();
        services.AddHostedService(sp => sp.GetRequiredService<Players.LivePositions>());
        services.AddHostedService<Worlds.TestWorldRules>();
        services.AddSingleton<Audit.AuditLog>();
        // Un único Notifier (lleva la memoria de qué se avisó hace poco), con su HttpClient de la fábrica.
        services.AddHttpClient(Notifications.Notifier.HttpClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(15);
            c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        });
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<Notifications.Notifier>(sp,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(Notifications.Notifier.HttpClientName)));
        services.AddHostedService<Notifications.NotificationWatcher>();
        services.AddHttpClient(Notifications.BedrockConnectWatcher.HttpClientName, c => c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent));
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<Notifications.BedrockConnectWatcher>(sp,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(Notifications.BedrockConnectWatcher.HttpClientName)));
        services.AddHostedService(sp => sp.GetRequiredService<Notifications.BedrockConnectWatcher>());
        services.AddHttpClient(Notifications.McxboxBroadcastWatcher.HttpClientName, c =>
        {
            c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        });
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<Notifications.McxboxBroadcastWatcher>(sp,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(Notifications.McxboxBroadcastWatcher.HttpClientName)));
        services.AddHostedService(sp => sp.GetRequiredService<Notifications.McxboxBroadcastWatcher>());
        services.AddHttpClient(Maps.MapService.HttpClientName, c =>
        {
            c.Timeout = TimeSpan.FromMinutes(10);
            c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        });
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<Maps.MapService>(sp,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(Maps.MapService.HttpClientName)));
        services.AddSingleton<Maps.MapScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<Maps.MapScheduler>());
        // Realms: una descarga de mundo puede tardar; las llamadas a la API llevan su propio límite.
        services.AddHttpClient(Realms.RealmsService.HttpClientName, c => c.Timeout = TimeSpan.FromMinutes(30));
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<Realms.RealmsService>(sp,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(Realms.RealmsService.HttpClientName)));
        services.AddHostedService<Realms.RealmsSessionMonitor>();
        services.AddSingleton<Family.FamilyService>();
        services.AddHostedService(sp => sp.GetRequiredService<Family.FamilyService>());
        services.AddSingleton<Addons.AddonService>();
        services.AddSingleton<Resources.ResourceMonitor>();
        services.AddHostedService(sp => sp.GetRequiredService<Resources.ResourceMonitor>());
        services.AddSingleton<Scheduling.RestartScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<Scheduling.RestartScheduler>());
        services.AddSingleton<Scheduling.MaintenanceScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<Scheduling.MaintenanceScheduler>());

        services.AddSingleton<Settings.ConfigurationAdvisor>();
        services.AddHealthChecks().AddCheck<BdsHealthProbe>("bds");
        return services;
    }

    private static ServerSupervisor ActivatorUtilitiesCreate(IServiceProvider sp) =>
        ActivatorUtilities.CreateInstance<ServerSupervisor>(sp, sp.GetRequiredService<IServerInstaller>());
}
