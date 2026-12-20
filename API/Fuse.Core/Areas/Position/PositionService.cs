using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.Tag;

namespace Fuse.Core.Areas.Position;

public class PositionService : IPositionService
{
    private readonly IFuseStore _fuseStore;
    private readonly ITagService _tagService;
    private readonly IAuditService _auditService;
    private readonly ICurrentUser _currentUser;

    public PositionService(
        IFuseStore fuseStore,
        ITagService tagService,
        IAuditService auditService,
        ICurrentUser currentUser)
    {
        _fuseStore = fuseStore;
        _tagService = tagService;
        _auditService = auditService;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<Models.Position>> GetPositionsAsync()
        => (await _fuseStore.GetAsync()).Positions;

    public async Task<Models.Position?> GetPositionByIdAsync(Guid id)
        => (await _fuseStore.GetAsync()).Positions.FirstOrDefault(p => p.Id == id);

    public async Task<Result<Models.Position>> CreatePositionAsync(CreatePosition command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<Models.Position>.Failure("Position name cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<Models.Position>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var now = DateTime.UtcNow;
        var position = new Models.Position(
            Id: Guid.NewGuid(),
            Name: command.Name,
            Description: command.Description,
            TagIds: tagIds,
            CreatedAt: now,
            UpdatedAt: now
        );

        var result = await _fuseStore.UpdateInventoryAsync(store =>
        {
            if (store.Positions.Any(p => string.Equals(p.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<Models.Position>.Failure($"Position with name '{command.Name}' already exists.", ErrorType.Conflict);

            return Result<Models.Position>.Success(position);
        }, (s, created) => s with { Positions = s.Positions.Append(created).ToList() });
        if (!result.IsSuccess) return result;

        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.PositionCreated,
            AuditArea.Position,
            _currentUser.UserName,
            _currentUser.UserId,
            position.Id,
            new { position.Id, position.Name, position.Description }
        );
        await _auditService.LogAsync(auditLog);

        return result;
    }

    public async Task<Result<Models.Position>> UpdatePositionAsync(UpdatePosition command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<Models.Position>.Failure("Position name cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<Models.Position>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var result = await _fuseStore.UpdateInventoryAsync(store =>
        {
            var existing = store.Positions.FirstOrDefault(p => p.Id == command.Id);
            if (existing is null)
                return Result<Models.Position>.Failure($"Position with ID '{command.Id}' not found.", ErrorType.NotFound);

            // Check for name conflicts (excluding current position)
            if (store.Positions.Any(p => p.Id != command.Id && string.Equals(p.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<Models.Position>.Failure($"Position with name '{command.Name}' already exists.", ErrorType.Conflict);

            return Result<Models.Position>.Success(existing with
            {
                Name = command.Name,
                Description = command.Description,
                TagIds = tagIds,
                UpdatedAt = DateTime.UtcNow
            });
        }, (s, saved) => s with
        {
            Positions = s.Positions.Select(x => x.Id == saved.Id ? saved : x).ToList()
        });
        if (!result.IsSuccess) return result;
        var updated = result.Value!;

        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.PositionUpdated,
            AuditArea.Position,
            _currentUser.UserName,
            _currentUser.UserId,
            updated.Id,
            new { updated.Id, updated.Name, updated.Description }
        );
        await _auditService.LogAsync(auditLog);

        return result;
    }

    public async Task<Result> DeletePositionAsync(DeletePosition command)
    {
        var store = await _fuseStore.GetAsync();
        var existing = store.Positions.FirstOrDefault(p => p.Id == command.Id);
        if (existing is null)
            return Result.Failure($"Position with ID '{command.Id}' not found.", ErrorType.NotFound);

        // Check if position is referenced by any responsibility assignments
        if (store.ResponsibilityAssignments.Any(ra => ra.PositionId == command.Id))
            return Result.Failure($"Position '{existing.Name}' is referenced by one or more responsibility assignments and cannot be deleted.", ErrorType.Conflict);

        await _fuseStore.UpdateAsync(s => s with { Positions = s.Positions.Where(p => p.Id != command.Id).ToList() });

        // Audit log
        var auditLog = AuditHelper.CreateLog(
            AuditAction.PositionDeleted,
            AuditArea.Position,
            _currentUser.UserName,
            _currentUser.UserId,
            command.Id,
            new { Id = command.Id, existing.Name }
        );
        await _auditService.LogAsync(auditLog);

        return Result.Success();
    }
}
