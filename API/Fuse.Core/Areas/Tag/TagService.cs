using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.Tag;

public class TagService : ITagService
{
    private readonly IFuseStore _fuseStore;

    public TagService(IFuseStore fuseStore)
    {
        _fuseStore = fuseStore;
    }

    public async Task<Result<Models.Tag>> CreateTagAsync(CreateTag command)
    {
        if (command.Name == string.Empty)
        {
            return Result<Models.Tag>.Failure("Tag name cannot be empty.", ErrorType.Validation);
        }

        var newTag = new Models.Tag(
            Guid.NewGuid(),
            command.Name,
            command.Description,
            command.Color
        );

        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            if (store.Tags.Any(t => string.Equals(t.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return Result<Models.Tag>.Failure($"Tag with name '{command.Name}' already exists.", ErrorType.Conflict);
            }

            return Result<Models.Tag>.Success(newTag);
        }, (s, created) => s with { Tags = s.Tags.Append(created).ToList() });
    }

    public async Task<Result> DeleteTagAsync(DeleteTag command)
    {
        if (await GetTagByIdAsync(command.Id) is null)
        {
            return Result.Failure($"Tag with ID '{command.Id}' not found.", ErrorType.NotFound);
        }

        await _fuseStore.UpdateAsync(store =>
        {
            var updatedTags = store.Tags
                .Where(t => t.Id != command.Id)
                .ToList();
            return store with { Tags = updatedTags };
        });

        // ToDo: Remove tag references from other entities
        
        return Result.Success();
    }

    public async Task<Models.Tag?> GetTagByIdAsync(Guid id)
    {
        return (await _fuseStore.GetAsync()).Tags
            .FirstOrDefault(t => t.Id == id);
    }

    public async Task<IReadOnlyList<Models.Tag>> GetTagsAsync()
    {
        return (await _fuseStore.GetAsync()).Tags;
    }

    public async Task<Result<Models.Tag>> UpdateTagAsync(UpdateTag command)
    {
        if (command.Name == string.Empty)
        {
            return Result<Models.Tag>.Failure("Tag name cannot be empty.", ErrorType.Validation);
        }

        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            var existingTag = store.Tags.FirstOrDefault(t => t.Id == command.Id);
            if (existingTag is null)
            {
                return Result<Models.Tag>.Failure($"Tag with ID '{command.Id}' not found.", ErrorType.NotFound);
            }

            if (store.Tags.Any(t => t.Id != command.Id && string.Equals(t.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return Result<Models.Tag>.Failure($"Tag with name '{command.Name}' already exists.", ErrorType.Conflict);
            }

            return Result<Models.Tag>.Success(existingTag with
            {
                Name = command.Name,
                Description = command.Description,
                Color = command.Color
            });
        }, (s, saved) => s with
        {
            Tags = s.Tags.Select(x => x.Id == saved.Id ? saved : x).ToList()
        });
    }
}
