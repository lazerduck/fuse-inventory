using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using System.IO.Compression;
using Fuse.Core.Configs;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;

namespace Fuse.Data.Stores;

public sealed class JsonFuseStore : IFuseStore, IBackupCapableFuseStore, IDisposable
{
    private readonly JsonFuseStoreOptions _options;
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private volatile Snapshot? _cache;
    private bool _disposed;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public JsonFuseStore(JsonFuseStoreOptions options)
    {
        _options = options;
        Directory.CreateDirectory(_options.DataDirectory);
    }

    public Snapshot? Current => _cache;

    public event Action<Snapshot>? Changed;

    public async Task<Snapshot> GetAsync(CancellationToken ct = default)
    {
        var snapshot = _cache;
        if (snapshot is not null) return snapshot;

        await _mutex.WaitAsync(ct);
        try
        {
            return _cache ?? await LoadCoreAsync(ct);
        }
        finally { _mutex.Release(); }
    }

    public async Task<T> GetAsync<T>(Func<Snapshot, T> selector, CancellationToken ct = default)
        => selector(await GetAsync(ct));

    public async Task<Snapshot> LoadAsync(CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct);
        try
        {
            return await LoadCoreAsync(ct);
        }
        finally { _mutex.Release(); }
    }

    // The caller must hold _mutex.
    private async Task<Snapshot> LoadCoreAsync(CancellationToken ct)
    {
        var snapshot = new Snapshot(
            Applications: await ReadAsync<Application>("applications.json", ct),
            DataStores: await ReadAsync<DataStore>("datastores.json", ct),
            Platforms: await ReadPlatformsAsync(ct),
            ExternalResources: await ReadAsync<ExternalResource>("externalresources.json", ct),
            Accounts: await ReadAsync<Account>("accounts.json", ct),
            Identities: await ReadAsync<Identity>("identities.json", ct),
            Tags: await ReadAsync<Tag>("tags.json", ct),
            Environments: await ReadAsync<EnvironmentInfo>("environments.json", ct),
            KumaIntegrations: await ReadAsync<KumaIntegration>("kumaintegrations.json", ct),
            SecretProviders: await ReadAsync<SecretProvider>("secretproviders.json", ct),
            SqlIntegrations: await ReadAsync<SqlIntegration>("sqlintegrations.json", ct),
            Positions: await ReadAsync<Position>("positions.json", ct),
            ResponsibilityTypes: await ReadAsync<ResponsibilityType>("responsibilitytypes.json", ct),
            ResponsibilityAssignments: await ReadAsync<ResponsibilityAssignment>("responsibilityassignments.json", ct),
            Risks: await ReadAsync<Risk>("risks.json", ct),
            MessageBrokers: await ReadAsync<MessageBroker>("messagebrokers.json", ct),
            SecurityContext: await ReadSecurityContextAsync("securitycontext.json", ct),
            AppSettings: await ReadObjectAsync<AppSettings>("appsettings.json", ct) ?? new AppSettings(),
            PasswordGeneratorConfig: await ReadObjectAsync<PasswordGeneratorConfig>("passwordgeneratorconfig.json", ct),
            AzureIntegrationManager: await ReadObjectAsync<AzureIntegrationManager>("azureintegrationmanager.json", ct),
            License: await ReadObjectAsync<LicenseState>("license.json", ct)

        )
        {
            DiscoverySchedules = await ReadAsync<Fuse.Core.Areas.IntegrationReviews.DiscoverySchedule>("discoveryschedules.json", ct),
            IntegrationReviews = await ReadAsync<Fuse.Core.Areas.IntegrationReviews.ReviewDefinition>("integrationreviews.json", ct),
            RedisIntegrations = await ReadAsync<RedisIntegration>("redisintegrations.json", ct),
            PostgreSqlIntegrations = await ReadAsync<PostgreSqlIntegration>("postgresqlintegrations.json", ct),
            MongoDbIntegrations = await ReadAsync<MongoDbIntegration>("mongodbintegrations.json", ct),
            KeycloakIntegrations = await ReadAsync<KeycloakIntegration>("keycloakintegrations.json", ct),
            ServiceBusIntegrations = await ReadAsync<ServiceBusConnection>("servicebusintegrations.json", ct),
            CosmosDbIntegrations = await ReadAsync<CosmosDbConnection>("cosmosdbintegrations.json", ct),
            RabbitMqIntegrations = await ReadAsync<RabbitMqIntegration>("rabbitmqintegrations.json", ct)
        };

        var errors = SnapshotValidator.Validate(snapshot);
        if (errors.Count > 0)
            throw new InvalidOperationException("Data validation failed:\n" + string.Join("\n", errors));

        _cache = snapshot;
        return snapshot;
    }

    public async Task SaveAsync(Snapshot snapshot, CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct);
        try
        {
            await SaveCoreAsync(snapshot, ct);
        }
        finally { _mutex.Release(); }
    }

    // The caller must hold _mutex.
    private async Task SaveCoreAsync(Snapshot snapshot, CancellationToken ct, bool withBackup = false)
    {
        var errors = SnapshotValidator.Validate(snapshot);
        errors.AddRange(SnapshotValidator.ValidateEnvironmentScopeChanges(_cache, snapshot));
        errors.AddRange(SnapshotValidator.ValidateInstanceIdChanges(_cache, snapshot));
        if (errors.Count > 0)
            throw new InvalidOperationException("Data validation failed:\n" + string.Join("\n", errors));

        var batch = new JsonFileBatch(_options.DataDirectory, Json);
        if (_cache is null || !ReferenceEquals(_cache.RabbitMqIntegrations, snapshot.RabbitMqIntegrations))
            batch.Add("rabbitmqintegrations.json", snapshot.RabbitMqIntegrations);

        if (_cache is null || !ReferenceEquals(_cache.Applications, snapshot.Applications))
            batch.Add("applications.json", snapshot.Applications);
        if (_cache is null || !ReferenceEquals(_cache.DataStores, snapshot.DataStores))
            batch.Add("datastores.json", snapshot.DataStores);
        if (_cache is null || !ReferenceEquals(_cache.Platforms, snapshot.Platforms))
            batch.Add("platforms.json", snapshot.Platforms);
        if (_cache is null || !ReferenceEquals(_cache.ExternalResources, snapshot.ExternalResources))
            batch.Add("externalresources.json", snapshot.ExternalResources);
        if (_cache is null || !ReferenceEquals(_cache.Accounts, snapshot.Accounts))
            batch.Add("accounts.json", snapshot.Accounts);
        if (_cache is null || !ReferenceEquals(_cache.Identities, snapshot.Identities))
            batch.Add("identities.json", snapshot.Identities);
        if (_cache is null || !ReferenceEquals(_cache.Tags, snapshot.Tags))
            batch.Add("tags.json", snapshot.Tags);
        if (_cache is null || !ReferenceEquals(_cache.Environments, snapshot.Environments))
            batch.Add("environments.json", snapshot.Environments);
        if (_cache is null || !ReferenceEquals(_cache.KumaIntegrations, snapshot.KumaIntegrations))
            batch.Add("kumaintegrations.json", snapshot.KumaIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.SecretProviders, snapshot.SecretProviders))
            batch.Add("secretproviders.json", snapshot.SecretProviders);
        if (_cache is null || !ReferenceEquals(_cache.SqlIntegrations, snapshot.SqlIntegrations))
            batch.Add("sqlintegrations.json", snapshot.SqlIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.DiscoverySchedules, snapshot.DiscoverySchedules))
            batch.Add("discoveryschedules.json", snapshot.DiscoverySchedules);
        if (_cache is null || !ReferenceEquals(_cache.IntegrationReviews, snapshot.IntegrationReviews))
            batch.Add("integrationreviews.json", snapshot.IntegrationReviews);
        if (_cache is null || !ReferenceEquals(_cache.RedisIntegrations, snapshot.RedisIntegrations))
            batch.Add("redisintegrations.json", snapshot.RedisIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.PostgreSqlIntegrations, snapshot.PostgreSqlIntegrations))
            batch.Add("postgresqlintegrations.json", snapshot.PostgreSqlIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.MongoDbIntegrations, snapshot.MongoDbIntegrations))
            batch.Add("mongodbintegrations.json", snapshot.MongoDbIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.KeycloakIntegrations, snapshot.KeycloakIntegrations))
            batch.Add("keycloakintegrations.json", snapshot.KeycloakIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.ServiceBusIntegrations, snapshot.ServiceBusIntegrations))
            batch.Add("servicebusintegrations.json", snapshot.ServiceBusIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.CosmosDbIntegrations, snapshot.CosmosDbIntegrations))
            batch.Add("cosmosdbintegrations.json", snapshot.CosmosDbIntegrations);
        if (_cache is null || !ReferenceEquals(_cache.Positions, snapshot.Positions))
            batch.Add("positions.json", snapshot.Positions);
        if (_cache is null || !ReferenceEquals(_cache.ResponsibilityTypes, snapshot.ResponsibilityTypes))
            batch.Add("responsibilitytypes.json", snapshot.ResponsibilityTypes);
        if (_cache is null || !ReferenceEquals(_cache.ResponsibilityAssignments, snapshot.ResponsibilityAssignments))
            batch.Add("responsibilityassignments.json", snapshot.ResponsibilityAssignments);
        if (_cache is null || !ReferenceEquals(_cache.Risks, snapshot.Risks))
            batch.Add("risks.json", snapshot.Risks);
        if (_cache is null || !ReferenceEquals(_cache.MessageBrokers, snapshot.MessageBrokers))
            batch.Add("messagebrokers.json", snapshot.MessageBrokers);
        if (snapshot.PasswordGeneratorConfig is not null && (_cache is null || !ReferenceEquals(_cache.PasswordGeneratorConfig, snapshot.PasswordGeneratorConfig)))
            batch.Add("passwordgeneratorconfig.json", snapshot.PasswordGeneratorConfig);
        if (_cache is null || !ReferenceEquals(_cache.SecurityContext, snapshot.SecurityContext))
            batch.Add("securitycontext.json", snapshot.SecurityContext);
        if (_cache is null || !ReferenceEquals(_cache.AppSettings, snapshot.AppSettings))
            batch.Add("appsettings.json", snapshot.AppSettings);
        if (_cache is null || !ReferenceEquals(_cache.AzureIntegrationManager, snapshot.AzureIntegrationManager))
            batch.Add("azureintegrationmanager.json", snapshot.AzureIntegrationManager);
        if (_cache is null || !ReferenceEquals(_cache.License, snapshot.License))
            batch.Add("license.json", snapshot.License);

        // Stage the backup from the original files while holding the same lock.
        // Publish it last so a failed import keeps the previous recovery point.
        if (withBackup)
            batch.AddFile("fuse-data.bak", WriteBackupAsync);
        await batch.SaveAsync(ct);

        _cache = snapshot; // swap the in-memory snapshot
        Changed?.Invoke(snapshot);
    }

    public Task UpdateAsync(Func<Snapshot, Snapshot> mutate, CancellationToken ct = default)
        => UpdateCoreAsync(mutate, withBackup: false, ct);

    public Task UpdateWithBackupAsync(Func<Snapshot, Snapshot> mutate, CancellationToken ct = default)
        => UpdateCoreAsync(mutate, withBackup: true, ct);

    private async Task UpdateCoreAsync(Func<Snapshot, Snapshot> mutate, bool withBackup, CancellationToken ct)
    {
        await _mutex.WaitAsync(ct);
        try
        {
            // Read and mutate only after acquiring the lock, so queued updates use
            // the snapshot published by the previous successful save.
            var current = _cache ?? await LoadCoreAsync(ct);
            var next = mutate(current);
            // A rejected edit returns the input snapshot. No change should be
            // published to history or interrupt an in-flight health check.
            if (!ReferenceEquals(next, current))
                await SaveCoreAsync(next, ct, withBackup);
        }
        finally { _mutex.Release(); }
    }

    public async Task CreateBackupAsync(CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct);
        try
        {
            var batch = new JsonFileBatch(_options.DataDirectory, Json);
            batch.AddFile("fuse-data.bak", WriteBackupAsync);
            await batch.SaveAsync(ct);
        }
        finally { _mutex.Release(); }
    }

    private async Task WriteBackupAsync(Stream stream, CancellationToken ct)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var path in Directory.EnumerateFiles(_options.DataDirectory, "*.json"))
        {
            ct.ThrowIfCancellationRequested();
            var entry = archive.CreateEntry(Path.GetFileName(path), CompressionLevel.Optimal);
            await using var source = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true);
            await using var destination = entry.Open();
            await source.CopyToAsync(destination, ct);
        }
    }

    private async Task<IReadOnlyList<T>> ReadAsync<T>(string file, CancellationToken ct)
    {
        var path = Path.Combine(_options.DataDirectory, file);
        if (!File.Exists(path)) return Array.Empty<T>();
        await using var fs = File.OpenRead(path);
        return (await JsonSerializer.DeserializeAsync<IReadOnlyList<T>>(fs, Json, ct)) ?? Array.Empty<T>();
    }

    private async Task<IReadOnlyList<Platform>> ReadPlatformsAsync(CancellationToken ct)
    {
        const string file = "platforms.json";
        var path = Path.Combine(_options.DataDirectory, file);
        if (!File.Exists(path)) return Array.Empty<Platform>();

        var root = JsonNode.Parse(await File.ReadAllTextAsync(path, ct)) as JsonArray ?? [];
        var migrated = false;
        foreach (var platform in root.OfType<JsonObject>())
        {
            if (platform.TryGetPropertyValue("ipAddress", out var legacy))
            {
                if (!platform.ContainsKey("ipAddresses"))
                {
                    var addresses = new JsonArray();
                    if (legacy is JsonValue value && value.TryGetValue<string>(out var address) && !string.IsNullOrWhiteSpace(address))
                        addresses.Add(address);
                    platform["ipAddresses"] = addresses;
                }
                platform.Remove("ipAddress");
                migrated = true;
            }
            else if (!platform.ContainsKey("ipAddresses"))
            {
                platform["ipAddresses"] = new JsonArray();
                migrated = true;
            }
        }

        if (migrated)
        {
            var tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, root.ToJsonString(Json), ct);
            File.Move(tmp, path, overwrite: true);
        }

        return root.Deserialize<IReadOnlyList<Platform>>(Json) ?? Array.Empty<Platform>();
    }

    private async Task<SecurityContext> ReadSecurityContextAsync(string file, CancellationToken ct)
    {
        var path = Path.Combine(_options.DataDirectory, file);
        if (!File.Exists(path))
        {
            return new SecurityContext(SecurityPosture.Unrestricted,
                Array.Empty<FuseRole>(),
                Array.Empty<FuseUser>(),
                Array.Empty<FuseApiKey>(),
                Array.Empty<Session>()
            );
        }

        await using var fs = File.OpenRead(path);
        return (await JsonSerializer.DeserializeAsync<SecurityContext>(fs, Json, ct))
            ?? new SecurityContext(SecurityPosture.Unrestricted,
                Array.Empty<FuseRole>(),
                Array.Empty<FuseUser>(),
                Array.Empty<FuseApiKey>(),
                Array.Empty<Session>()
            );
    }

    private async Task<T?> ReadObjectAsync<T>(string file, CancellationToken ct) where T : class
    {
        var path = Path.Combine(_options.DataDirectory, file);
        if (!File.Exists(path)) return null;
        await using var fs = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(fs, Json, ct);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _mutex.Dispose();
        GC.SuppressFinalize(this);
    }
}
