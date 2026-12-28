using System.Security.Claims;
using System.Text.Json;
using Fuse.AgentProtocol;
using Fuse.API.Controllers;
using Fuse.API.CurrentUser;
using Fuse.API.Middleware;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Environment;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.PlatformAgent;
using Fuse.Core.Areas.Relationships;
using Fuse.Core.Areas.Tag;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Tests.TestInfrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Fuse.Tests.Services;

public sealed class DockerDiscoveryTests
{
    private readonly InMemoryFuseStore store = new();
    private readonly Mock<IAgentReportingStore> agents = new();
    private readonly FakeAuditService audit = new();
    private readonly DockerDiscoveryService service;
    private readonly DateTime now = DateTime.UtcNow;
    private readonly Guid platform = Guid.NewGuid(), other = Guid.NewGuid(), app = Guid.NewGuid(), instance = Guid.NewGuid(),
        env = Guid.NewGuid(), role = Guid.NewGuid(), viewer = Guid.NewGuid();
    private readonly DockerWorkload item = new(new string('a', 64), "shop-worker-1", "internal.example/worker:42", "shop", "worker");
    private DockerObservation host;
    private DockerSelection Selection => new(host.Target, item.ContainerId, instance);
    private Snapshot Current => store.Current!;
    private ApplicationInstance Instance => Current.Applications.Single().Instances.First();
    private DockerCandidate Candidate => service.Discover(Current).Single().Candidates.First();
    private readonly EphemeralDataProtectionProvider protection = new();

    public DockerDiscoveryTests()
    {
        host = new(new(platform, null), Guid.NewGuid(), now, now, now, "complete", [item]);
        agents.Setup(a => a.DockerHosts(It.IsAny<AgentTarget?>())).Returns((AgentTarget? target) =>
            target is null || target == host.Target ? new[] { host } : Array.Empty<DockerObservation>());
        service = new(agents.Object, store, audit, Mock.Of<ICurrentUser>());
    }

    private Task Seed(Guid? existingHost = null) => store.UpdateAsync(s => s with
    {
        Environments = [new(env, "Production", null, [])],
        Platforms = [new(platform, "Host", null, null, PlatformKind.ContainerHost, [], null, [], now, now),
            new(other, "Another host", null, null, PlatformKind.Server, [], null, [], now, now)],
        Applications = [new(app, "Worker", null, null, null, null, null, null, null, [],
            [new(instance, env, existingHost, null, null, null, "2.1", [], [], now, now)], [], now, now)]
    });

    [Fact]
    public async Task ReadOnlyMatchingRequiresUnambiguousCurrentEvidence()
    {
        await Seed();
        var before = Current;
        Assert.Equal(DockerMatch.Suggested, Candidate.Match);
        Assert.Equal(instance, Candidate.InstanceId);
        Assert.Same(before, Current);
        var second = Instance with { Id = Guid.NewGuid(), EnvironmentId = Guid.NewGuid() };
        await store.UpdateAsync(s => s with { Applications = [s.Applications.Single() with { Instances = [Instance, second] }] });
        Assert.Equal(DockerMatch.Ambiguous, Candidate.Match);
        Assert.Equal(2, Candidate.Options!.Length);
        host = host with { Items = [item with { InstanceId = instance }] };
        Assert.Equal(instance, Candidate.InstanceId);
        Assert.Equal(ErrorType.Conflict, service.Preview(Current, Selection with { InstanceId = second.Id }).ErrorType);
        host = host with { Items = [item with { InstanceId = Guid.NewGuid() }] };
        Assert.Equal(DockerMatch.Conflict, Candidate.Match);
        Assert.Null(Candidate.InstanceId);
        host = host with { Items = [item with { InvalidHint = true }] };
        Assert.Equal(DockerMatch.Conflict, Candidate.Match);
        host = host with { Items = [item with { Service = "job" }] };
        Assert.Equal(DockerMatch.Unmatched, Candidate.Match);
        Assert.True(service.Preview(Current, Selection).IsSuccess);
        Assert.Empty(audit.Logs);
    }

    [Fact]
    public async Task LegacyDuplicateInstanceIdsCannotJoinRecordsOrReceiveDiscoveryWrites()
    {
        await Seed();
        var second = Current.Applications.Single() with { Id = Guid.NewGuid(), Name = "Other app" };
        await store.UpdateAsync(s => s with { Applications = [..s.Applications, second] });
        var map = InventoryRelationships.Build(Current, _ => true);
        Assert.DoesNotContain(map.Resources, n => n.Kind == ResourceType.Instance);
        Assert.Contains("duplicate ID", Assert.Single(map.Warnings));
        Assert.Empty(InventoryRelationships.Build(Current, k => k == PlatformPermissions.ReadKey).Warnings);
        host = host with { Items = [item with { InstanceId = instance }] };
        Assert.Equal(DockerMatch.Conflict, Candidate.Match);
        Assert.False(service.Preview(Current, Selection).IsSuccess);
    }

    [Fact]
    public async Task ConflictingReplicasCannotClaimDifferentInstances()
    {
        await Seed();
        host = host with { Items = [item with { InstanceId = instance },
            item with { Name = "shop-worker-2", ContainerId = new string('b', 64), InstanceId = Guid.NewGuid() }] };
        Assert.All(Assert.Single(service.Discover(Current)).Candidates, c => Assert.Equal(DockerMatch.Conflict, c.Match));
        Assert.Equal(ErrorType.Conflict, service.Preview(Current, Selection).ErrorType);
    }

    [Fact]
    public async Task ApprovalIsBoundToTheObservationAndDoesNotReplaceHosting()
    {
        await Seed();
        var approved = service.Preview(Current, Selection).Value!;
        var original = host;
        foreach (var changed in new[]
        {
            original with { Coverage = "stale" }, original with { Coverage = "unavailable" },
            original with { Items = [] }, original with { EnrollmentId = Guid.NewGuid() },
            original with { Items = [item with { Image = "different" }] }
        })
        {
            host = changed;
            Assert.Equal(ErrorType.Conflict, (await service.ApplyAsync(approved, _ => true, default)).ErrorType);
        }
        host = original;
        Assert.Equal(ErrorType.Unauthorized, (await service.ApplyAsync(approved, _ => false, default)).ErrorType);
        await Seed(other);
        Assert.Equal(DockerMatch.Conflict, Candidate.Match);
        Assert.Equal(ErrorType.Conflict, (await service.ApplyAsync(approved, _ => true, default)).ErrorType);
        Assert.Equal(other, Instance.PlatformId);
        Assert.Empty(audit.Logs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedServiceSurvivesRedeployAndManualMoveClearsProvenance(bool alreadyHosted)
    {
        await Seed(alreadyHosted ? platform : null);
        var plan = service.Preview(Current, Selection).Value!;
        Assert.Equal(!alreadyHosted, plan.SetPlatform);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => service.ApplyAsync(plan, _ => true, default))));
        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.Single(results, r => r.Value!.Linked);
        Assert.Equal(platform, Instance.PlatformId);
        Assert.Equal("2.1", Instance.Version);
        Assert.Single(Instance.DockerEvidence!);
        Assert.Single(audit.Logs);
        var map = InventoryRelationships.Build(Current, _ => true);
        Assert.Contains("Docker", Assert.Single(map.Links, l => l.Type == RelationshipType.HostedOn).Detail);
        Assert.DoesNotContain(item.Image, JsonSerializer.Serialize(Current));
        Assert.DoesNotContain(item.ContainerId, JsonSerializer.Serialize(map));
        host = host with { Items = [item with { Name = "shop-worker-3", ContainerId = new string('b', 64) }] };
        Assert.Equal(DockerMatch.Linked, Candidate.Match);
        host = host with { Items = [item with { InstanceId = Guid.NewGuid() }] };
        Assert.Equal(DockerMatch.Conflict, Candidate.Match);
        var operations = new ApplicationService(store, Mock.Of<ITagService>(), audit, Mock.Of<IEnvironmentService>(), Mock.Of<ICurrentUser>());
        Assert.True((await operations.UpdateInstanceAsync(new(app, instance, env, platform, null, null, null, "2.2"))).IsSuccess);
        Assert.NotNull(Instance.DockerEvidence);
        Assert.True((await operations.UpdateInstanceAsync(new(app, instance, env, other, null, null, null, "2.3"))).IsSuccess);
        Assert.Null(Instance.DockerEvidence);
    }

    [Fact]
    public async Task OnlyCompleteReportsFromTheOriginalEnrollmentCanFlagMissingWorkloads()
    {
        await Seed();
        var plan = service.Preview(Current, Selection).Value!;
        Assert.True((await service.ApplyAsync(plan, _ => true, default)).IsSuccess);
        var saved = Current;
        Assert.Empty(SnapshotValidator.Validate(saved));
        var original = host;
        foreach (var changed in new[]
        {
            original with { Items = [], Coverage = "limited" },
            original with { Items = [], Coverage = "unavailable" },
            original with { Items = [], Coverage = "stale" },
            original with { Items = [], Coverage = "disabled" },
            original with { Items = [], EnrollmentId = Guid.NewGuid() },
            original with { Items = [item with { ContainerId = new string('b', 64), Name = "shop-worker-4" }] }
        })
        {
            host = changed;
            Assert.Empty(Assert.Single(service.Discover(Current)).Unobserved);
        }

        host = original with { Items = [] };
        var missing = Assert.Single(Assert.Single(service.Discover(Current)).Unobserved);
        Assert.Equal(instance, missing.InstanceId);
        Assert.Equal(1, missing.Count);
        Assert.Equal(Instance.DockerEvidence!.Single().ConfirmedAt, missing.LastConfirmedAt);
        Assert.Same(saved, Current);
        Assert.Equal(platform, Instance.PlatformId);
        host = original;
        Assert.Empty(Assert.Single(service.Discover(Current)).Unobserved);
        Assert.Equal(DockerMatch.Linked, Candidate.Match);
        Assert.Single(audit.Logs);

        var entry = Instance.DockerEvidence!.Single();
        foreach (var invalid in new DockerHostingEvidence[][] { [entry, entry], [null!], [entry with { WorkloadId = Guid.Empty }] })
        {
            var broken = saved with { Applications = [saved.Applications.Single() with
                { Instances = [Instance with { DockerEvidence = invalid }] }] };
            Assert.Contains(SnapshotValidator.Validate(broken), error => error.Contains("Docker association"));
        }
    }

    private Task Grant(params string[] permissions) => store.UpdateAsync(s => s with
    {
        SecurityContext = s.SecurityContext with { Posture = SecurityPosture.FullyRestricted,
            Roles = [new(role, "tester", "", permissions, now, now)] }
    });

    private DockerDiscoveryController Controller(Guid? user = null)
    {
        var controller = new DockerDiscoveryController(service, store, new RequestPermissions([
            new PlatformPermissions(), new ApplicationPermissions()]), protection);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, (user ?? viewer).ToString()),
                new Claim(AuthenticationMiddleware.RoleIdClaimType, role.ToString())], "session")) } };
        return controller;
    }

    [Fact]
    public async Task RequiresBothReadsAndBindsEachPreviewToItsUserAndCurrentWriteAccess()
    {
        await Seed();
        var controller = Controller();
        string[] reads = [PlatformPermissions.ReadKey, ApplicationPermissions.ReadKey];
        foreach (var permission in reads)
        {
            await Grant(permission);
            Assert.Equal(403, Assert.IsType<StatusCodeResult>((await controller.Get(default)).Result).StatusCode);
        }
        await Grant(reads);
        Assert.IsType<OkObjectResult>((await controller.Get(default)).Result);
        Assert.Equal(403, Assert.IsType<StatusCodeResult>((await controller.Preview(Selection, default)).Result).StatusCode);
        await Grant([.. reads, ApplicationPermissions.UpdateInstanceKey]);
        var preview = Assert.IsType<DockerLinkPreview>(Assert.IsType<OkObjectResult>((await controller.Preview(Selection, default)).Result).Value);
        var request = new ConfirmDockerLink(preview.ConfirmationToken);
        Assert.IsType<ConflictObjectResult>((await Controller(Guid.NewGuid()).Confirm(request, default)).Result);
        Assert.IsType<ConflictObjectResult>((await controller.Confirm(new("tampered"), default)).Result);
        await Grant(reads);
        Assert.Equal(403, Assert.IsType<StatusCodeResult>((await controller.Confirm(request, default)).Result).StatusCode);
        Assert.Null(Instance.PlatformId);
        await Grant([.. reads, ApplicationPermissions.UpdateInstanceKey]);
        Assert.IsType<OkObjectResult>((await controller.Confirm(request, default)).Result);
        Assert.Equal(platform, Instance.PlatformId);
    }
}
