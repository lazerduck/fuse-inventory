using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Areas.Tag;

namespace Fuse.Core.Areas.ExternalResource;

public class ExternalResourceService : IExternalResourceService
{
    private readonly IFuseStore _fuseStore;
    private readonly ITagService _tagService;

    public ExternalResourceService(IFuseStore fuseStore, ITagService tagService)
    {
        _fuseStore = fuseStore;
        _tagService = tagService;
    }

    public async Task<IReadOnlyList<Models.ExternalResource>> GetExternalResourcesAsync()
        => (await _fuseStore.GetAsync()).ExternalResources;

    public async Task<Models.ExternalResource?> GetExternalResourceByIdAsync(Guid id)
        => (await _fuseStore.GetAsync()).ExternalResources.FirstOrDefault(r => r.Id == id);

    public async Task<Result<Models.ExternalResource>> CreateExternalResourceAsync(CreateExternalResource command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<Models.ExternalResource>.Failure("Resource name cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<Models.ExternalResource>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var now = DateTime.UtcNow;
        var res = new Models.ExternalResource(
            Id: Guid.NewGuid(),
            Name: command.Name,
            Description: command.Description,
            ResourceUri: command.ResourceUri,
            TagIds: tagIds,
            CreatedAt: now,
            UpdatedAt: now
        );

        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            if (store.ExternalResources.Any(r => string.Equals(r.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<Models.ExternalResource>.Failure($"External resource with name '{command.Name}' already exists.", ErrorType.Conflict);

            return Result<Models.ExternalResource>.Success(res);
        }, (s, created) => s with { ExternalResources = s.ExternalResources.Append(created).ToList() });
    }

    public async Task<Result<Models.ExternalResource>> UpdateExternalResourceAsync(UpdateExternalResource command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<Models.ExternalResource>.Failure("Resource name cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<Models.ExternalResource>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            var existing = store.ExternalResources.FirstOrDefault(r => r.Id == command.Id);
            if (existing is null)
                return Result<Models.ExternalResource>.Failure($"External resource with ID '{command.Id}' not found.", ErrorType.NotFound);

            if (store.ExternalResources.Any(r => r.Id != command.Id && string.Equals(r.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<Models.ExternalResource>.Failure($"External resource with name '{command.Name}' already exists.", ErrorType.Conflict);

            return Result<Models.ExternalResource>.Success(existing with
            {
                Name = command.Name,
                Description = command.Description,
                ResourceUri = command.ResourceUri,
                TagIds = tagIds,
                UpdatedAt = DateTime.UtcNow
            });
        }, (s, saved) => s with
        {
            ExternalResources = s.ExternalResources.Select(x => x.Id == saved.Id ? saved : x).ToList()
        });
    }

    public async Task<Result> DeleteExternalResourceAsync(DeleteExternalResource command)
    {
        var store = await _fuseStore.GetAsync();
        if (!store.ExternalResources.Any(r => r.Id == command.Id))
            return Result.Failure($"External resource with ID '{command.Id}' not found.", ErrorType.NotFound);

        await _fuseStore.UpdateAsync(s => s with { ExternalResources = s.ExternalResources.Where(x => x.Id != command.Id).ToList() });
        return Result.Success();
    }
}
