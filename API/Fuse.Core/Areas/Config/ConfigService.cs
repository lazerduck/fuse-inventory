using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.Logging;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Services;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Fuse.Core.Areas.Config;

public interface IConfigService
{
    Task<string> ExportAsync(ConfigFormat format, CancellationToken ct = default);
    Task<string> GetTemplateAsync(ConfigFormat format, CancellationToken ct = default);
    Task ImportAsync(string content, ConfigFormat format, CancellationToken ct = default);
}

public enum ConfigFormat
{
    Json,
    Yaml
}

public class ConfigService : IConfigService
{
    private readonly IFuseStore _store;
    private readonly IAuditService _auditService;
    private readonly ILogService _logService;
    private readonly ICurrentUser _currentUser;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(info =>
        {
            // Revisions belong to the live inventory. Do not restore concurrency
            // tokens from a backup or include them in exported configuration.
            if (info.Type == typeof(Models.Application))
                info.Properties.Single(p => p.Name == "revision").ShouldSerialize = static (_, _) => false;
        }),
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly ISerializer YamlSerializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithAttributeOverride<Models.Application>(app => app.Revision, new YamlIgnoreAttribute())
        .WithTypeConverter(new UriConverter())
        .DisableAliases()
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .Build();

    private static readonly IDeserializer YamlDeserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new UriConverter())
        .IgnoreUnmatchedProperties()
        .WithNodeTypeResolver(new ReadOnlyListResolver())
        .WithObjectFactory(new RecordFriendlyObjectFactory())
        .Build();

    public ConfigService(IFuseStore store, IAuditService auditService, ILogService logService, ICurrentUser currentUser)
    {
        _store = store;
        _auditService = auditService;
        _logService = logService;
        _currentUser = currentUser;
    }

    public async Task<string> ExportAsync(ConfigFormat format, CancellationToken ct = default)
    {
        var snapshot = await _store.GetAsync(ct);
        var config = new ConfigSnapshot
        {
            Applications = snapshot.Applications.ToList(),
            DataStores = snapshot.DataStores.ToList(),
            Platforms = snapshot.Platforms.ToList(),
            ExternalResources = snapshot.ExternalResources.ToList(),
            Accounts = snapshot.Accounts.ToList(),
            Identities = snapshot.Identities.ToList(),
            Tags = snapshot.Tags.ToList(),
            Environments = snapshot.Environments.ToList(),
            KumaIntegrations = snapshot.KumaIntegrations.ToList()
        };

        var result = format switch
        {
            ConfigFormat.Json => JsonSerializer.Serialize(config, JsonOptions),
            ConfigFormat.Yaml => YamlSerializer.Serialize(config),
            _ => throw new ArgumentException($"Unsupported format: {format}")
        };

        await _auditService.LogAsync(AuditHelper.CreateLog(
            AuditAction.ConfigExported,
            AuditArea.Config,
            _currentUser.UserName,
            _currentUser.UserId,
            null,
            new
            {
                Format = format.ToString(),
                ItemCount = config.Applications.Count + config.DataStores.Count + config.Platforms.Count
            }), ct);

        await _logService.LogAsync(new SystemLogEntry
        {
            Timestamp = DateTime.UtcNow,
            Level = LogLevel.Info,
            Area = "Config",
            Message = $"Configuration export completed ({format}).",
            Details = JsonSerializer.Serialize(new
            {
                Format = format.ToString(),
                ApplicationCount = config.Applications.Count,
                DataStoreCount = config.DataStores.Count,
                PlatformCount = config.Platforms.Count
            })
        }, ct);

        return result;
    }

    public Task<string> GetTemplateAsync(ConfigFormat format, CancellationToken ct = default)
    {
        var template = new ConfigSnapshot
        {
            Applications = new List<Models.Application>
            {
                new Models.Application(
                    Id: Guid.NewGuid(),
                    Name: "Example App",
                    Version: "1.0.0",
                    Description: "An example application",
                    Owner: "Team Name",
                    Notes: "Additional notes",
                    Framework: ".NET 8",
                    RepositoryUri: new Uri("https://github.com/org/repo"),
                    Icon: null,
                    TagIds: new HashSet<Guid>(),
                    Instances: Array.Empty<ApplicationInstance>(),
                    Pipelines: Array.Empty<ApplicationPipeline>(),
                    CreatedAt: DateTime.UtcNow,
                    UpdatedAt: DateTime.UtcNow
                )
            },
            DataStores = new List<Models.DataStore>
            {
                new Models.DataStore(
                    Id: Guid.NewGuid(),
                    Name: "Example Database",
                    Description: "An example database",
                    Kind: "PostgreSQL",
                    EnvironmentId: Guid.Empty,
                    PlatformId: null,
                    ConnectionUri: new Uri("postgres://localhost:5432/db"),
                    TagIds: new HashSet<Guid>(),
                    CreatedAt: DateTime.UtcNow,
                    UpdatedAt: DateTime.UtcNow
                )
            },
            Platforms = new List<Models.Platform>
            {
                new Models.Platform(
                    Id: Guid.NewGuid(),
                    DisplayName: "Example Platform",
                    DnsName: "platform.example.com",
                    Os: "linux",
                    Kind: PlatformKind.Server,
                    IpAddresses: ["10.0.0.1"],
                    Notes: "An example platform",
                    TagIds: new HashSet<Guid>(),
                    CreatedAt: DateTime.UtcNow,
                    UpdatedAt: DateTime.UtcNow
                )
            },
            Environments = new List<EnvironmentInfo>
            {
                new EnvironmentInfo(
                    Id: Guid.NewGuid(),
                    Name: "Production",
                    Description: "Production environment",
                    TagIds: new HashSet<Guid>()
                )
            },
            Tags = new List<Models.Tag>
            {
                new Models.Tag(
                    Id: Guid.NewGuid(),
                    Name: "Critical",
                    Description: "Critical systems",
                    Color: TagColor.Red
                )
            },
            ExternalResources = new List<Models.ExternalResource>
            {
                new Models.ExternalResource(
                    Id: Guid.NewGuid(),
                    Name: "External API",
                    Description: "Third-party API",
                    ResourceUri: new Uri("https://api.example.com"),
                    TagIds: new HashSet<Guid>(),
                    CreatedAt: DateTime.UtcNow,
                    UpdatedAt: DateTime.UtcNow
                )
            },
            Accounts = new List<Models.Account>(),
            Identities = new List<Models.Identity>()
        };

        var result = format switch
        {
            ConfigFormat.Json => JsonSerializer.Serialize(template, JsonOptions),
            ConfigFormat.Yaml => YamlSerializer.Serialize(template),
            _ => throw new ArgumentException($"Unsupported format: {format}")
        };

        return Task.FromResult(result);
    }

    public async Task ImportAsync(string content, ConfigFormat format, CancellationToken ct = default)
    {
        ConfigSnapshot imported;

        try
        {
            imported = format switch
            {
                ConfigFormat.Json => JsonSerializer.Deserialize<ConfigSnapshot>(content, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize JSON content"),
                ConfigFormat.Yaml => YamlDeserializer.Deserialize<ConfigSnapshot>(content)
                    ?? throw new InvalidOperationException("Failed to deserialize YAML content"),
                _ => throw new ArgumentException($"Unsupported format: {format}")
            };
        }
        catch (Exception ex)
        {
            await _logService.LogAsync(new SystemLogEntry
            {
                Timestamp = DateTime.UtcNow,
                Level = LogLevel.Error,
                Area = "Config",
                Message = $"Configuration import parsing failed ({format}).",
                Details = JsonSerializer.Serialize(new
                {
                    Format = format.ToString(),
                    ContentLength = content.Length
                }),
                Exception = ex.ToString()
            }, ct);

            throw new InvalidOperationException($"Failed to parse {format} content: {ex.Message}", ex);
        }

        ValidateImport(imported);

        Snapshot Merge(Snapshot current)
        {
            // Create lookup dictionaries for existing data
            var existingApps = current.Applications.ToDictionary(a => a.Id);
            var existingDataStores = current.DataStores.ToDictionary(d => d.Id);
            var existingPlatforms = current.Platforms.ToDictionary(s => s.Id);
            var existingExternalResources = current.ExternalResources.ToDictionary(e => e.Id);
            var existingAccounts = current.Accounts.ToDictionary(a => a.Id);
            var existingIdentities = current.Identities.ToDictionary(i => i.Id);
            var existingTags = current.Tags.ToDictionary(t => t.Id);
            var existingEnvironments = current.Environments.ToDictionary(e => e.Id);
            var existingKumaIntegrations = current.KumaIntegrations.ToDictionary(k => k.Id);

            // Merge imported data - update existing or add new
            foreach (var app in imported.Applications)
            {
                // Records contain collections with reference equality. Compare their
                // persisted values so identical replays keep a valid draft open.
                if (existingApps.TryGetValue(app.Id, out var existing) &&
                    JsonSerializer.Serialize(existing, JsonOptions) == JsonSerializer.Serialize(app, JsonOptions))
                    continue;

                existingApps[app.Id] = app with { Revision = Guid.NewGuid() };
            }

            foreach (var ds in imported.DataStores)
            {
                existingDataStores[ds.Id] = ds;
            }

            foreach (var platform in imported.Platforms)
            {
                existingPlatforms[platform.Id] = platform;
            }

            foreach (var resource in imported.ExternalResources)
            {
                existingExternalResources[resource.Id] = resource;
            }

            foreach (var account in imported.Accounts)
            {
                existingAccounts[account.Id] = account;
            }

            foreach (var identity in imported.Identities)
            {
                existingIdentities[identity.Id] = identity;
            }

            foreach (var tag in imported.Tags)
            {
                existingTags[tag.Id] = tag;
            }

            foreach (var env in imported.Environments)
            {
                existingEnvironments[env.Id] = env;
            }

            foreach (var kumaIntegration in imported.KumaIntegrations)
            {
                existingKumaIntegrations[kumaIntegration.Id] = kumaIntegration;
            }

            return new Snapshot(
                Applications: existingApps.Values.ToList(),
                DataStores: existingDataStores.Values.ToList(),
                Platforms: existingPlatforms.Values.ToList(),
                ExternalResources: existingExternalResources.Values.ToList(),
                Accounts: existingAccounts.Values.ToList(),
                Identities: existingIdentities.Values.ToList(),
                Tags: existingTags.Values.ToList(),
                Environments: existingEnvironments.Values.ToList(),
                KumaIntegrations: existingKumaIntegrations.Values.ToList(),
                SecretProviders: current.SecretProviders,
                SqlIntegrations: current.SqlIntegrations,
                Positions: current.Positions,
                ResponsibilityTypes: current.ResponsibilityTypes,
                ResponsibilityAssignments: current.ResponsibilityAssignments,
                Risks: current.Risks,
                MessageBrokers: current.MessageBrokers,
                SecurityContext: current.SecurityContext,
                AppSettings: current.AppSettings,
                PasswordGeneratorConfig: current.PasswordGeneratorConfig,
                AzureIntegrationManager: current.AzureIntegrationManager,
                License: current.License
            )
            {
                DiscoverySchedules = current.DiscoverySchedules,
                IntegrationReviews = current.IntegrationReviews,
                RedisIntegrations = current.RedisIntegrations,
                PostgreSqlIntegrations = current.PostgreSqlIntegrations,
                MongoDbIntegrations = current.MongoDbIntegrations,
                KeycloakIntegrations = current.KeycloakIntegrations,
                ServiceBusIntegrations = current.ServiceBusIntegrations,
                CosmosDbIntegrations = current.CosmosDbIntegrations,
                RabbitMqIntegrations = current.RabbitMqIntegrations
            };
        }

        if (_store is IBackupCapableFuseStore persistent)
            await persistent.UpdateWithBackupAsync(Merge, ct);
        else
            await _store.UpdateAsync(Merge, ct);

        await _auditService.LogAsync(AuditHelper.CreateLog(
            AuditAction.ConfigImported,
            AuditArea.Config,
            _currentUser.UserName,
            _currentUser.UserId,
            null,
            new
            {
                Format = format.ToString(),
                ApplicationCount = imported.Applications.Count,
                DataStoreCount = imported.DataStores.Count,
                PlatformCount = imported.Platforms.Count,
                AccountCount = imported.Accounts.Count,
                KumaIntegrationCount = imported.KumaIntegrations.Count
            }), ct);

        await _logService.LogAsync(new SystemLogEntry
        {
            Timestamp = DateTime.UtcNow,
            Level = LogLevel.Info,
            Area = "Config",
            Message = $"Configuration import completed ({format}).",
            Details = JsonSerializer.Serialize(new
            {
                Format = format.ToString(),
                ApplicationCount = imported.Applications.Count,
                DataStoreCount = imported.DataStores.Count,
                PlatformCount = imported.Platforms.Count,
                AccountCount = imported.Accounts.Count,
                KumaIntegrationCount = imported.KumaIntegrations.Count
            })
        }, ct);
    }

    private static void ValidateImport(ConfigSnapshot config)
    {
        // A merge replaces a whole record by ID. Validate the input before
        // building dictionaries, which would otherwise hide repeated IDs.
        static void CheckRows<T>(IReadOnlyList<T>? rows, string path, Func<T, Guid> key) where T : class
        {
            if (rows is null)
                throw new InvalidOperationException($"Missing {path}. Provide a list, using [] for an empty list.");

            var seen = new HashSet<Guid>();
            foreach (var row in rows)
            {
                var id = row is null ? Guid.Empty : key(row);
                if (id == Guid.Empty)
                    throw new InvalidOperationException($"A record in {path} is missing its ID.");
                if (!seen.Add(id))
                    throw new InvalidOperationException($"Duplicate ID {id} in {path}. Include each record only once.");
            }
        }

        CheckRows(config.Applications, "applications", app => app.Id);
        CheckRows(config.DataStores, "dataStores", store => store.Id);
        CheckRows(config.Platforms, "platforms", platform => platform.Id);
        CheckRows(config.ExternalResources, "externalResources", resource => resource.Id);
        CheckRows(config.Accounts, "accounts", account => account.Id);
        CheckRows(config.Identities, "identities", identity => identity.Id);
        CheckRows(config.Tags, "tags", tag => tag.Id);
        CheckRows(config.Environments, "environments", env => env.Id);
        CheckRows(config.KumaIntegrations, "kumaIntegrations", integration => integration.Id);

        foreach (var app in config.Applications)
        {
            CheckRows(app.Instances, $"application {app.Id} instances", instance => instance.Id);
            CheckRows(app.Pipelines, $"application {app.Id} pipelines", pipeline => pipeline.Id);
            foreach (var instance in app.Instances)
                CheckRows(instance.Dependencies, $"instance {instance.Id} dependencies", dependency => dependency.Id);
        }
        foreach (var account in config.Accounts)
            CheckRows(account.Grants, $"account {account.Id} grants", grant => grant.Id);
        foreach (var identity in config.Identities)
            CheckRows(identity.Assignments, $"identity {identity.Id} assignments", assignment => assignment.Id);
        foreach (var integration in config.KumaIntegrations)
            if (integration.EnvironmentIds is null)
                throw new InvalidOperationException($"Missing environmentIds for Kuma integration {integration.Id}.");
        foreach (var platform in config.Platforms)
        {
            if (platform.IpAddresses is null)
                throw new InvalidOperationException($"Missing ipAddresses for platform {platform.Id}.");
            if (platform.Nodes is null) continue;
            CheckRows(platform.Nodes, $"platform {platform.Id} nodes", node => node.Id);
            if (platform.Nodes.Any(node => node.IpAddresses is null))
                throw new InvalidOperationException($"Missing node ipAddresses for platform {platform.Id}.");
        }
    }

    public class ConfigSnapshot
    {
        public List<Models.Application> Applications { get; set; } = new();
        public List<Models.DataStore> DataStores { get; set; } = new();
        public List<Models.Platform> Platforms { get; set; } = new();
        public List<Models.ExternalResource> ExternalResources { get; set; } = new();
        public List<Models.Account> Accounts { get; set; } = new();
        public List<Models.Identity> Identities { get; set; } = new();
        public List<Models.Tag> Tags { get; set; } = new();
        public List<EnvironmentInfo> Environments { get; set; } = new();
        public List<Models.KumaIntegration> KumaIntegrations { get; set; } = new();
    }

    private sealed class UriConverter : IYamlTypeConverter
    {
        public bool Accepts(Type type) => type == typeof(Uri);

        public object? ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
        {
            if (parser.TryConsume<Scalar>(out var scalar))
            {
                if (scalar.Style == ScalarStyle.Plain && scalar.Value is "" or "~" or "null")
                    return null;
                return new Uri(scalar.Value, UriKind.RelativeOrAbsolute);
            }

            // Older exports serialized the entire System.Uri. YamlDotNet sometimes
            // aliased both string representations back to the enclosing mapping.
            // Ignore those self-references and read the original escaped components.
            parser.Consume<MappingStart>();
            var fields = new Dictionary<string, string>();
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var key = parser.Consume<Scalar>().Value;
                if (parser.TryConsume<Scalar>(out var field))
                    fields[key] = field.Value;
                else
                    parser.SkipThisAndNestedEvents();
            }

            var original = fields.GetValueOrDefault("originalString") ?? fields.GetValueOrDefault("absoluteUri");
            if (!string.IsNullOrWhiteSpace(original))
                return new Uri(original, UriKind.RelativeOrAbsolute);

            if (fields.TryGetValue("scheme", out var scheme) &&
                fields.TryGetValue("authority", out var authority) &&
                fields.TryGetValue("pathAndQuery", out var pathAndQuery))
            {
                var user = fields.GetValueOrDefault("userInfo");
                var prefix = string.IsNullOrEmpty(user) ? "" : $"{user}@";
                var fragment = fields.GetValueOrDefault("fragment");
                return new Uri($"{scheme}://{prefix}{authority}{pathAndQuery}{fragment}", UriKind.Absolute);
            }

            throw new YamlException("Expected a URI string or an exported URI with complete URL components.");
        }

        public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer) =>
            serializer(((Uri)value!).OriginalString);
    }

    // YamlDotNet selects the sequence deserializer before asking the object
    // factory to create a value. Resolve the writable type at that earlier step.
    private sealed class ReadOnlyListResolver : INodeTypeResolver
    {
        public bool Resolve(NodeEvent? nodeEvent, ref Type currentType)
        {
            if (nodeEvent is not SequenceStart || !currentType.IsGenericType ||
                currentType.GetGenericTypeDefinition() != typeof(IReadOnlyList<>))
                return false;

            currentType = typeof(List<>).MakeGenericType(currentType.GetGenericArguments());
            return true;
        }
    }

    internal class RecordFriendlyObjectFactory : YamlDotNet.Serialization.ObjectFactories.DefaultObjectFactory
    {
        public override object Create(Type type)
        {
            // For records, find a constructor and create with default values
            if (type.IsClass || type.IsValueType)
            {
                var constructors = type.GetConstructors();
                if (constructors.Length > 0)
                {
                    var ctor = constructors.OrderBy(c => c.GetParameters().Length).First();
                    var parameters = ctor.GetParameters();
                    var nullability = new NullabilityInfoContext();
                    var args = parameters.Select(p => p.HasDefaultValue ? p.DefaultValue :
                        nullability.Create(p).ReadState == NullabilityState.Nullable ? null :
                        GetDefaultValue(p.ParameterType)).ToArray();
                    
                    try
                    {
                        return ctor.Invoke(args);
                    }
                    catch
                    {
                        // Fall back to default behavior
                    }
                }
            }
            
            return base.Create(type);
        }

        private static object? GetDefaultValue(Type type)
        {
            if (type == typeof(string))
                return string.Empty;
            if (type == typeof(Guid))
                return Guid.Empty;
            if (type == typeof(DateTime))
                return DateTime.MinValue;
            if (type == typeof(Uri))
                return null;
            if (type.IsValueType)
                return Activator.CreateInstance(type);
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>))
            {
                return Activator.CreateInstance(type);
            }
            // Only an explicit YAML sequence should yield a list. Keep missing
            // child records distinguishable from a deliberate empty sequence.
            return null;
        }
    }
}
