using System.Text.Json.Serialization;

namespace Fuse.Core.Models;

public record ApplicationHealth
(
    Guid ApplicationId,
    bool VersionSet,
    bool DescriptionSet,
    bool OwnerSet,
    bool FrameworkSet,
    int TagCount,
    int PipelineCount,
    List<ApplicationInstanceHealth> InstanceHealths
)
{
    public static ApplicationHealth FromApplication(Application application)
    {
        var instanceHealths = application.Instances.Select(instance =>
            new ApplicationInstanceHealth(
                instance.Id,
                instance.PlatformId != null,
                instance.BaseUri != null,
                instance.HealthUri != null,
                instance.OpenApiUri != null,
                !string.IsNullOrWhiteSpace(instance.Version),
                instance.Dependencies.Count,
                instance.TagIds.Count
            )
        ).ToList();

        return new ApplicationHealth(
            application.Id,
            !string.IsNullOrWhiteSpace(application.Version),
            !string.IsNullOrWhiteSpace(application.Description),
            !string.IsNullOrWhiteSpace(application.Owner),
            !string.IsNullOrWhiteSpace(application.Framework),
            application.TagIds.Count,
            application.Pipelines.Count,
            instanceHealths
        );
    }

    public IReadOnlyList<DocumentationGap> DocumentationGaps
    {
        get
        {
            var gaps = new List<DocumentationGap>();
            if (!DescriptionSet) gaps.Add(new("application", "description", "required"));
            if (!VersionSet) gaps.Add(new("application", "version", "recommended"));
            if (!FrameworkSet) gaps.Add(new("application", "framework", "recommended"));
            if (!OwnerSet) gaps.Add(new("application", "owner", "recommended"));

            foreach (var instance in InstanceHealths)
            {
                if (!instance.PlatformSet) gaps.Add(new("instance", "platformId", "required", instance.InstanceId));
                if (!instance.BaseUriSet) gaps.Add(new("instance", "baseUri", "required", instance.InstanceId));
                if (!instance.HealthUriSet) gaps.Add(new("instance", "healthUri", "required", instance.InstanceId));
                if (!instance.OpenApiUriSet) gaps.Add(new("instance", "openApiUri", "required", instance.InstanceId));
                if (!instance.VersionSet) gaps.Add(new("instance", "version", "required", instance.InstanceId));
            }

            return gaps;
        }
    }
}

public sealed record DocumentationGap(
    string Scope,
    string Field,
    string Severity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? InstanceId = null);

public record ApplicationInstanceHealth
(
    Guid InstanceId,
    bool PlatformSet,
    bool BaseUriSet,
    bool HealthUriSet,
    bool OpenApiUriSet,
    bool VersionSet,
    int DependencyCount,
    int TagCount
);
