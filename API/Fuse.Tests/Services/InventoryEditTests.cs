using Fuse.Core.Areas.Inventory;
using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Tests.TestInfrastructure;
using Moq;
using Xunit;
using static Fuse.Core.Commands.InventoryEditStatus;

namespace Fuse.Tests.Services;

public class InventoryEditTests
{
    private readonly InMemoryFuseStore store = new();
    private readonly FakeAuditService audit = new();
    private readonly InventoryEditService service;
    private readonly Tag tag = new(Guid.NewGuid(), "Shared", null, TagColor.Blue);
    private readonly Guid original = Guid.NewGuid();
    private readonly DateTime time = DateTime.UtcNow.AddDays(-1);
    private readonly Application app;
    private readonly BulkInventoryEdit edit;

    public InventoryEditTests()
    {
        service = new(store, audit, Mock.Of<ICurrentUser>());
        app = new(Guid.NewGuid(), "Orders", "1", null, null, "notes", null, null, null,
            [original], [], [], time, time, Guid.NewGuid());
        edit = new(InventoryEditTarget.Application, InventoryEditAction.AddTag,
            [new(app.Id, time, app.Revision)], TagId: tag.Id, TagName: tag.Name);
    }

    private static bool Allow(Snapshot _, string key) => true;

    [Fact]
    public async Task PreviewDoesNotWriteAndConfirmationRechecksOnlySelectedVersions()
    {
        var other = app with { Id = Guid.NewGuid(), Name = "Other" };
        var tagged = app with { Id = Guid.NewGuid(), Name = "Tagged", TagIds = [tag.Id] };
        await store.UpdateAsync(s => s with { Applications = [app, other, tagged], Tags = [tag] });
        var request = edit with { Rows = [.. edit.Rows, new(other.Id, time, other.Revision), new(tagged.Id, time, tagged.Revision), new(Guid.NewGuid(), time)] };
        var before = store.Current;
        var preview = await service.EditAsync(request, Allow);
        Assert.Equal([Ready, Ready, Unchanged, Missing], preview.Value!.Results.Select(r => r.Status));
        Assert.Same(before, store.Current);
        Assert.Empty(audit.Logs);

        var concurrent = other with { Owner = "Another team", Revision = Guid.NewGuid() };
        await store.UpdateAsync(s => s with { Applications = [app, concurrent, tagged] });
        var save = await service.EditAsync(request with { Preview = false }, Allow);
        Assert.Equal([Updated, Stale, Unchanged, Missing], save.Value!.Results.Select(r => r.Status));
        var saved = store.Current!.Applications[0];
        Assert.True(saved.TagIds.SetEquals([original, tag.Id]));
        Assert.Equal("notes", saved.Notes);
        Assert.NotEqual(app.Revision, saved.Revision);
        Assert.Same(concurrent, store.Current.Applications[1]);
        Assert.Same(tagged, store.Current.Applications[2]);
        Assert.DoesNotContain(tag.Id, app.TagIds);
        Assert.Equal(app.Id, Assert.Single(audit.Logs).EntityId);
        await service.EditAsync(request with { Preview = false }, Allow);
        Assert.Single(audit.Logs);
    }

    [Fact]
    public async Task FillingOnlyMissingOwnersPreservesExistingOwnership()
    {
        var owned = app with { Id = Guid.NewGuid(), Owner = "Payments" };
        var unassigned = app with { Owner = "    " };
        Assert.False(ApplicationHealth.FromApplication(unassigned).OwnerSet);
        await store.UpdateAsync(s => s with { Applications = [unassigned, owned] });
        var request = new BulkInventoryEdit(InventoryEditTarget.Application, InventoryEditAction.FillOwner,
            [.. edit.Rows, new(owned.Id, time, owned.Revision)], false, Owner: " Operations ");
        var result = await service.EditAsync(request, (_, key) => key != TagPermissions.ReadKey);
        Assert.Equal([Updated, Unchanged], result.Value!.Results.Select(r => r.Status));
        Assert.Equal("Operations", store.Current!.Applications[0].Owner);
        Assert.True(ApplicationHealth.FromApplication(store.Current.Applications[0]).OwnerSet);
        Assert.Same(owned, store.Current.Applications[1]);
        Assert.Single(audit.Logs);
    }

    [Fact]
    public async Task EachRequiredPermissionIsCheckedAgainAtConfirmation()
    {
        await store.UpdateAsync(s => s with { Applications = [app], Tags = [tag] });
        Assert.Equal(Ready, (await service.EditAsync(edit, Allow)).Value!.Results.Single().Status);
        foreach (var denied in new[] { "application:update", "application:read", "tags:read" })
        {
            var result = await service.EditAsync(edit with { Preview = false }, (_, key) => key != denied);
            Assert.Equal(ErrorType.Unauthorized, result.ErrorType);
        }
        Assert.Same(app, store.Current!.Applications.Single());
        Assert.Empty(audit.Logs);
    }

    [Fact]
    public async Task InvalidSelectionRenamedTagsAndUnknownActionsCannotWrite()
    {
        await store.UpdateAsync(s => s with { Applications = [app], Tags = [tag] });
        foreach (var change in new[] {
            edit with { Rows = [] }, edit with { Rows = [.. edit.Rows, .. edit.Rows] },
            edit with { Rows = Enumerable.Range(0, 1001).Select(_ => new InventoryEditRow(Guid.NewGuid(), time)).ToList() },
            edit with { TagName = "Old" }, edit with { TagId = null }, edit with { Target = (InventoryEditTarget)99 },
            edit with { Action = (InventoryEditAction)99 }, edit with { Action = InventoryEditAction.FillOwner },
            edit with { Target = InventoryEditTarget.Platform, Action = InventoryEditAction.FillOwner, TagId = null, Owner = "X" }
        })
            Assert.False((await service.EditAsync(change with { Preview = false }, Allow)).IsSuccess);
        Assert.Same(app, store.Current!.Applications.Single());
        Assert.Empty(audit.Logs);
    }

    [Fact]
    public async Task RemoveTagPreservesOtherTagsAndSkipsConcurrentPlatformChanges()
    {
        var dataStore = new DataStore(Guid.NewGuid(), "Orders", null, "SQL", Guid.NewGuid(), null, null, [original, tag.Id], time, time);
        var platform = new Platform(Guid.NewGuid(), "Server", null, null, PlatformKind.Server, [], null, [tag.Id], time, time);
        await store.UpdateAsync(s => s with { DataStores = [dataStore], Platforms = [platform], Tags = [tag] });
        var remove = edit with { Preview = false, Action = InventoryEditAction.RemoveTag, Target = InventoryEditTarget.DataStore, Rows = [new(dataStore.Id, time)] };
        Assert.Equal(Updated, (await service.EditAsync(remove, Allow)).Value!.Results.Single().Status);
        Assert.Equal(original, Assert.Single(store.Current!.DataStores.Single().TagIds));
        var stale = remove with { Target = InventoryEditTarget.Platform, Rows = [new(platform.Id, time.AddSeconds(-1))] };
        Assert.Equal(Stale, (await service.EditAsync(stale, Allow)).Value!.Results.Single().Status);
        Assert.Same(platform, store.Current.Platforms.Single());
        Assert.Equal(Updated, (await service.EditAsync(stale with { Rows = [new(platform.Id, time)] }, Allow)).Value!.Results.Single().Status);
        Assert.Empty(store.Current.Platforms.Single().TagIds);
        Assert.Equal(2, audit.Logs.Count);
    }
}
