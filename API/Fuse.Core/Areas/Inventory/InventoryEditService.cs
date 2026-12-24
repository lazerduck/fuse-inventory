using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.Tag;
using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using static Fuse.Core.Commands.InventoryEditAction;
using static Fuse.Core.Commands.InventoryEditStatus;

namespace Fuse.Core.Areas.Inventory;

public sealed class InventoryEditService(IFuseStore store, IAuditService audit, ICurrentUser user)
{
    public async Task<Result<InventoryEditResponse>> EditAsync(BulkInventoryEdit edit, Func<Snapshot, string, bool> allows)
    {
        if (edit.Rows is not { Count: > 0 and <= 1000 } || edit.Rows.Any(r => r is null || r.Id == Guid.Empty) ||
            edit.Rows.DistinctBy(r => r.Id).Count() != edit.Rows.Count)
            return Result<InventoryEditResponse>.Failure("Select between 1 and 1,000 distinct records.");

        var policy = edit.Target switch
        {
            InventoryEditTarget.Application => (ApplicationPermissions.ReadKey, ApplicationPermissions.UpdateKey, AuditArea.Application, AuditAction.ApplicationUpdated),
            InventoryEditTarget.DataStore => (DataStorePermissions.ReadKey, DataStorePermissions.UpdateKey, AuditArea.DataStore, AuditAction.DataStoreUpdated),
            InventoryEditTarget.Platform => (PlatformPermissions.ReadKey, PlatformPermissions.UpdateKey, AuditArea.Platform, AuditAction.PlatformUpdated),
            _ => default
        };
        var (read, update, area, action) = policy;
        if (read is null || edit.Action is not (AddTag or RemoveTag or FillOwner))
            return Result<InventoryEditResponse>.Failure("Choose an inventory type and an action.");

        if (edit.Action == FillOwner)
        {
            if (edit.Target != InventoryEditTarget.Application || string.IsNullOrWhiteSpace(edit.Owner) || edit.TagId != null)
                return Result<InventoryEditResponse>.Failure("Enter an owner for applications with no owner.");
        }
        else if (edit.TagId is null || edit.Owner != null || string.IsNullOrWhiteSpace(edit.TagName))
            return Result<InventoryEditResponse>.Failure("Select a tag.");

        var requested = edit.Rows.ToDictionary(row => row.Id);
        var statuses = edit.Rows.ToDictionary(row => row.Id, _ => Missing);
        var result = Result<InventoryEditResponse>.Failure("Could not check the selected records.");
        Snapshot Apply(Snapshot snapshot)
        {
            // The endpoint permits several update keys. Check the specific resource and tag access
            // against the same snapshot as the write, including when a role changed after preview.
            if (!allows(snapshot, read) || !allows(snapshot, update) ||
                (edit.Action != FillOwner && !allows(snapshot, TagPermissions.ReadKey)))
            {
                result = Result<InventoryEditResponse>.Failure("You do not have permission for this change.", ErrorType.Unauthorized);
                return snapshot;
            }
            if (edit.Action != FillOwner && !snapshot.Tags.Any(t => t.Id == edit.TagId && t.Name == edit.TagName))
            {
                result = Result<InventoryEditResponse>.Failure("The tag changed or was removed. Choose a tag again.", ErrorType.Conflict);
                return snapshot;
            }

            var now = DateTime.UtcNow;
            var next = edit.Target switch
            {
                InventoryEditTarget.Application => snapshot with
                {
                    Applications = snapshot.Applications.Select(app =>
                        Change(app.Id, app.UpdatedAt, app.TagIds, app.Revision, app.Owner)
                            ? app with { TagIds = Tags(app.TagIds), Owner = edit.Action == FillOwner ? edit.Owner!.Trim() : app.Owner,
                                Revision = Guid.NewGuid(), UpdatedAt = now }
                            : app).ToArray()
                },
                InventoryEditTarget.DataStore => snapshot with
                {
                    DataStores = snapshot.DataStores.Select(d => Change(d.Id, d.UpdatedAt, d.TagIds)
                        ? d with { TagIds = Tags(d.TagIds), UpdatedAt = now } : d).ToArray()
                },
                InventoryEditTarget.Platform => snapshot with
                {
                    Platforms = snapshot.Platforms.Select(p => Change(p.Id, p.UpdatedAt, p.TagIds)
                        ? p with { TagIds = Tags(p.TagIds), UpdatedAt = now } : p).ToArray()
                },
                _ => throw new InvalidOperationException()
            };
            result = Result<InventoryEditResponse>.Success(new(edit.Rows.Select(r => new InventoryEditResult(r.Id, statuses[r.Id])).ToArray()));
            return statuses.ContainsValue(Updated) ? next : snapshot;
        }

        bool Change(Guid id, DateTime updatedAt, HashSet<Guid> tags, Guid? revision = null, string? owner = null)
        {
            if (!requested.TryGetValue(id, out var row)) return false;
            // Browser Date values retain milliseconds. Applications also have a revision token.
            if (updatedAt.Ticks / TimeSpan.TicksPerMillisecond != row.UpdatedAt.Ticks / TimeSpan.TicksPerMillisecond ||
                row.Revision != revision)
                statuses[id] = Stale;
            else if (edit.Action == FillOwner ? !string.IsNullOrWhiteSpace(owner) : tags.Contains(edit.TagId!.Value) == (edit.Action == AddTag))
                statuses[id] = Unchanged;
            else
                statuses[id] = edit.Preview ? Ready : Updated;
            return statuses[id] == Updated;
        }

        HashSet<Guid> Tags(HashSet<Guid> existing)
        {
            if (edit.Action == FillOwner) return existing;
            var tags = new HashSet<Guid>(existing);
            if (edit.Action == AddTag) tags.Add(edit.TagId!.Value);
            else tags.Remove(edit.TagId!.Value);
            return tags;
        }

        if (edit.Preview) Apply(await store.GetAsync());
        else await store.UpdateAsync(Apply);

        foreach (var (id, status) in statuses)
            if (status == Updated)
                await audit.LogAsync(AuditHelper.CreateLog(action, area, user.UserName, user.UserId, id,
                    new { Operation = edit.Action.ToString(), edit.TagId, Owner = edit.Owner?.Trim() }));
        return result;
    }
}
