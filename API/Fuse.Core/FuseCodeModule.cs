using Fuse.Core.Areas.Account;
using Fuse.Core.Areas.Activity;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.Config;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.Environment;
using Fuse.Core.Areas.ExternalResource;
using Fuse.Core.Areas.Identity;
using Fuse.Core.Areas.Inventory;
using Fuse.Core.Areas.KumaIntegration;
using Fuse.Core.Areas.Logging;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Areas.PasswordGenerator;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.Position;
using Fuse.Core.Areas.Responsibility;
using Fuse.Core.Areas.Risk;
using Fuse.Core.Areas.Security;
using Fuse.Core.Areas.Security.Interfaces;
using Fuse.Core.Areas.Security.Entra;
using Fuse.Core.Areas.Security.Permissions;
using Fuse.Core.Areas.Security.Services;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Areas.SqlIntegration;
using Fuse.Core.Areas.RedisIntegration;
using Fuse.Core.Areas.PostgreSqlIntegration;
using Fuse.Core.Areas.MongoDbIntegration;
using Fuse.Core.Areas.KeycloakIntegration;
using Fuse.Core.Areas.ServiceBusIntegration;
using Fuse.Core.Areas.CosmosDbIntegration;
using Fuse.Core.Areas.RabbitMqIntegration;
using Fuse.Core.Areas.Tag;
using Fuse.Core.Areas.Undo;
using Fuse.Core.Areas.ScrumPoker;
using Fuse.Core.Interfaces;
using Fuse.Core.Services;
using Fuse.Core.Services.Startup;
using Microsoft.Extensions.DependencyInjection;
using Fuse.Core.Areas.AppSettings;
using Fuse.Core.Areas.License;
using Fuse.Core.Services.Worker;
using Fuse.Core.Services.Retention;
using Fuse.Core.Areas.HealthMonitoring;

namespace Fuse.Core;

public static class FuseCodeModule
{
    public static void Register(IServiceCollection services)
    {
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IntegrationReviewService>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.ReviewImportService>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IClientActivityReader, Fuse.Core.Areas.IntegrationReviews.ClientActivityReader>();
        services.AddScoped<Fuse.Core.Areas.PlatformAgent.DockerDiscoveryService>();
        services.AddScoped<Fuse.Core.Areas.SecretProvider.IntegrationPasswords>();
        services.AddScoped<PostgreSqlGrantRepairService>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, SqlReviewProvider>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, ServiceBusReviewProvider>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, CosmosDbReviewProvider>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, PostgreSqlReviewProvider>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, RedisReviewProvider>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, MongoDbReviewProvider>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, RabbitMqReviewProvider>();
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.IIntegrationReviewProvider, KeycloakReviewProvider>();
        services.AddSingleton<AreaPermissions, Fuse.Core.Areas.IntegrationReviews.IntegrationReviewPermissions>();
        services.AddHostedService<Fuse.Core.Areas.IntegrationReviews.ReviewRefreshWorker>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<Fuse.Core.Areas.IntegrationReviews.DiscoveryScheduleService>();
        services.AddHostedService<Fuse.Core.Areas.IntegrationReviews.DiscoveryWorker>();
        services.AddScoped<IRabbitMqIntegrationService, RabbitMqIntegrationService>();
        services.AddScoped<IRabbitMqInspector, RabbitMqInspector>();
        services.AddSingleton<AreaPermissions, RabbitMqIntegrationPermissions>();
        services.AddHttpClient("rabbitmq-inspector", c => c.Timeout = TimeSpan.FromSeconds(5)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        // Register memory cache for background services
        services.AddMemoryCache();
        
        services.AddScoped<IEnvironmentService, EnvironmentService>();
        services.AddScoped<ITagService, TagService>();
        services.AddScoped<InventoryEditService>();
        services.AddScoped<IPlatformService, PlatformService>();
        services.AddScoped<IDataStoreService, DataStoreService>();
        services.AddScoped<IExternalResourceService, ExternalResourceService>();
        services.AddScoped<IMessageBrokerService, MessageBrokerService>();
        services.AddScoped<IApplicationService, ApplicationService>();
        services.AddScoped<IApplicationHealthService, ApplicationHealthService>();
        services.AddScoped<IAccountSqlInspector, AccountSqlInspector>();
        services.AddScoped<ISqlPermissionsInspector, SqlPermissionsInspector>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<IRiskService, RiskService>();
        services.AddScoped<IConfigService, ConfigService>();
        services.AddScoped<IEntraIdentityService, EntraIdentityService>();
        services.AddScoped<IEntraSettingsService, EntraSettingsService>();
        services.AddScoped<IFuseRoleService, FuseRoleService>();
        services.AddScoped<IFuseUserService, FuseUserService>();
        services.AddScoped<IFuseUserSessionService, FuseUserSessionService>();
        services.AddScoped<IFuseSecurityService, FuseSecurityService>();
        services.AddScoped<IFuseAPIKeyService, FuseAPIKeyService>();
        services.AddScoped<IAppSettingsService, AppSettingsService>();
        services.AddScoped<ILicenseService, LicenseService>();
        services.AddSingleton<IScrumPokerStore, InMemoryScrumPokerStore>();
        services.AddHttpClient("license-validator", client =>
        {
            client.BaseAddress = new Uri("https://api.fuse-inventory.dev/");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddHostedService<LicenseValidationService>();
        services.AddHostedService<AuditLogRetentionService>();
        services.AddHostedService<LogRetentionService>();
        services.AddHostedService<VersionHistoryRetentionService>();
        
        // Register version history retention policy service
        services.AddSingleton<IVersionHistoryRetentionPolicyService, VersionHistoryRetentionPolicyService>();
        services.AddSingleton<AreaPermissions, AccountPermissions>();
        services.AddSingleton<AreaPermissions, ActivityPermissions>();
        services.AddSingleton<AreaPermissions, ApplicationPermissions>();
        services.AddSingleton<AreaPermissions, AuditPermissions>();
        services.AddSingleton<AreaPermissions, LoggingPermissions>();
        services.AddSingleton<AreaPermissions, ConfigPermissions>();
        services.AddSingleton<AreaPermissions, DataStorePermissions>();
        services.AddSingleton<AreaPermissions, EnvironmentPermissions>();
        services.AddSingleton<AreaPermissions, ExternalResourcePermissions>();
        services.AddSingleton<AreaPermissions, IdentityPermissions>();
        services.AddSingleton<AreaPermissions, KumaIntegrationPermissions>();
        services.AddSingleton<AreaPermissions, MessageBrokerPermissions>();
        services.AddSingleton<AreaPermissions, PasswordGeneratorPermissions>();
        services.AddSingleton<AreaPermissions, PlatformPermissions>();
        services.AddSingleton<AreaPermissions, PositionPermissions>();
        services.AddSingleton<AreaPermissions, ResponsibilityPermissions>();
        services.AddSingleton<AreaPermissions, RiskPermissions>();
        services.AddSingleton<AreaPermissions, SecretProviderPermissions>();
        services.AddSingleton<AreaPermissions, SqlIntegrationPermissions>();
        services.AddSingleton<AreaPermissions, RedisIntegrationPermissions>();
        services.AddSingleton<AreaPermissions, PostgreSqlIntegrationPermissions>();
        services.AddSingleton<AreaPermissions, MongoDbIntegrationPermissions>();
        services.AddSingleton<AreaPermissions, KeycloakIntegrationPermissions>();
        services.AddSingleton<AreaPermissions, TagPermissions>();
        services.AddSingleton<AreaPermissions, UndoPermissions>();
        services.AddSingleton<AreaPermissions, APIKeyPermissions>();
        services.AddSingleton<AreaPermissions, RolePermissions>();
        services.AddSingleton<AreaPermissions, SecuritySettingsPermissions>();
        services.AddSingleton<AreaPermissions, UserAccountPermissions>();
        services.AddSingleton<AreaPermissions, AppSettingsPermissions>();
        services.AddSingleton<AreaPermissions, LicensePermissions>();
        services.AddScoped<IKumaIntegrationService, KumaIntegrationService>();
        services.AddScoped<IPositionService, PositionService>();
        services.AddScoped<IResponsibilityTypeService, ResponsibilityTypeService>();
        services.AddScoped<IResponsibilityAssignmentService, ResponsibilityAssignmentService>();
        services.AddHttpClient("kuma-validator");
        services.AddHttpClient("kuma-metrics");
        services.AddScoped<IKumaIntegrationValidator, HttpKumaIntegrationValidator>();
        
        // Register KumaMetricsService as both hosted service and singleton for health queries
        services.AddSingleton<KumaMetricsService>();
        services.AddHostedService(provider => provider.GetRequiredService<KumaMetricsService>());
        services.AddSingleton<IKumaHealthService>(provider => provider.GetRequiredService<KumaMetricsService>());
        services.AddSingleton<HealthMonitoringService>();
        services.AddHostedService(provider => provider.GetRequiredService<HealthMonitoringService>());
        services.AddSingleton<IHealthMonitoringService>(provider => provider.GetRequiredService<HealthMonitoringService>());
        
        // Register Password Generator service
        services.AddScoped<IPasswordGeneratorService, PasswordGeneratorService>();

        // Register Secret Provider services
        services.AddScoped<IAzureIntegrationManagerService, AzureIntegrationManagerService>();
        services.AddHttpClient<IAzureDiscoveryClient, AzureDiscoveryClient>(client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<IAzureDiscoveryService, AzureDiscoveryService>();
        services.AddScoped<ISecretProviderService, SecretProviderService>();
        services.AddScoped<IAzureKeyVaultClient, AzureKeyVaultClient>();
        services.AddScoped<IAzureAppConfigurationClient, AzureAppConfigurationClient>();
        services.AddScoped<ISecretOperationService, SecretOperationService>();
        services.AddScoped<IAppConfigurationOperationService, AppConfigurationOperationService>();
        
        // Register SQL Integration services
        services.AddScoped<ISqlIntegrationService, SqlIntegrationService>();
        services.AddScoped<ISqlConnectionValidator, SqlConnectionValidator>();
        services.AddScoped<IRedisIntegrationService, RedisIntegrationService>();
        services.AddScoped<IPostgreSqlIntegrationService, PostgreSqlIntegrationService>();
        services.AddScoped<IMongoDbIntegrationService, MongoDbIntegrationService>();
        services.AddSingleton<AreaPermissions, ServiceBusIntegrationPermissions>();
        services.AddScoped<IServiceBusIntegrationService, ServiceBusIntegrationService>();
        services.AddHttpClient<ServiceBusInspector>(client => client.MaxResponseContentBufferSize = 2 * 1024 * 1024)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<AreaPermissions, CosmosDbIntegrationPermissions>();
        services.AddScoped<ICosmosDbIntegrationService, CosmosDbIntegrationService>();
        services.AddHttpClient<CosmosDbInspector>(client => client.MaxResponseContentBufferSize = 2 * 1024 * 1024)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<IKeycloakIntegrationService, KeycloakIntegrationService>();
        services.AddScoped<IRedisInspector, RedisInspector>();
        services.AddScoped<IPostgreSqlInspector, PostgreSqlInspector>();
        services.AddScoped<IMongoDbInspector, MongoDbInspector>();
        services.AddHttpClient<KeycloakInspector>(client => client.MaxResponseContentBufferSize = 2 * 1024 * 1024)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<IMongoDbSessionFactory, MongoDbSessionFactory>();

        // Register SQL Permissions Cache service as both hosted service and singleton for cache queries
        // Note: Uses IServiceProvider to create scopes for accessing IAccountSqlInspector (which is scoped)
        services.AddSingleton<SqlPermissionsCacheService>();
        services.AddHostedService(provider => provider.GetRequiredService<SqlPermissionsCacheService>());
        services.AddSingleton<ISqlPermissionsCache>(provider => provider.GetRequiredService<SqlPermissionsCacheService>());
        
        // Register startup tasks in execution order, then the orchestrator
        services.AddScoped<IStartupTask, StoreLoadTask>();
        services.AddScoped<IStartupTask, PermissionCatalogValidationTask>();
        services.AddScoped<IStartupTask, SnapshotTrackerRegistrationTask>();
        services.AddScoped<IAppInitializationService, AppInitializationService>();

        // Register Snapshot Change Tracker for automatic version history
        services.AddSingleton<SnapshotChangeTracker>();

        // Register change history services
        services.AddScoped<IUndoService, UndoService>();
        services.AddScoped<IActivityFeedService, ActivityFeedService>();

        // Health check
        var healthDataDir = Environment.GetEnvironmentVariable("FUSE_DATA_DIR")
            ?? Path.Combine(AppContext.BaseDirectory, "data");
        services.AddSingleton<IHealthCheckService>(sp =>
            new HealthCheckService(healthDataDir, sp.GetRequiredService<ILogService>()));
    }
}
