using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.Environment;
using Fuse.Core.Areas.ExternalResource;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.Position;
using Fuse.Core.Areas.Responsibility;
using Fuse.Core.Areas.Tag;
using Fuse.Core.Commands;
using Fuse.Core.Configs;
using Fuse.Core.Helpers;
using Fuse.Core.Models;
using Fuse.Data.Stores;
using Fuse.Tests.TestInfrastructure;
using Xunit;

namespace Fuse.Tests.Services;

public sealed class InventoryNameTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("fuse-unique-");
    private readonly JsonFuseStoreOptions _options;
    private readonly JsonFuseStore _store;
    private readonly FakeAuditService _audit = new();
    private readonly TagService _tags;
    private readonly EnvironmentService _environments;
    private readonly ApplicationService _apps;

    public InventoryNameTests()
    {
        _options = new JsonFuseStoreOptions { DataDirectory = _directory.FullName };
        _store = new JsonFuseStore(_options);
        _tags = new TagService(_store);
        _environments = new EnvironmentService(_store, _tags);
        _apps = new ApplicationService(_store, _tags, _audit, _environments, new FakeCurrentUser());
    }

    public void Dispose()
    {
        _store.Dispose();
        _directory.Delete(recursive: true);
    }

    private Task<Result<Application>> AddApp(string name) =>
        _apps.CreateApplicationAsync(new(name, null, null, null, null, null, null));

    private async Task<Guid> AddEnvironment(string name) =>
        (await _environments.CreateEnvironment(new(name, null))).Value!.Id;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Application_OnlyOneWriterCanClaimAName(bool rename)
    {
        await RaceAsync<Application>(rename,
            AddApp,
            (id, name) => _apps.UpdateApplicationAsync(new(id, name, null, null, null, null, null, null)),
            s => s.Applications, x => x.Id, x => x.Name, audited: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pipeline_OnlyOneWriterCanClaimAName(bool rename)
    {
        var parent = (await AddApp("Parent")).Value!.Id;
        await RaceAsync<ApplicationPipeline>(rename,
            name => _apps.CreatePipelineAsync(new(parent, name, null)),
            (id, name) => _apps.UpdatePipelineAsync(new(parent, id, name, null)),
            s => s.Applications.Single(a => a.Id == parent).Pipelines, x => x.Id, x => x.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tag_OnlyOneWriterCanClaimAName(bool rename)
    {
        await RaceAsync<Tag>(rename,
            name => _tags.CreateTagAsync(new(name, null, null)),
            (id, name) => _tags.UpdateTagAsync(new(id, name, null, null)),
            s => s.Tags, x => x.Id, x => x.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Environment_OnlyOneWriterCanClaimAName(bool rename)
    {
        await RaceAsync<EnvironmentInfo>(rename,
            name => _environments.CreateEnvironment(new(name, null)),
            (id, name) => _environments.UpdateEnvironment(new(id, name, null)),
            s => s.Environments, x => x.Id, x => x.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Platform_OnlyOneWriterCanClaimAName(bool rename)
    {
        var service = new PlatformService(_store, _tags);
        await RaceAsync<Platform>(rename,
            name => service.CreatePlatformAsync(new(name)),
            (id, name) => service.UpdatePlatformAsync(new(id, name)),
            s => s.Platforms, x => x.Id, x => x.DisplayName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DataStore_OnlyOneWriterCanClaimAName(bool rename)
    {
        var environment = await AddEnvironment("West");
        var service = new DataStoreService(_store, _tags);
        await RaceAsync<DataStore>(rename,
            name => service.CreateDataStoreAsync(new(name, "SQL", environment, null, null)),
            (id, name) => service.UpdateDataStoreAsync(new(id, name, "SQL", environment, null, null)),
            s => s.DataStores, x => x.Id, x => x.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MessageBroker_OnlyOneWriterCanClaimAName(bool rename)
    {
        var environment = await AddEnvironment("West");
        var service = new MessageBrokerService(_store, _tags);
        await RaceAsync<MessageBroker>(rename,
            name => service.CreateMessageBrokerAsync(new(name, null, "RabbitMQ", environment, null)),
            (id, name) => service.UpdateMessageBrokerAsync(new(id, name, null, "RabbitMQ", environment, null)),
            s => s.MessageBrokers, x => x.Id, x => x.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalResource_OnlyOneWriterCanClaimAName(bool rename)
    {
        var service = new ExternalResourceService(_store, _tags);
        await RaceAsync<ExternalResource>(rename,
            name => service.CreateExternalResourceAsync(new(name, null, null)),
            (id, name) => service.UpdateExternalResourceAsync(new(id, name, null, null)),
            s => s.ExternalResources, x => x.Id, x => x.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Position_OnlyOneWriterCanClaimAName(bool rename)
    {
        var service = new PositionService(_store, _tags, _audit, new FakeCurrentUser());
        await RaceAsync<Position>(rename,
            name => service.CreatePositionAsync(new(name, null, null)),
            (id, name) => service.UpdatePositionAsync(new(id, name, null, null)),
            s => s.Positions, x => x.Id, x => x.Name, audited: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResponsibilityType_OnlyOneWriterCanClaimAName(bool rename)
    {
        var service = new ResponsibilityTypeService(_store, _audit, new FakeCurrentUser());
        await RaceAsync<ResponsibilityType>(rename,
            name => service.CreateResponsibilityTypeAsync(new(name, null)),
            (id, name) => service.UpdateResponsibilityTypeAsync(new(id, name, null)),
            s => s.ResponsibilityTypes, x => x.Id, x => x.Name, audited: true);
    }

    [Fact]
    public async Task IdenticalNamesAreAllowedInSeparatePipelineAndDataStoreScopes()
    {
        var a = (await AddApp("Parent A")).Value!.Id;
        var b = (await AddApp("Parent B")).Value!.Id;
        Assert.True((await _apps.CreatePipelineAsync(new(a, "Build", null))).IsSuccess);
        Assert.True((await _apps.CreatePipelineAsync(new(b, "BUILD", null))).IsSuccess);
        var service = new DataStoreService(_store, _tags);
        var west = await AddEnvironment("West");
        var east = await AddEnvironment("East");
        Assert.True((await service.CreateDataStoreAsync(new("Data", "SQL", west, null, null))).IsSuccess);
        var other = (await service.CreateDataStoreAsync(new("DATA", "SQL", east, null, null))).Value!;
        var move = await service.UpdateDataStoreAsync(new(other.Id, other.Name, other.Kind, west, null, null));
        Assert.Equal(ErrorType.Conflict, move.ErrorType);
        Assert.Equal(east, (await service.GetDataStoreByIdAsync(other.Id))!.EnvironmentId);
    }

    private async Task RaceAsync<T>(
        bool rename,
        Func<string, Task<Result<T>>> create,
        Func<Guid, string, Task<Result<T>>> update,
        Func<Snapshot, IReadOnlyList<T>> read,
        Func<T, Guid> id,
        Func<T, string> name,
        bool audited = false)
    {
        var original = new Dictionary<Guid, string>();
        if (rename)
        {
            foreach (var source in new[] { "Left", "Right" })
                original.Add(id((await create(source)).Value!), source);
        }
        await _store.GetAsync();
        _audit.Logs.Clear();
        var changes = 0;
        _store.Changed += _ => Interlocked.Increment(ref changes);

        // Hold the writer while both requests read the same cached snapshot.
        // Both must be waiting at the commit boundary before either can save.
        var acquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var holding = Task.Run(() => _store.UpdateAsync(s =>
        {
            acquired.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return s;
        }));
        await acquired.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Task<Result<T>> left, right;
        try
        {
            left = rename ? update(original.Keys.First(), "Orders") : create("Orders");
            right = rename ? update(original.Keys.Last(), "ORDERS") : create("ORDERS");
        }
        finally { release.Set(); }
        await holding;
        var results = await Task.WhenAll(left, right).WaitAsync(TimeSpan.FromSeconds(10));
        var saved = Assert.Single(results, r => r.IsSuccess).Value!;
        Assert.Equal(ErrorType.Conflict, Assert.Single(results, r => !r.IsSuccess).ErrorType);
        Assert.Equal(1, changes);
        if (audited)
            Assert.Equal(id(saved), Assert.Single(_audit.Logs).EntityId);

        using var reopened = new JsonFuseStore(_options);
        var rows = read(await reopened.GetAsync());
        var winner = Assert.Single(rows, x => string.Equals(name(x), "orders", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(id(saved), id(winner));
        Assert.Equal(name(saved), name(winner));
        foreach (var (key, value) in original.Where(x => x.Key != id(saved)))
            Assert.Equal(value, name(Assert.Single(rows, x => id(x) == key)));
    }
}
