namespace Fuse.Core.Models;

public record Application
(
    Guid Id,
    string Name,
    string? Version,
    string? Description,
    string? Owner,
    string? Notes,
    string? Framework,
    Uri? RepositoryUri,
    string? Icon,
    HashSet<Guid> TagIds,
    IReadOnlyList<ApplicationInstance> Instances,
    IReadOnlyList<ApplicationPipeline> Pipelines,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    Guid Revision = default
);

public record ApplicationPipeline
(
    Guid Id,
    string Name,
    Uri? PipelineUri
);

public record ApplicationInstance
(
    Guid Id,
    Guid EnvironmentId,
    Guid? PlatformId,
    Uri? BaseUri,
    Uri? HealthUri,
    Uri? OpenApiUri,
    string? Version,
    IReadOnlyList<ApplicationInstanceDependency> Dependencies,
    HashSet<Guid> TagIds,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    SecretBinding? ApiKey = null,
    Guid? AppConfigurationProviderId = null,
    string? AppConfigurationKeySuffix = null
)
{
    // Keep only an opaque, enrolment-scoped association. Live container metadata
    // belongs to the reporting store and must not leak through application reads.
    public IReadOnlyList<DockerHostingEvidence>? DockerEvidence { get; init; }
}

public sealed record DockerHostingEvidence(Guid WorkloadId, DateTime ConfirmedAt, Guid? SourceId = null);

public record ApplicationInstanceDependency
(
    Guid Id,
    Guid TargetId,
    TargetKind TargetKind,
    int? Port,
    DependencyAuthKind AuthKind,
    Guid? AccountId,
    Guid? IdentityId,
    DependencySeverity Severity = DependencySeverity.Full,
    DependencyInteraction Interaction = DependencyInteraction.DependsOn,
    Guid? ChannelId = null,
    string? Subscription = null,
    string? Purpose = null
)
{
    // Only a successful, rechecked import sets this. Session names and traffic stay out of inventory.
    public DateTime? DiscoveryConfirmedAt { get; init; }
}
