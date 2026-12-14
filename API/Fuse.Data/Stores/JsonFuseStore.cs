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
    private async Task SaveCoreAsync(Snapshot snapshot, CancellationToken ct)
    {
        var errors = SnapshotValidator.Validate(snapshot);
        errors.AddRange(SnapshotValidator.ValidateEnvironmentScopeChanges(_cache, snapshot));
        errors.AddRange(SnapshotValidator.ValidateInstanceIdChanges(_cache, snapshot));
        if (errors.Count > 0)
            throw new InvalidOperationException("Data validation failed:\n" + string.Join("\n", errors));

        var writeTasks = new List<Task>();
        if (_cache is null || !ReferenceEquals(_cache.RabbitMqIntegrations, snapshot.RabbitMqIntegrations))
            writeTasks.Add(WriteAsync("rabbitmqintegrations.json", snapshot.RabbitMqIntegrations, ct));

        if (_cache is null || !ReferenceEquals(_cache.Applications, snapshot.Applications))
            writeTasks.Add(WriteAsync("applications.json", snapshot.Applications, ct));
        if (_cache is null || !ReferenceEquals(_cache.DataStores, snapshot.DataStores))
            writeTasks.Add(WriteAsync("datastores.json", snapshot.DataStores, ct));
        if (_cache is null || !ReferenceEquals(_cache.Platforms, snapshot.Platforms))
            writeTasks.Add(WriteAsync("platforms.json", snapshot.Platforms, ct));
        if (_cache is null || !ReferenceEquals(_cache.ExternalResources, snapshot.ExternalResources))
            writeTasks.Add(WriteAsync("externalresources.json", snapshot.ExternalResources, ct));
        if (_cache is null || !ReferenceEquals(_cache.Accounts, snapshot.Accounts))
            writeTasks.Add(WriteAsync("accounts.json", snapshot.Accounts, ct));
        if (_cache is null || !ReferenceEquals(_cache.Identities, snapshot.Identities))
            writeTasks.Add(WriteAsync("identities.json", snapshot.Identities, ct));
        if (_cache is null || !ReferenceEquals(_cache.Tags, snapshot.Tags))
            writeTasks.Add(WriteAsync("tags.json", snapshot.Tags, ct));
        if (_cache is null || !ReferenceEquals(_cache.Environments, snapshot.Environments))
            writeTasks.Add(WriteAsync("environments.json", snapshot.Environments, ct));
        if (_cache is null || !ReferenceEquals(_cache.KumaIntegrations, snapshot.KumaIntegrations))
            writeTasks.Add(WriteAsync("kumaintegrations.json", snapshot.KumaIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.SecretProviders, snapshot.SecretProviders))
            writeTasks.Add(WriteAsync("secretproviders.json", snapshot.SecretProviders, ct));
        if (_cache is null || !ReferenceEquals(_cache.SqlIntegrations, snapshot.SqlIntegrations))
            writeTasks.Add(WriteAsync("sqlintegrations.json", snapshot.SqlIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.IntegrationReviews, snapshot.IntegrationReviews))
            writeTasks.Add(WriteAsync("integrationreviews.json", snapshot.IntegrationReviews, ct));
        if (_cache is null || !ReferenceEquals(_cache.RedisIntegrations, snapshot.RedisIntegrations))
            writeTasks.Add(WriteAsync("redisintegrations.json", snapshot.RedisIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.PostgreSqlIntegrations, snapshot.PostgreSqlIntegrations))
            writeTasks.Add(WriteAsync("postgresqlintegrations.json", snapshot.PostgreSqlIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.MongoDbIntegrations, snapshot.MongoDbIntegrations))
            writeTasks.Add(WriteAsync("mongodbintegrations.json", snapshot.MongoDbIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.KeycloakIntegrations, snapshot.KeycloakIntegrations))
            writeTasks.Add(WriteAsync("keycloakintegrations.json", snapshot.KeycloakIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.ServiceBusIntegrations, snapshot.ServiceBusIntegrations))
            writeTasks.Add(WriteAsync("servicebusintegrations.json", snapshot.ServiceBusIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.CosmosDbIntegrations, snapshot.CosmosDbIntegrations))
            writeTasks.Add(WriteAsync("cosmosdbintegrations.json", snapshot.CosmosDbIntegrations, ct));
        if (_cache is null || !ReferenceEquals(_cache.Positions, snapshot.Positions))
            writeTasks.Add(WriteAsync("positions.json", snapshot.Positions, ct));
        if (_cache is null || !ReferenceEquals(_cache.ResponsibilityTypes, snapshot.ResponsibilityTypes))
            writeTasks.Add(WriteAsync("responsibilitytypes.json", snapshot.ResponsibilityTypes, ct));
        if (_cache is null || !ReferenceEquals(_cache.ResponsibilityAssignments, snapshot.ResponsibilityAssignments))
            writeTasks.Add(WriteAsync("responsibilityassignments.json", snapshot.ResponsibilityAssignments, ct));
        if (_cache is null || !ReferenceEquals(_cache.Risks, snapshot.Risks))
            writeTasks.Add(WriteAsync("risks.json", snapshot.Risks, ct));
        if (_cache is null || !ReferenceEquals(_cache.MessageBrokers, snapshot.MessageBrokers))
            writeTasks.Add(WriteAsync("messagebrokers.json", snapshot.MessageBrokers, ct));
        if (snapshot.PasswordGeneratorConfig is not null && (_cache is null || !ReferenceEquals(_cache.PasswordGeneratorConfig, snapshot.PasswordGeneratorConfig)))
            writeTasks.Add(WriteAsync("passwordgeneratorconfig.json", snapshot.PasswordGeneratorConfig, ct));
        if (_cache is null || !ReferenceEquals(_cache.SecurityContext, snapshot.SecurityContext))
            writeTasks.Add(WriteAsync("securitycontext.json", snapshot.SecurityContext, ct));
        if (_cache is null || !ReferenceEquals(_cache.AppSettings, snapshot.AppSettings))
            writeTasks.Add(WriteAsync("appsettings.json", snapshot.AppSettings, ct));
        if (_cache is null || !ReferenceEquals(_cache.AzureIntegrationManager, snapshot.AzureIntegrationManager))
            writeTasks.Add(WriteAsync("azureintegrationmanager.json", snapshot.AzureIntegrationManager, ct));
        if (_cache is null || !ReferenceEquals(_cache.License, snapshot.License))
            writeTasks.Add(WriteAsync("license.json", snapshot.License, ct));

        if (writeTasks.Count > 0)
            await Task.WhenAll(writeTasks);

        _cache = snapshot; // swap the in-memory snapshot
        Changed?.Invoke(snapshot);
    }

    public async Task UpdateAsync(Func<Snapshot, Snapshot> mutate, CancellationToken ct = default)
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
                await SaveCoreAsync(next, ct);
        }
        finally { _mutex.Release(); }
    }

    public async Task CreateBackupAsync(CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct);
        try
        {
            var backupPath = Path.Combine(_options.DataDirectory, "fuse-data.bak");
            var temporaryPath = backupPath + ".tmp";

            try
            {
                await using (var stream = new FileStream(
                    temporaryPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
                {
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

                File.Move(temporaryPath, backupPath, overwrite: true);
            }
            catch
            {
                File.Delete(temporaryPath);
                throw;
            }
        }
        finally
        {
            _mutex.Release();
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

    private async Task WriteAsync<T>(string file, IReadOnlyList<T> value, CancellationToken ct)
    {
        var path = Path.Combine(_options.DataDirectory, file);
        var tmp = path + ".tmp";
        await using (var fs = File.Create(tmp))
        {
            await JsonSerializer.SerializeAsync(fs, value, Json, ct);
        }
        File.Move(tmp, path, overwrite: true);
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

    private async Task WriteAsync<T>(string file, T value, CancellationToken ct)
    {
        var path = Path.Combine(_options.DataDirectory, file);
        var tmp = path + ".tmp";
        await using (var fs = File.Create(tmp))
        {
            await JsonSerializer.SerializeAsync(fs, value, Json, ct);
        }
        File.Move(tmp, path, overwrite: true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _mutex.Dispose();
        GC.SuppressFinalize(this);
    }
}
