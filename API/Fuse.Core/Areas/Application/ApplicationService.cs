using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.Environment;
using Fuse.Core.Areas.Tag;
using ApplicationModel = Fuse.Core.Models.Application;

namespace Fuse.Core.Areas.Application;

public class ApplicationService : IApplicationService
{
    private readonly IFuseStore _fuseStore;
    private readonly ITagService _tagService;
    private readonly IAuditService _auditService;
    private readonly IEnvironmentService _environmentService;
    private readonly ICurrentUser _currentUser;

    public ApplicationService(
        IFuseStore fuseStore,
        ITagService tagService,
        IAuditService auditService,
        IEnvironmentService environmentService,
        ICurrentUser currentUser)
    {
        _fuseStore = fuseStore;
        _tagService = tagService;
        _auditService = auditService;
        _environmentService = environmentService;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<ApplicationModel>> GetApplicationsAsync() => (await _fuseStore.GetAsync()).Applications;

    public async Task<ApplicationModel?> GetApplicationByIdAsync(Guid id) => (await _fuseStore.GetAsync()).Applications.FirstOrDefault(a => a.Id == id);

    public async Task<Result<ApplicationModel>> CreateApplicationAsync(CreateApplication command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<ApplicationModel>.Failure("Application name cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<ApplicationModel>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var now = DateTime.UtcNow;
        var app = new ApplicationModel(
            Id: Guid.NewGuid(),
            Name: command.Name,
            Version: command.Version,
            Description: command.Description,
            Owner: command.Owner,
            Notes: command.Notes,
            Framework: command.Framework,
            RepositoryUri: command.RepositoryUri,
            Icon: command.Icon,
            TagIds: tagIds,
            Instances: Array.Empty<ApplicationInstance>(),
            Pipelines: Array.Empty<ApplicationPipeline>(),
            CreatedAt: now,
            UpdatedAt: now,
            Revision: Guid.NewGuid()
        );

        var result = await _fuseStore.UpdateInventoryAsync(store =>
        {
            if (store.Applications.Any(a => string.Equals(a.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<ApplicationModel>.Failure($"Application with name '{command.Name}' already exists.", ErrorType.Conflict);

            return Result<ApplicationModel>.Success(app);
        }, (s, created) => s with { Applications = s.Applications.Append(created).ToList() });
        if (!result.IsSuccess) return result;

        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.ApplicationCreated,
            AuditArea.Application,
            _currentUser.UserName,
            _currentUser.UserId,
            app.Id,
            new { app.Id, app.Name, app.Version, app.Owner }
        );
        await _auditService.LogAsync(auditLog);

        // Apply environment automation to create instances for environments with AutoCreateInstances enabled
        await _environmentService.ApplyEnvironmentAutomationAsync(new ApplyEnvironmentAutomation(ApplicationId: app.Id));

        // Return the updated application with any auto-created instances
        // This should always succeed since we just created the app, but we fetch it to get the latest state
        var updatedApp = await GetApplicationByIdAsync(app.Id);
        return Result<ApplicationModel>.Success(updatedApp!);
    }

    public async Task<Result<ApplicationModel>> UpdateApplicationAsync(UpdateApplication command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<ApplicationModel>.Failure("Application name cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<ApplicationModel>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var result = Result<ApplicationModel>.Failure($"Application with ID '{command.Id}' not found.", ErrorType.NotFound);
        await _fuseStore.UpdateAsync(s =>
        {
            // Check the draft against the same locked snapshot we will replace.
            // Older clients can omit ExpectedRevision, but their saves still advance it.
            var current = s.Applications.FirstOrDefault(a => a.Id == command.Id);
            if (current is null)
                return s;

            if (command.ExpectedRevision is Guid expected && expected != current.Revision)
            {
                result = Result<ApplicationModel>.Failure(
                    "This application has changed since you opened it. Review the latest version before saving.",
                    ErrorType.Conflict);
                return s;
            }

            if (s.Applications.Any(a => a.Id != command.Id && string.Equals(a.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
            {
                result = Result<ApplicationModel>.Failure($"Application with name '{command.Name}' already exists.", ErrorType.Conflict);
                return s;
            }

            var next = current with
            {
                Name = command.Name,
                Version = command.Version,
                Description = command.Description,
                Owner = command.Owner,
                Notes = command.Notes,
                Framework = command.Framework,
                RepositoryUri = command.RepositoryUri,
                Icon = command.Icon,
                TagIds = tagIds,
                UpdatedAt = DateTime.UtcNow,
                Revision = Guid.NewGuid()
            };
            result = Result<ApplicationModel>.Success(next);
            return s with { Applications = s.Applications.Select(a => a.Id == command.Id ? next : a).ToList() };
        });

        if (!result.IsSuccess)
            return result;

        var updated = result.Value!;
        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.ApplicationUpdated,
            AuditArea.Application,
            _currentUser.UserName,
            _currentUser.UserId,
            updated.Id,
            new { updated.Id, updated.Name, updated.Version, updated.Owner }
        );
        await _auditService.LogAsync(auditLog);
        
        return result;
    }

    public async Task<Result> DeleteApplicationAsync(DeleteApplication command)
    {
        var store = await _fuseStore.GetAsync();
        var appToDelete = store.Applications.FirstOrDefault(a => a.Id == command.Id);
        if (appToDelete is null)
            return Result.Failure($"Application with ID '{command.Id}' not found.", ErrorType.NotFound);

        await _fuseStore.UpdateAsync(s =>
        {
            // Include instances added since the initial lookup when scrubbing dependencies.
            var deletedInstanceIds = s.Applications.Where(a => a.Id == command.Id)
                .SelectMany(a => a.Instances).Select(i => i.Id).ToHashSet();
            var apps = new List<ApplicationModel>();
            foreach (var a in s.Applications)
            {
                if (a.Id == command.Id) continue; // remove the application entirely

                var instances = new List<ApplicationInstance>();
                var anyInstanceChanged = false;
                foreach (var inst in a.Instances)
                {
                    var filteredDeps = inst.Dependencies
                        .Where(d => !(d.TargetKind == TargetKind.Application && d.TargetId != Guid.Empty && deletedInstanceIds.Contains(d.TargetId)))
                        .ToList();
                    if (filteredDeps.Count != inst.Dependencies.Count)
                    {
                        anyInstanceChanged = true;
                        instances.Add(inst with { Dependencies = filteredDeps, UpdatedAt = DateTime.UtcNow });
                    }
                    else
                    {
                        instances.Add(inst);
                    }
                }
                var updatedA = a with { Instances = instances, UpdatedAt = anyInstanceChanged ? DateTime.UtcNow : a.UpdatedAt };
                apps.Add(updatedA);
            }
            return s with { Applications = apps };
        });
        
        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.ApplicationDeleted,
            AuditArea.Application,
            _currentUser.UserName,
            _currentUser.UserId,
            appToDelete.Id,
            new { appToDelete.Id, appToDelete.Name }
        );
        await _auditService.LogAsync(auditLog);
        
        return Result.Success();
    }

    public async Task<Result<ApplicationInstance>> CreateInstanceAsync(CreateApplicationInstance command)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
        if (app is null)
            return Result<ApplicationInstance>.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);

        if (!store.Environments.Any(e => e.Id == command.EnvironmentId))
            return Result<ApplicationInstance>.Failure($"Environment with ID '{command.EnvironmentId}' not found.", ErrorType.Validation);

        if (command.PlatformId is Guid pid)
        {
            var platform = store.Platforms.FirstOrDefault(s => s.Id == pid);
            if (platform is null)
                return Result<ApplicationInstance>.Failure($"Platform with ID '{pid}' not found.", ErrorType.Validation);
        }

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<ApplicationInstance>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var appConfigurationValidation = ValidateAppConfigurationAssociation(store, command.AppConfigurationProviderId);
        if (!appConfigurationValidation.IsSuccess)
            return Result<ApplicationInstance>.Failure(appConfigurationValidation.Error!, appConfigurationValidation);

        var now = DateTime.UtcNow;
        var inst = new ApplicationInstance(
            Id: Guid.NewGuid(),
            EnvironmentId: command.EnvironmentId,
            PlatformId: command.PlatformId,
            BaseUri: command.BaseUri,
            HealthUri: command.HealthUri,
            OpenApiUri: command.OpenApiUri,
            Version: command.Version,
            Dependencies: Array.Empty<ApplicationInstanceDependency>(),
            TagIds: tagIds,
            CreatedAt: now,
            UpdatedAt: now,
            ApiKey: command.ApiKey,
            AppConfigurationProviderId: command.AppConfigurationProviderId,
            AppConfigurationKeySuffix: command.AppConfigurationKeySuffix
        );

        await _fuseStore.UpdateAsync(s => s with
        {
            Applications = s.Applications.Select(current => current.Id == app.Id
                ? current with { Instances = current.Instances.Append(inst).ToList(), UpdatedAt = now }
                : current).ToList()
        });
        
        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.ApplicationInstanceCreated,
            AuditArea.Application,
            _currentUser.UserName,
            _currentUser.UserId,
            inst.Id,
            new { ApplicationId = app.Id, ApplicationName = app.Name, InstanceId = inst.Id, inst.EnvironmentId }
        );
        await _auditService.LogAsync(auditLog);
        
        return Result<ApplicationInstance>.Success(inst);
    }

    public async Task<Result<ApplicationInstance>> UpdateInstanceAsync(UpdateApplicationInstance command)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
        if (app is null)
            return Result<ApplicationInstance>.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);

        var inst = app.Instances.FirstOrDefault(i => i.Id == command.InstanceId);
        if (inst is null)
            return Result<ApplicationInstance>.Failure($"Instance with ID '{command.InstanceId}' not found.", ErrorType.NotFound);

        if (!store.Environments.Any(e => e.Id == command.EnvironmentId))
            return Result<ApplicationInstance>.Failure($"Environment with ID '{command.EnvironmentId}' not found.", ErrorType.Validation);
        if (command.PlatformId is Guid pid)
        {
            var platform = store.Platforms.FirstOrDefault(s => s.Id == pid);
            if (platform is null)
                return Result<ApplicationInstance>.Failure($"Platform with ID '{pid}' not found.", ErrorType.Validation);
        }

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<ApplicationInstance>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var appConfigurationValidation = ValidateAppConfigurationAssociation(store, command.AppConfigurationProviderId);
        if (!appConfigurationValidation.IsSuccess)
            return Result<ApplicationInstance>.Failure(appConfigurationValidation.Error!, appConfigurationValidation);

        var updatedInst = inst;
        await _fuseStore.UpdateAsync(s => s with
        {
            Applications = s.Applications.Select(current => current.Id == app.Id
                ? current with
                {
                    Instances = current.Instances.Select(currentInstance =>
                    {
                        if (currentInstance.Id != inst.Id) return currentInstance;
                        updatedInst = currentInstance with
                        {
                            EnvironmentId = command.EnvironmentId,
                            PlatformId = command.PlatformId,
                            BaseUri = command.BaseUri,
                            HealthUri = command.HealthUri,
                            OpenApiUri = command.OpenApiUri,
                            Version = command.Version,
                            TagIds = tagIds,
                            ApiKey = command.ApiKey,
                            AppConfigurationProviderId = command.AppConfigurationProviderId,
                            AppConfigurationKeySuffix = command.AppConfigurationKeySuffix,
                            UpdatedAt = DateTime.UtcNow
                        };
                        return updatedInst;
                    }).ToList(),
                    UpdatedAt = DateTime.UtcNow
                }
                : current).ToList()
        });
        
        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.ApplicationInstanceUpdated,
            AuditArea.Application,
            _currentUser.UserName,
            _currentUser.UserId,
            updatedInst.Id,
            new { ApplicationId = app.Id, ApplicationName = app.Name, InstanceId = updatedInst.Id, updatedInst.EnvironmentId }
        );
        await _auditService.LogAsync(auditLog);
        
        return Result<ApplicationInstance>.Success(updatedInst);
    }

    public async Task<Result> DeleteInstanceAsync(DeleteApplicationInstance command)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
        if (app is null)
            return Result.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);
        var instance = app.Instances.FirstOrDefault(i => i.Id == command.InstanceId);
        if (instance is null)
            return Result.Failure($"Instance with ID '{command.InstanceId}' not found.", ErrorType.NotFound);

        await _fuseStore.UpdateAsync(s =>
        {
            var apps = new List<ApplicationModel>();
            foreach (var a in s.Applications)
            {
                var instances = new List<ApplicationInstance>();
                var anyInstanceChanged = false;
                foreach (var inst in a.Instances)
                {
                    if (a.Id == app.Id && inst.Id == command.InstanceId)
                    {
                        // skip (delete) this instance
                        continue;
                    }
                    var filteredDeps = inst.Dependencies
                        .Where(d => !(d.TargetKind == TargetKind.Application && d.TargetId == command.InstanceId))
                        .ToList();
                    if (filteredDeps.Count != inst.Dependencies.Count)
                    {
                        anyInstanceChanged = true;
                        instances.Add(inst with { Dependencies = filteredDeps, UpdatedAt = DateTime.UtcNow });
                    }
                    else
                    {
                        instances.Add(inst);
                    }
                }
                var updatedA = a with { Instances = instances, UpdatedAt = anyInstanceChanged || a.Id == app.Id ? DateTime.UtcNow : a.UpdatedAt };
                apps.Add(updatedA);
            }
            return s with { Applications = apps };
        });
        
        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.ApplicationInstanceDeleted,
            AuditArea.Application,
            _currentUser.UserName,
            _currentUser.UserId,
            instance.Id,
            new { ApplicationId = app.Id, ApplicationName = app.Name, InstanceId = instance.Id, instance.EnvironmentId }
        );
        await _auditService.LogAsync(auditLog);
        
        return Result.Success();
    }

    public async Task<Result<string>> GetInstanceApiKeyAsync(Guid applicationId, Guid instanceId)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == applicationId);
        if (app is null)
            return Result<string>.Failure($"Application with ID '{applicationId}' not found.", ErrorType.NotFound);
        var inst = app.Instances.FirstOrDefault(i => i.Id == instanceId);
        if (inst is null)
            return Result<string>.Failure($"Instance with ID '{instanceId}' not found.", ErrorType.NotFound);
        if (inst.ApiKey is null || inst.ApiKey.Kind == SecretBindingKind.None)
            return Result<string>.Failure("This instance does not have an API key configured.", ErrorType.NotFound);
        if (inst.ApiKey.Kind == SecretBindingKind.PlainReference)
            return Result<string>.Success(inst.ApiKey.PlainReference ?? string.Empty);
        // Azure Key Vault bindings are not resolved here; callers should use the SecretProvider reveal endpoint
        return Result<string>.Failure("Azure Key Vault API keys must be retrieved via the secret provider reveal endpoint.", ErrorType.Validation);
    }

    private static Result ValidateAppConfigurationAssociation(Snapshot store, Guid? providerId)
    {
        if (providerId is null)
            return Result.Success();

        var provider = store.SecretProviders.FirstOrDefault(p => p.Id == providerId.Value);
        if (provider is null)
            return Result.Failure($"Secret provider with ID '{providerId}' not found.", ErrorType.Validation);

        if (!SecretProviderEndpointClassifier.IsAppConfigurationEndpoint(provider.VaultUri))
            return Result.Failure($"Secret provider with ID '{providerId}' is not an Azure App Configuration endpoint.", ErrorType.Validation);

        return Result.Success();
    }

    public async Task<Result<ApplicationPipeline>> CreatePipelineAsync(CreateApplicationPipeline command)
    {
        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
            if (app is null)
                return Result<ApplicationPipeline>.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);

            if (string.IsNullOrWhiteSpace(command.Name))
                return Result<ApplicationPipeline>.Failure("Pipeline name cannot be empty.", ErrorType.Validation);
            if (app.Pipelines.Any(p => string.Equals(p.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<ApplicationPipeline>.Failure($"Pipeline with name '{command.Name}' already exists for the application.", ErrorType.Conflict);

            var pipe = new ApplicationPipeline(Guid.NewGuid(), command.Name, command.PipelineUri);
            return Result<ApplicationPipeline>.Success(pipe);
        }, (s, saved) => s with
        {
            Applications = s.Applications.Select(current => current.Id == command.ApplicationId
                ? current with { Pipelines = current.Pipelines.Append(saved).ToList(), UpdatedAt = DateTime.UtcNow }
                : current).ToList()
        });
    }

    public async Task<Result<ApplicationPipeline>> UpdatePipelineAsync(UpdateApplicationPipeline command)
    {
        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
            if (app is null)
                return Result<ApplicationPipeline>.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);

            var pipe = app.Pipelines.FirstOrDefault(p => p.Id == command.PipelineId);
            if (pipe is null)
                return Result<ApplicationPipeline>.Failure($"Pipeline with ID '{command.PipelineId}' not found.", ErrorType.NotFound);

            if (string.IsNullOrWhiteSpace(command.Name))
                return Result<ApplicationPipeline>.Failure("Pipeline name cannot be empty.", ErrorType.Validation);
            if (app.Pipelines.Any(p => p.Id != command.PipelineId && string.Equals(p.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<ApplicationPipeline>.Failure($"Pipeline with name '{command.Name}' already exists for the application.", ErrorType.Conflict);

            var updatedPipe = new ApplicationPipeline(command.PipelineId, command.Name, command.PipelineUri);
            return Result<ApplicationPipeline>.Success(updatedPipe);
        }, (s, saved) => s with
        {
            Applications = s.Applications.Select(current => current.Id == command.ApplicationId
                ? current with { Pipelines = current.Pipelines.Select(p => p.Id == saved.Id ? saved : p).ToList(), UpdatedAt = DateTime.UtcNow }
                : current).ToList()
        });
    }

    public async Task<Result> DeletePipelineAsync(DeleteApplicationPipeline command)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
        if (app is null)
            return Result.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);
        if (!app.Pipelines.Any(p => p.Id == command.PipelineId))
            return Result.Failure($"Pipeline with ID '{command.PipelineId}' not found.", ErrorType.NotFound);

        await _fuseStore.UpdateAsync(s => s with
        {
            Applications = s.Applications.Select(current => current.Id == app.Id
                ? current with { Pipelines = current.Pipelines.Where(p => p.Id != command.PipelineId).ToList(), UpdatedAt = DateTime.UtcNow }
                : current).ToList()
        });
        return Result.Success();
    }

    public async Task<Result<ApplicationInstanceDependency>> CreateDependencyAsync(CreateApplicationDependency command)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
        if (app is null)
            return Result<ApplicationInstanceDependency>.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);
        var inst = app.Instances.FirstOrDefault(i => i.Id == command.InstanceId);
        if (inst is null)
            return Result<ApplicationInstanceDependency>.Failure($"Instance with ID '{command.InstanceId}' not found.", ErrorType.NotFound);

        if (!TargetExists(store, command.TargetKind, command.TargetId))
            return Result<ApplicationInstanceDependency>.Failure($"Target {command.TargetKind}/{command.TargetId} not found.", ErrorType.Validation);

        // Validate auth references based on authKind
        var authValidation = ValidateDependencyAuth(store, command.AuthKind, command.AccountId, command.IdentityId, inst.Id, command.TargetKind, command.TargetId);
        if (authValidation is not null)
            return authValidation;

        if (command.Port is int p && (p < 1 || p > 65535))
            return Result<ApplicationInstanceDependency>.Failure("Port must be between 1 and 65535.", ErrorType.Validation);

        var dep = new ApplicationInstanceDependency(Guid.NewGuid(), command.TargetId, command.TargetKind, command.Port, command.AuthKind, command.AccountId, command.IdentityId, command.Severity);
        await _fuseStore.UpdateAsync(s => s with
        {
            Applications = s.Applications.Select(current => current.Id == app.Id
                ? current with
                {
                    Instances = current.Instances.Select(currentInstance => currentInstance.Id == inst.Id
                        ? currentInstance with { Dependencies = currentInstance.Dependencies.Append(dep).ToList(), UpdatedAt = DateTime.UtcNow }
                        : currentInstance).ToList(),
                    UpdatedAt = DateTime.UtcNow
                }
                : current).ToList()
        });
        return Result<ApplicationInstanceDependency>.Success(dep);
    }

    public async Task<Result<ApplicationInstanceDependency>> UpdateDependencyAsync(UpdateApplicationDependency command)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
        if (app is null)
            return Result<ApplicationInstanceDependency>.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);
        var inst = app.Instances.FirstOrDefault(i => i.Id == command.InstanceId);
        if (inst is null)
            return Result<ApplicationInstanceDependency>.Failure($"Instance with ID '{command.InstanceId}' not found.", ErrorType.NotFound);
        var dep = inst.Dependencies.FirstOrDefault(d => d.Id == command.DependencyId);
        if (dep is null)
            return Result<ApplicationInstanceDependency>.Failure($"Dependency with ID '{command.DependencyId}' not found.", ErrorType.NotFound);

        if (!TargetExists(store, command.TargetKind, command.TargetId))
            return Result<ApplicationInstanceDependency>.Failure($"Target {command.TargetKind}/{command.TargetId} not found.", ErrorType.Validation);

        // Validate auth references based on authKind
        var authValidation = ValidateDependencyAuth(store, command.AuthKind, command.AccountId, command.IdentityId, inst.Id, command.TargetKind, command.TargetId);
        if (authValidation is not null)
            return authValidation;

        if (command.Port is int p && (p < 1 || p > 65535))
            return Result<ApplicationInstanceDependency>.Failure("Port must be between 1 and 65535.", ErrorType.Validation);

        var updatedDep = new ApplicationInstanceDependency(command.DependencyId, command.TargetId, command.TargetKind, command.Port, command.AuthKind, command.AccountId, command.IdentityId, command.Severity);
        await _fuseStore.UpdateAsync(s => s with
        {
            Applications = s.Applications.Select(current => current.Id == app.Id
                ? current with
                {
                    Instances = current.Instances.Select(currentInstance => currentInstance.Id == inst.Id
                        ? currentInstance with { Dependencies = currentInstance.Dependencies.Select(d => d.Id == dep.Id ? updatedDep : d).ToList(), UpdatedAt = DateTime.UtcNow }
                        : currentInstance).ToList(),
                    UpdatedAt = DateTime.UtcNow
                }
                : current).ToList()
        });
        return Result<ApplicationInstanceDependency>.Success(updatedDep);
    }

    public async Task<Result> DeleteDependencyAsync(DeleteApplicationDependency command)
    {
        var store = await _fuseStore.GetAsync();
        var app = store.Applications.FirstOrDefault(a => a.Id == command.ApplicationId);
        if (app is null)
            return Result.Failure($"Application with ID '{command.ApplicationId}' not found.", ErrorType.NotFound);
        var inst = app.Instances.FirstOrDefault(i => i.Id == command.InstanceId);
        if (inst is null)
            return Result.Failure($"Instance with ID '{command.InstanceId}' not found.", ErrorType.NotFound);
        if (!inst.Dependencies.Any(d => d.Id == command.DependencyId))
            return Result.Failure($"Dependency with ID '{command.DependencyId}' not found.", ErrorType.NotFound);

        await _fuseStore.UpdateAsync(s => s with
        {
            Applications = s.Applications.Select(current => current.Id == app.Id
                ? current with
                {
                    Instances = current.Instances.Select(currentInstance => currentInstance.Id == inst.Id
                        ? currentInstance with { Dependencies = currentInstance.Dependencies.Where(d => d.Id != command.DependencyId).ToList(), UpdatedAt = DateTime.UtcNow }
                        : currentInstance).ToList(),
                    UpdatedAt = DateTime.UtcNow
                }
                : current).ToList()
        });
        return Result.Success();
    }

    private static Result<ApplicationInstanceDependency>? ValidateDependencyAuth(Snapshot store, DependencyAuthKind authKind, Guid? accountId, Guid? identityId, Guid instanceId, TargetKind dependencyTargetKind, Guid dependencyTargetId)
    {
        switch (authKind)
        {
            case DependencyAuthKind.Account:
                if (accountId is null)
                    return Result<ApplicationInstanceDependency>.Failure("AccountId is required when AuthKind is Account.", ErrorType.Validation);
                var account = store.Accounts.FirstOrDefault(a => a.Id == accountId);
                if (account is null)
                    return Result<ApplicationInstanceDependency>.Failure($"Account with ID '{accountId}' not found.", ErrorType.Validation);
                // Validate that the account's target matches the dependency's target
                if (account.TargetKind != dependencyTargetKind || account.TargetId != dependencyTargetId)
                    return Result<ApplicationInstanceDependency>.Failure($"Account must target the same resource as the dependency. Account targets {account.TargetKind}/{account.TargetId}, but dependency targets {dependencyTargetKind}/{dependencyTargetId}.", ErrorType.Validation);
                break;

            case DependencyAuthKind.Identity:
                if (identityId is null)
                    return Result<ApplicationInstanceDependency>.Failure("IdentityId is required when AuthKind is Identity.", ErrorType.Validation);
                var identity = store.Identities.FirstOrDefault(i => i.Id == identityId);
                if (identity is null)
                    return Result<ApplicationInstanceDependency>.Failure($"Identity with ID '{identityId}' not found.", ErrorType.Validation);
                // Identity ownership rule: An identity can be used by a dependency if:
                // 1. The identity has no owner (OwnerInstanceId is null) - making it a shared/global identity usable by any instance
                // 2. The identity is owned by the same instance that's creating the dependency
                if (identity.OwnerInstanceId is not null && identity.OwnerInstanceId != instanceId)
                    return Result<ApplicationInstanceDependency>.Failure($"Identity with ID '{identityId}' is owned by a different instance.", ErrorType.Validation);
                break;

            case DependencyAuthKind.ApiKey:
                // For ApiKey auth kind, the target must be an Application instance with an API key configured
                if (dependencyTargetKind != TargetKind.Application)
                    return Result<ApplicationInstanceDependency>.Failure("ApiKey auth kind can only be used with Application targets.", ErrorType.Validation);
                var targetInstance = store.Applications
                    .SelectMany(a => a.Instances)
                    .FirstOrDefault(i => i.Id == dependencyTargetId);
                if (targetInstance is null)
                    return Result<ApplicationInstanceDependency>.Failure($"Target application instance with ID '{dependencyTargetId}' not found.", ErrorType.Validation);
                if (targetInstance.ApiKey is null || targetInstance.ApiKey.Kind == SecretBindingKind.None)
                    return Result<ApplicationInstanceDependency>.Failure($"Target application instance does not have an API key configured.", ErrorType.Validation);
                break;

            case DependencyAuthKind.None:
            default:
                // No validation needed for None
                break;
        }

        return null;
    }

    private static bool TargetExists(Snapshot s, TargetKind kind, Guid id) => kind switch
    {
        // Treat Application targets as Application Instance IDs; allow fallback to legacy app IDs for backward compatibility
        TargetKind.Application => s.Applications.SelectMany(a => a.Instances).Any(i => i.Id == id)
            || s.Applications.Any(a => a.Id == id),
        TargetKind.DataStore => s.DataStores.Any(d => d.Id == id),
        TargetKind.External => s.ExternalResources.Any(r => r.Id == id),
        TargetKind.MessageBroker => s.MessageBrokers.Any(b => b.Id == id),
        _ => false
    };
}
