using Microsoft.AspNetCore.Authorization;
using System.ComponentModel;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Environment;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.Tag;
using Fuse.Core.Commands;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ApplicationModel = Fuse.Core.Models.Application;

namespace Fuse.MCP;

[McpServerToolType]
public sealed class ApplicationTools(
    IApplicationService applications,
    IApplicationHealthService health,
    IEnvironmentService environments,
    IPlatformService platforms,
    ITagService tags,
    IFuseStore store,
    McpToolAuthorization authorization)
{
    [McpServerTool(Name = "inventory_list_applications", ReadOnly = true)]
    [Authorize(Policy = ApplicationPermissions.ReadKey)]
    [Description("List safe application and instance summaries in the Fuse inventory. Use inventory_list_applications_page for filtered totals and bounded results.")]
    public async Task<object> ListApplications(
        Guid? applicationId = null, string? query = null, string? name = null,
        Guid? environmentId = null, Guid? platformId = null, Guid? tagId = null,
        bool incompleteOnly = false, CancellationToken cancellationToken = default)
    {
        var matches = await FindApplications(applicationId, query, name, environmentId, platformId, tagId, incompleteOnly, cancellationToken);
        return matches.Select(ApplicationSummary);
    }

    [McpServerTool(Name = "inventory_list_applications_page", ReadOnly = true, UseStructuredContent = true)]
    [Authorize(Policy = ApplicationPermissions.ReadKey)]
    [Description("Page through matching application and instance summaries ordered by application ID. Returns items, total matching applications, and nextOffset (null at the end). Limit is 1–200. Each call reads the current inventory; use the same filters for subsequent pages.")]
    public async Task<ReportPage<object>> ListApplicationsPage(
        Guid? applicationId = null, string? query = null, string? name = null,
        Guid? environmentId = null, Guid? platformId = null, Guid? tagId = null,
        bool incompleteOnly = false, int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
    {
        var matches = await FindApplications(applicationId, query, name, environmentId, platformId, tagId, incompleteOnly, cancellationToken);
        return ReportPage<ApplicationModel>.From(matches.OrderBy(a => a.Id), offset, limit).Select(ApplicationSummary);
    }

    private async Task<IEnumerable<ApplicationModel>> FindApplications(
        Guid? applicationId, string? query, string? name, Guid? environmentId, Guid? platformId, Guid? tagId,
        bool incompleteOnly, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(ApplicationPermissions.ReadKey, cancellationToken);
        var all = await applications.GetApplicationsAsync();

        return all
            .Where(a => applicationId is null || a.Id == applicationId)
            .Where(a => string.IsNullOrWhiteSpace(name)
                || a.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            .Where(a => string.IsNullOrWhiteSpace(query) || new[]
                { a.Name, a.Version, a.Description, a.Owner, a.Notes, a.Framework, a.RepositoryUri?.ToString() }
                .Any(value => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true))
            .Where(a => environmentId is null || a.Instances.Any(i => i.EnvironmentId == environmentId))
            .Where(a => platformId is null || a.Instances.Any(i => i.PlatformId == platformId))
            .Where(a => tagId is null || a.TagIds.Contains(tagId.Value) || a.Instances.Any(i => i.TagIds.Contains(tagId.Value)))
            .Where(a => !incompleteOnly || ApplicationHealth.FromApplication(a).DocumentationGaps.Count > 0);
    }

    [McpServerTool(Name = "inventory_get_application", ReadOnly = true)]
    [Authorize(Policy = ApplicationPermissions.ReadKey)]
    [Description("Get one application and its instances without secret values.")]
    public async Task<object> GetApplication(Guid applicationId, CancellationToken cancellationToken = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.ReadKey, cancellationToken);
        var app = await GetRequiredApplication(applicationId);
        return SafeApplication(app);
    }

    [McpServerTool(Name = "inventory_get_instance_access", ReadOnly = true, UseStructuredContent = true)]
    [Authorize(Policy = ApplicationPermissions.ReadKey)]
    [Description("Read the expected SQL account and Azure Service Bus identity access for an application instance, its last recorded observations, status and check times. Only dependencies visible to the caller are returned.")]
    public async Task<InstanceAccessResponse> GetInstanceAccess(Guid applicationId, Guid instanceId, CancellationToken ct = default)
    {
        var snapshot = await store.GetAsync(ct);
        var hasPermission = authorization.RequireOnSnapshot(ApplicationPermissions.ReadKey, snapshot);
        var instance = snapshot.Applications.FirstOrDefault(a => a.Id == applicationId)?.Instances.FirstOrDefault(i => i.Id == instanceId)
            ?? throw new McpException($"Instance '{instanceId}' was not found in application '{applicationId}'.");
        return InstanceAccess.Describe(snapshot, instance, hasPermission);
    }

    [McpServerTool(Name = "inventory_review_completeness", ReadOnly = true)]
    [Authorize(Policy = ApplicationPermissions.ReadKey)]
    [Description("Review missing application and instance documentation fields.")]
    public async Task<object> ReviewCompleteness(Guid? applicationId = null, CancellationToken cancellationToken = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.ReadKey, cancellationToken);
        var entries = applicationId is null
            ? await health.GetAllApplicationHealths()
            : [await health.GetApplicationHealth(applicationId.Value)];
        return entries.Select(ToCompletenessReview);
    }

    [McpServerTool(Name = "inventory_list_reference_data", ReadOnly = true)]
    [Authorize(Policy = ApplicationPermissions.ReadKey)]
    [Authorize(Policy = EnvironmentPermissions.ReadKey)]
    [Authorize(Policy = PlatformPermissions.ReadKey)]
    [Authorize(Policy = TagPermissions.ReadKey)]
    [Description("List environments, platforms, and tags that may be referenced by inventory updates.")]
    public async Task<object> ListReferenceData(CancellationToken cancellationToken = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.ReadKey, cancellationToken);
        await authorization.RequireAsync(EnvironmentPermissions.ReadKey, cancellationToken);
        await authorization.RequireAsync(PlatformPermissions.ReadKey, cancellationToken);
        await authorization.RequireAsync(TagPermissions.ReadKey, cancellationToken);
        return new
        {
            Environments = await environments.GetEnvironments(),
            Platforms = (await platforms.GetPlatformsAsync()).Select(p => new { p.Id, p.DisplayName, p.DnsName, p.Kind, p.TagIds }),
            Tags = await tags.GetTagsAsync()
        };
    }

    [McpServerTool(Name = "inventory_patch_application", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.UpdateKey)]
    [Description("Patch documented application fields. The expected timestamp prevents overwriting concurrent changes.")]
    public async Task<object> UpdateApplicationDocumentation(
        Guid applicationId, DateTime expectedUpdatedAt,
        string? name = null, string? version = null, string? description = null, string? owner = null,
        string? notes = null, string? framework = null, string? repositoryUri = null, string? icon = null,
        IReadOnlyList<Guid>? tagIds = null, IReadOnlyList<string>? clearFields = null,
        CancellationToken cancellationToken = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.UpdateKey, cancellationToken);
        var app = await GetRequiredApplication(applicationId);
        EnsureCurrent(app.UpdatedAt, expectedUpdatedAt);
        ValidateClearFields(clearFields, new HashSet<string>(["version", "description", "owner", "notes", "framework", "repositoryUri", "icon", "tagIds"], StringComparer.OrdinalIgnoreCase));

        var command = new UpdateApplication(
            app.Id, name ?? app.Name,
            PatchValue(version, app.Version, Clears(clearFields, "version"), "version"),
            PatchValue(description, app.Description, Clears(clearFields, "description"), "description"),
            PatchValue(owner, app.Owner, Clears(clearFields, "owner"), "owner"),
            PatchValue(notes, app.Notes, Clears(clearFields, "notes"), "notes"),
            PatchValue(framework, app.Framework, Clears(clearFields, "framework"), "framework"),
            PatchUri(repositoryUri, app.RepositoryUri, Clears(clearFields, "repositoryUri"), "repositoryUri"),
            PatchValue(icon, app.Icon, Clears(clearFields, "icon"), "icon"),
            Clears(clearFields, "tagIds") ? [] : tagIds?.ToHashSet() ?? app.TagIds);
        var result = await applications.UpdateApplicationAsync(command);
        if (!result.IsSuccess)
            throw new McpException(result.Error ?? "The application update failed.");
        return new { Before = SafeApplication(app), After = SafeApplication(result.Value!), Completeness = ToCompletenessReview(await health.GetApplicationHealth(app.Id)) };
    }

    [McpServerTool(Name = "inventory_patch_application_instance", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.UpdateInstanceKey)]
    [Description("Patch documented instance fields. The expected timestamp prevents overwriting concurrent changes.")]
    public async Task<object> UpdateInstanceDocumentation(
        Guid applicationId, Guid instanceId, DateTime expectedUpdatedAt,
        Guid? platformId = null, string? baseUri = null, string? healthUri = null, string? openApiUri = null,
        string? version = null, IReadOnlyList<Guid>? tagIds = null, IReadOnlyList<string>? clearFields = null,
        CancellationToken cancellationToken = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.UpdateInstanceKey, cancellationToken);
        var app = await GetRequiredApplication(applicationId);
        var instance = app.Instances.FirstOrDefault(i => i.Id == instanceId)
            ?? throw new McpException($"Application instance '{instanceId}' was not found.");
        EnsureCurrent(instance.UpdatedAt, expectedUpdatedAt);
        ValidateClearFields(clearFields, new HashSet<string>(["platformId", "baseUri", "healthUri", "openApiUri", "version", "tagIds"], StringComparer.OrdinalIgnoreCase));

        var command = new UpdateApplicationInstance(
            app.Id, instance.Id, instance.EnvironmentId,
            PatchValue(platformId, instance.PlatformId, Clears(clearFields, "platformId"), "platformId"),
            PatchUri(baseUri, instance.BaseUri, Clears(clearFields, "baseUri"), "baseUri"),
            PatchUri(healthUri, instance.HealthUri, Clears(clearFields, "healthUri"), "healthUri"),
            PatchUri(openApiUri, instance.OpenApiUri, Clears(clearFields, "openApiUri"), "openApiUri"),
            PatchValue(version, instance.Version, Clears(clearFields, "version"), "version"),
            Clears(clearFields, "tagIds") ? [] : tagIds?.ToHashSet() ?? instance.TagIds,
            instance.ApiKey, instance.AppConfigurationProviderId, instance.AppConfigurationKeySuffix);
        var result = await applications.UpdateInstanceAsync(command);
        if (!result.IsSuccess)
            throw new McpException(result.Error ?? "The application instance update failed.");
        return new { Before = SafeInstance(instance), After = SafeInstance(result.Value!), Completeness = ToCompletenessReview(await health.GetApplicationHealth(app.Id)) };
    }

    [McpServerTool(Name = "inventory_create_application", Destructive = false)]
    [Authorize(Policy = ApplicationPermissions.CreateKey)]
    [Description("Create the application inventory record. This documents inventory; it does not provision an external resource.")]
    public async Task<object> CreateApplication(string name, string? version = null, string? description = null,
        string? owner = null, string? notes = null, string? framework = null, string? repositoryUri = null,
        string? icon = null, IReadOnlyList<Guid>? tagIds = null, CancellationToken ct = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.CreateKey, ct);
        return McpResult.Value(await applications.CreateApplicationAsync(new(name, version, description, owner, notes, framework,
            ParseUri(repositoryUri, "repositoryUri"), icon, tagIds?.ToHashSet())));
    }

    [McpServerTool(Name = "inventory_replace_application", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.UpdateKey)]
    [Description("Replace an application's complete definition, including its name. Read it first to preserve unchanged fields.")]
    public async Task<object> ReplaceApplication(Guid applicationId, string name, string? version = null,
        string? description = null, string? owner = null, string? notes = null, string? framework = null,
        string? repositoryUri = null, string? icon = null, IReadOnlyList<Guid>? tagIds = null, CancellationToken ct = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.UpdateKey, ct);
        return McpResult.Value(await applications.UpdateApplicationAsync(new(applicationId, name, version, description, owner, notes,
            framework, ParseUri(repositoryUri, "repositoryUri"), icon, tagIds?.ToHashSet())));
    }

    [McpServerTool(Name = "inventory_delete_application", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.DeleteKey)]
    [Description("Delete the application inventory record. This may remove related inventory references.")]
    public async Task<object> DeleteApplication(Guid applicationId, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.DeleteKey, ct); return McpResult.Done(await applications.DeleteApplicationAsync(new(applicationId))); }

    [McpServerTool(Name = "inventory_create_application_instance", Destructive = false)]
    [Authorize(Policy = ApplicationPermissions.CreateInstanceKey)]
    [Description("Create the application instance inventory record. This documents inventory; it does not provision an external resource.")]
    public async Task<object> CreateInstance(Guid applicationId, Guid environmentId, Guid? platformId = null,
        string? baseUri = null, string? healthUri = null, string? openApiUri = null, string? version = null,
        IReadOnlyList<Guid>? tagIds = null, SecretBindingInput? apiKey = null,
        Guid? appConfigurationProviderId = null, string? appConfigurationKeySuffix = null, CancellationToken ct = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.CreateInstanceKey, ct);
        return McpResult.Value(await applications.CreateInstanceAsync(new(applicationId, environmentId, platformId,
            ParseUri(baseUri, "baseUri"), ParseUri(healthUri, "healthUri"), ParseUri(openApiUri, "openApiUri"), version,
            tagIds?.ToHashSet(), apiKey?.ToModel(), appConfigurationProviderId, appConfigurationKeySuffix)));
    }

    [McpServerTool(Name = "inventory_replace_application_instance", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.UpdateInstanceKey)]
    [Description("Replace the application instance definition. Read it first and supply every field that should be preserved.")]
    public async Task<object> ReplaceInstance(Guid applicationId, Guid instanceId, Guid environmentId,
        Guid? platformId = null, string? baseUri = null, string? healthUri = null, string? openApiUri = null,
        string? version = null, IReadOnlyList<Guid>? tagIds = null, SecretBindingInput? apiKey = null,
        Guid? appConfigurationProviderId = null, string? appConfigurationKeySuffix = null, CancellationToken ct = default)
    {
        await authorization.RequireAsync(ApplicationPermissions.UpdateInstanceKey, ct);
        return McpResult.Value(await applications.UpdateInstanceAsync(new(applicationId, instanceId, environmentId, platformId,
            ParseUri(baseUri, "baseUri"), ParseUri(healthUri, "healthUri"), ParseUri(openApiUri, "openApiUri"), version,
            tagIds?.ToHashSet(), apiKey?.ToModel(), appConfigurationProviderId, appConfigurationKeySuffix)));
    }

    [McpServerTool(Name = "inventory_delete_application_instance", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.DeleteInstanceKey)]
    [Description("Delete the application instance inventory record. This may remove related inventory references.")]
    public async Task<object> DeleteInstance(Guid applicationId, Guid instanceId, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.DeleteInstanceKey, ct); return McpResult.Done(await applications.DeleteInstanceAsync(new(applicationId, instanceId))); }

    [McpServerTool(Name = "inventory_create_application_pipeline", Destructive = false)]
    [Authorize(Policy = ApplicationPermissions.CreateInstanceKey)]
    [Description("Create the application pipeline inventory record. This documents inventory; it does not provision an external resource.")]
    public async Task<object> CreatePipeline(Guid applicationId, string name, string? pipelineUri = null, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.CreateInstanceKey, ct); return McpResult.Value(await applications.CreatePipelineAsync(new(applicationId, name, ParseUri(pipelineUri, "pipelineUri")))); }

    [McpServerTool(Name = "inventory_replace_application_pipeline", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.UpdateInstanceKey)]
    [Description("Replace the application pipeline definition. Read it first and supply every field that should be preserved.")]
    public async Task<object> ReplacePipeline(Guid applicationId, Guid pipelineId, string name, string? pipelineUri = null, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.UpdateInstanceKey, ct); return McpResult.Value(await applications.UpdatePipelineAsync(new(applicationId, pipelineId, name, ParseUri(pipelineUri, "pipelineUri")))); }

    [McpServerTool(Name = "inventory_delete_application_pipeline", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.DeleteInstanceKey)]
    [Description("Delete the application pipeline inventory record. This may remove related inventory references.")]
    public async Task<object> DeletePipeline(Guid applicationId, Guid pipelineId, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.DeleteInstanceKey, ct); return McpResult.Done(await applications.DeletePipelineAsync(new(applicationId, pipelineId))); }

    [McpServerTool(Name = "inventory_create_application_dependency", Destructive = false)]
    [Authorize(Policy = ApplicationPermissions.UpdateInstanceKey)]
    [Description("Create the application dependency inventory record. This documents inventory; it does not provision an external resource.")]
    public async Task<object> CreateDependency(Guid applicationId, Guid instanceId, Guid targetId, TargetKind targetKind,
        DependencyAuthKind authKind, int? port = null, Guid? accountId = null, Guid? identityId = null,
        DependencySeverity severity = DependencySeverity.Full,
        DependencyInteraction interaction = DependencyInteraction.DependsOn, Guid? channelId = null,
        string? subscription = null, string? purpose = null, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.UpdateInstanceKey, ct); return McpResult.Value(await applications.CreateDependencyAsync(new(applicationId, instanceId, targetId, targetKind, port, authKind, accountId, identityId, severity, interaction, channelId, subscription, purpose))); }

    [McpServerTool(Name = "inventory_replace_application_dependency", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.UpdateInstanceKey)]
    [Description("Replace the application dependency definition. Read it first and supply every field that should be preserved.")]
    public async Task<object> ReplaceDependency(Guid applicationId, Guid instanceId, Guid dependencyId, Guid targetId,
        TargetKind targetKind, DependencyAuthKind authKind, int? port = null, Guid? accountId = null,
        Guid? identityId = null, DependencySeverity severity = DependencySeverity.Full,
        DependencyInteraction interaction = DependencyInteraction.DependsOn, Guid? channelId = null,
        string? subscription = null, string? purpose = null, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.UpdateInstanceKey, ct); return McpResult.Value(await applications.UpdateDependencyAsync(new(applicationId, instanceId, dependencyId, targetId, targetKind, port, authKind, accountId, identityId, severity, interaction, channelId, subscription, purpose))); }

    [McpServerTool(Name = "inventory_delete_application_dependency", Destructive = true)]
    [Authorize(Policy = ApplicationPermissions.UpdateInstanceKey)]
    [Description("Delete the application dependency inventory record. This may remove related inventory references.")]
    public async Task<object> DeleteDependency(Guid applicationId, Guid instanceId, Guid dependencyId, CancellationToken ct = default)
    { await authorization.RequireAsync(ApplicationPermissions.UpdateInstanceKey, ct); return McpResult.Done(await applications.DeleteDependencyAsync(new(applicationId, instanceId, dependencyId))); }

    private async Task<ApplicationModel> GetRequiredApplication(Guid id) =>
        await applications.GetApplicationByIdAsync(id)
        ?? throw new McpException($"Application '{id}' was not found.");

    private static object ApplicationSummary(ApplicationModel a) => new
    {
        a.Id, a.Name, a.Version, a.Description, a.Owner, a.Framework, a.RepositoryUri,
        a.TagIds, a.UpdatedAt,
        Instances = a.Instances.Select(SafeInstance)
    };

    private static object SafeApplication(ApplicationModel a) => new
    {
        a.Id, a.Name, a.Version, a.Description, a.Owner, a.Notes, a.Framework, a.RepositoryUri,
        a.Icon, a.TagIds, a.Pipelines, a.CreatedAt, a.UpdatedAt,
        Instances = a.Instances.Select(SafeInstance)
    };

    private static object SafeInstance(ApplicationInstance i) => new
    {
        i.Id, i.EnvironmentId, i.PlatformId, i.BaseUri, i.HealthUri, i.OpenApiUri, i.Version,
        i.Dependencies, i.TagIds, i.AppConfigurationProviderId, i.AppConfigurationKeySuffix,
        HasApiKey = i.ApiKey is not null && i.ApiKey.Kind != SecretBindingKind.None,
        i.CreatedAt, i.UpdatedAt
    };

    private static object ToCompletenessReview(ApplicationHealth h)
    {
        var gaps = h.DocumentationGaps;
        return new { h.ApplicationId, IsComplete = gaps.Count == 0, Gaps = gaps };
    }

    private static void EnsureCurrent(DateTime actual, DateTime expected)
    {
        if (actual.ToUniversalTime() != expected.ToUniversalTime())
            throw new McpException($"The record changed after it was read. Read it again and retry with updatedAt '{actual:O}'.");
    }

    private static void ValidateClearFields(IReadOnlyList<string>? fields, IReadOnlySet<string> allowed)
    {
        if (fields is null) return;
        var invalid = fields.FirstOrDefault(field => !allowed.Contains(field));
        if (invalid is not null)
            throw new McpException($"Field '{invalid}' cannot be cleared by this tool.");
    }

    private static bool Clears(IReadOnlyList<string>? fields, string field) => fields?.Contains(field, StringComparer.OrdinalIgnoreCase) == true;

    private static T? PatchValue<T>(T? supplied, T? current, bool clear, string fieldName) where T : struct
    {
        if (clear && supplied is not null)
            throw new McpException($"'{fieldName}' cannot be supplied and cleared in the same update.");
        return clear ? null : supplied ?? current;
    }

    private static string? PatchValue(string? supplied, string? current, bool clear, string fieldName)
    {
        if (clear && supplied is not null)
            throw new McpException($"'{fieldName}' cannot be supplied and cleared in the same update.");
        return clear ? null : supplied ?? current;
    }

    private static Uri? PatchUri(string? supplied, Uri? current, bool clear, string fieldName)
    {
        if (clear && supplied is not null)
            throw new McpException($"'{fieldName}' cannot be supplied and cleared in the same update.");
        if (clear) return null;
        if (supplied is null) return current;
        if (!Uri.TryCreate(supplied, UriKind.Absolute, out var uri))
            throw new McpException($"'{fieldName}' must be an absolute URI.");
        return uri;
    }

    private static Uri? ParseUri(string? value, string fieldName)
    {
        if (value is null) return null;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new McpException($"'{fieldName}' must be an absolute URI.");
    }
}
