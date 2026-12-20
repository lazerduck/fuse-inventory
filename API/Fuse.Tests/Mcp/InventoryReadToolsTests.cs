using System.Security.Claims;
using Fuse.Core.Areas.Account;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.Environment;
using Fuse.Core.Areas.ExternalResource;
using Fuse.Core.Areas.Identity;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.Position;
using Fuse.Core.Areas.Responsibility;
using Fuse.Core.Areas.Risk;
using Fuse.Core.Areas.Security;
using Fuse.Core.Areas.Security.Interfaces;
using Fuse.Core.Areas.Tag;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.MCP;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using Moq;
using Xunit;

namespace Fuse.Tests.Mcp;

public class InventoryReadToolsTests
{
    [Fact]
    public async Task ListItems_FiltersTagsByIdQueryAndLimit()
    {
        var matching = new Tag(Guid.NewGuid(), "Production database", "critical", TagColor.Red);
        var queryOnly = new Tag(Guid.NewGuid(), "Production website", null, TagColor.Blue);
        var unrelated = new Tag(Guid.NewGuid(), "Development", null, null);
        var tags = new Mock<ITagService>();
        tags.Setup(x => x.GetTagsAsync()).ReturnsAsync([matching, queryOnly, unrelated]);
        var tools = CreateTools(tags.Object);

        var byId = Assert.IsAssignableFrom<IEnumerable<object>>(await tools.ListItems(
            InventoryEntityType.Tag, query: "production", ids: [matching.Id], limit: 10));
        var limited = Assert.IsAssignableFrom<IEnumerable<object>>(await tools.ListItems(
            InventoryEntityType.Tag, query: "production", limit: 1));

        Assert.Equal([matching], byId.Cast<Tag>());
        Assert.Single(limited);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public async Task ListItems_RejectsUnsafeLimits(int limit)
    {
        var tools = CreateTools(Mock.Of<ITagService>());

        var exception = await Assert.ThrowsAsync<McpException>(() => tools.ListItems(InventoryEntityType.Tag, limit: limit));

        Assert.Contains("between 1 and 200", exception.Message);
    }

    [Fact]
    public async Task ListItemsPage_CanReadAllFilteredItemsBeyondTwoHundredInStableOrder()
    {
        var matching = Enumerable.Range(0, 203)
            .Select(i => new Tag(Guid.NewGuid(), $"Team {i}", null, null)).ToArray();
        Tag[] source = [.. matching, new Tag(Guid.NewGuid(), "Unrelated", null, null)];
        var tags = new Mock<ITagService>();
        tags.Setup(x => x.GetTagsAsync()).ReturnsAsync(() => source);
        var tools = CreateTools(tags.Object);

        var first = await tools.ListItemsPage(InventoryEntityType.Tag, query: "team", limit: 200);
        Assert.Equal(203, first.Total);
        Assert.Equal(0, first.Offset);
        Assert.Equal(200, first.Limit);
        Assert.Equal(200, first.Items.Count);
        var nextOffset = Assert.IsType<int>(first.NextOffset);
        Assert.Equal(200, nextOffset);
        Array.Reverse(source);
        var last = await tools.ListItemsPage(InventoryEntityType.Tag, query: "team", offset: nextOffset, limit: 200);
        Assert.Equal(203, last.Total);
        Assert.Equal(3, last.Items.Count);
        Assert.Null(last.NextOffset);
        Assert.Equal(matching.OrderBy(t => t.Id), first.Items.Concat(last.Items).Cast<Tag>());

        var beyondEnd = await tools.ListItemsPage(InventoryEntityType.Tag, query: "team", offset: int.MaxValue);
        Assert.Equal(203, beyondEnd.Total);
        Assert.Empty(beyondEnd.Items);
        Assert.Null(beyondEnd.NextOffset);
        var noMatches = await tools.ListItemsPage(InventoryEntityType.Tag, query: "missing");
        Assert.Equal(0, noMatches.Total);
        Assert.Null(noMatches.NextOffset);

        var legacy = Assert.IsAssignableFrom<IEnumerable<object>>(await tools.ListItems(InventoryEntityType.Tag));
        Assert.Equal(source.Take(50), legacy.Cast<Tag>());
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 0)]
    [InlineData(0, 201)]
    public async Task ListItemsPage_RejectsInvalidBounds(int offset, int limit)
    {
        var tags = new Mock<ITagService>();
        tags.Setup(x => x.GetTagsAsync()).ReturnsAsync([]);
        var tools = CreateTools(tags.Object);
        await Assert.ThrowsAsync<McpException>(() => tools.ListItemsPage(InventoryEntityType.Tag, offset: offset, limit: limit));
    }

    [Fact]
    public async Task ListApplicationsPage_CountsIncompleteApplicationsFromTheRecordsBeingReturned()
    {
        var complete = new Application(Guid.NewGuid(), "Dispatch", "1", "Queue worker", "Ops", null, ".NET", null,
            null, [], [], [], default, default);
        var missingOwner = complete with { Id = Guid.NewGuid(), Owner = null };
        var instance = new ApplicationInstance(Guid.NewGuid(), Guid.NewGuid(), null, null, null, null, null,
            [], [], default, default);
        var missingInstanceFields = complete with { Id = Guid.NewGuid(), Instances = [instance] };
        var otherName = missingOwner with { Id = Guid.NewGuid(), Name = "Other" };
        var apps = new Mock<IApplicationService>();
        apps.Setup(x => x.GetApplicationsAsync()).ReturnsAsync([complete, missingOwner, missingInstanceFields, otherName]);
        var tools = new ApplicationTools(apps.Object, new Mock<IApplicationHealthService>(MockBehavior.Strict).Object,
            Mock.Of<IEnvironmentService>(), Mock.Of<IPlatformService>(), Mock.Of<ITagService>(), Mock.Of<IFuseStore>(), CreateAuthorization());

        var page = await tools.ListApplicationsPage(name: "dispatch", incompleteOnly: true);
        Assert.Equal(2, page.Total);
        var items = System.Text.Json.JsonSerializer.SerializeToElement(page.Items);
        var ids = items.EnumerateArray().Select(item => item.GetProperty("Id").GetGuid());
        Assert.Equal(new[] { missingOwner.Id, missingInstanceFields.Id }.Order(), ids);
        Assert.Null(page.NextOffset);
    }

    [Fact]
    public async Task GetItem_ReturnsMatchAndReportsMissingItem()
    {
        var tag = new Tag(Guid.NewGuid(), "Tag", null, null);
        var tags = new Mock<ITagService>();
        tags.Setup(x => x.GetTagByIdAsync(tag.Id)).ReturnsAsync(tag);
        var missingId = Guid.NewGuid();
        var tools = CreateTools(tags.Object);

        Assert.Same(tag, await tools.GetItem(InventoryEntityType.Tag, tag.Id));
        var exception = await Assert.ThrowsAsync<McpException>(() => tools.GetItem(InventoryEntityType.Tag, missingId));

        Assert.Contains(missingId.ToString(), exception.Message);
    }

    [Fact]
    public async Task UnsupportedEntityTypeIsRejected()
    {
        var tools = CreateTools(Mock.Of<ITagService>());

        var exception = await Assert.ThrowsAsync<McpException>(() =>
            tools.ListItems((InventoryEntityType)999));

        Assert.Contains("Unsupported inventory entity type", exception.Message);
    }

    private static McpToolAuthorization CreateAuthorization()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(FuseAuthenticationClaims.IsAdmin, bool.TrueString)], "test"));
        return new McpToolAuthorization(
            new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } },
            Mock.Of<IFuseRoleService>(),
            []);
    }

    private static InventoryReadTools CreateTools(ITagService tags)
    {
        return new InventoryReadTools(
            Mock.Of<IAccountService>(),
            Mock.Of<IDataStoreService>(),
            Mock.Of<IEnvironmentService>(),
            Mock.Of<IExternalResourceService>(),
            Mock.Of<IIdentityService>(),
            Mock.Of<IMessageBrokerService>(),
            Mock.Of<IPlatformService>(),
            Mock.Of<IPositionService>(),
            Mock.Of<IResponsibilityTypeService>(),
            Mock.Of<IResponsibilityAssignmentService>(),
            Mock.Of<IRiskService>(),
            tags,
            CreateAuthorization());
    }
}
