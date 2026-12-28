using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Areas.Security.Interfaces;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Fuse.Tests.Mcp;

public sealed partial class McpEndpointTests
{
    [Fact]
    public async Task RelationshipReportAndRestShareTheSamePermissionFilteredLinks()
    {
        using var admin = await CreateAdminMcpClient();
        var store = fixture.Services.GetRequiredService<IFuseStore>();
        var before = await store.GetAsync();
        var role = (await fixture.Services.GetRequiredService<IFuseRoleService>()
            .CreateRole($"Relationships {Guid.NewGuid():N}", "", [ApplicationPermissions.ReadKey])).Value!;
        var key = (await fixture.Services.GetRequiredService<IFuseAPIKeyService>().GenerateNewAPIKey(
            $"Relationships {Guid.NewGuid():N}", before.SecurityContext.Users.First(u => u.IsAdmin).Id, [role.Id])).Value;
        using var reader = fixture.CreateUnauthenticatedHttpClient();
        reader.DefaultRequestHeaders.Add("x-api-key", key.RawKey);
        reader.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        reader.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        try
        {
            var hostId = Guid.NewGuid();
            var env = new EnvironmentInfo(Guid.NewGuid(), $"Environment {hostId}", null, []);
            var instanceId = Guid.NewGuid();
            var app = new Application(Guid.NewGuid(), $"Relations {Guid.NewGuid():N}", null, null, null, null,
                null, null, null, [], [new(instanceId, env.Id, hostId, null, null, null, null,
                    [], [], default, default)], [], default, default);
            await store.UpdateAsync(s => s with {
                Applications = [..s.Applications, app], Environments = [..s.Environments, env],
                Platforms = [..s.Platforms, new(hostId, "Private platform", null, null, PlatformKind.Server, [], null, [], default, default)],
                SecurityContext = s.SecurityContext with { Posture = SecurityPosture.FullyRestricted },
                AppSettings = s.AppSettings with { McpServerEnabled = true }
            });
            await AssertReadOnlyTools(reader, "inventory_relationships");
            var args = new { kind = "Instance", id = instanceId };
            var full = await ReportPage(admin, "inventory_relationships", args);
            Assert.Equal(2, full.GetProperty("total").GetInt32());
            var partial = await ReportPage(reader, "inventory_relationships", args);
            Assert.Equal(1, partial.GetProperty("total").GetInt32());
            Assert.DoesNotContain(hostId.ToString(), partial.GetRawText());
            var rest = await reader.GetFromJsonAsync<JsonElement>("/api/relationships");
            Assert.DoesNotContain(hostId.ToString(), rest.GetRawText());
            Assert.Single(rest.GetProperty("links").EnumerateArray(), l => l.GetProperty("source").GetString() == $"appi-{instanceId}");
            AssertToolDenied(await ReportingCall(reader, "inventory_relationships", new { kind = "Platform", id = hostId }));

            var brokerId = Guid.NewGuid();
            var topicId = Guid.NewGuid();
            var consumer = new ApplicationInstanceDependency(Guid.NewGuid(), brokerId, TargetKind.MessageBroker,
                null, DependencyAuthKind.None, null, null, Interaction: DependencyInteraction.Consumes,
                ChannelId: topicId, Subscription: "billing", Purpose: "Issue invoices");
            var updated = app with { Instances = [app.Instances.Single() with { Dependencies = [consumer] }] };
            await store.UpdateAsync(s => s with {
                Applications = s.Applications.Select(a => a.Id == app.Id ? updated : a).ToArray(),
                MessageBrokers = [..s.MessageBrokers, new(brokerId, "Orders", null, "ServiceBus", env.Id, null,
                    [], default, default, [], [new(topicId, "events", null, ["billing"])])]
            });
            var topic = new { kind = "Topic", id = topicId, parentId = brokerId };
            var topicReport = await ReportPage(admin, "inventory_relationships", topic);
            var incoming = topicReport.GetProperty("items").EnumerateArray()
                .Where(item => item.GetProperty("direction").GetString() == "incoming").ToArray();
            var fromInstance = Assert.Single(incoming, row => row.GetProperty("resource").GetProperty("id").GetGuid() == instanceId);
            var interaction = fromInstance.GetProperty("relationship").GetProperty("dependency");
            Assert.Equal("Issue invoices", interaction.GetProperty("purpose").GetString());
            Assert.Equal("Consumes", interaction.GetProperty("interaction").GetString());
            var subscription = Assert.Single(incoming, row => row.GetProperty("resource").GetProperty("name").GetString() == "billing");
            var scoped = await ReportPage(admin, "inventory_relationships", new {
                kind = "Subscription", id = subscription.GetProperty("resource").GetProperty("id").GetGuid(), parentId = brokerId
            });
            Assert.Contains("Issue invoices", scoped.GetRawText());
            AssertToolDenied(await ReportingCall(reader, "inventory_relationships", topic));
            Assert.DoesNotContain("billing", (await ReportPage(reader, "inventory_relationships", args)).GetRawText());
        }
        finally
        {
            await store.UpdateAsync(s => s with { Applications = before.Applications, Platforms = before.Platforms,
                Environments = before.Environments, MessageBrokers = before.MessageBrokers,
                AppSettings = before.AppSettings, SecurityContext = before.SecurityContext });
        }
    }

    [Fact]
    public async Task InventoryReports_ReturnStructuredPagesAndPreserveLegacyResults()
    {
        using var admin = await CreateAdminMcpClient();
        var store = fixture.Services.GetRequiredService<IFuseStore>();
        var before = await store.GetAsync();
        var prefix = $"MCP reporting {Guid.NewGuid():N}";
        var tags = Enumerable.Range(1, 3).Select(n => new Tag(Guid.NewGuid(), $"{prefix} {n}", null, null)).ToArray();
        var app = new Application(Guid.NewGuid(), prefix, null, null, null, null, null, null, null, [], [], [], default, default);
        try
        {
            await store.UpdateAsync(s => s with {
                Tags = [..s.Tags, ..tags], Applications = [..s.Applications, app],
                AppSettings = s.AppSettings with { McpServerEnabled = true }
            });
            await AssertReadOnlyTools(admin, "inventory_list_items_page", "inventory_list_applications_page");
            var first = await ReportPage(admin, "inventory_list_items_page", new { entityType = "Tag", query = prefix, limit = 2 });
            Assert.Equal(3, first.GetProperty("total").GetInt32());
            Assert.Equal(0, first.GetProperty("offset").GetInt32());
            Assert.Equal(2, first.GetProperty("limit").GetInt32());
            var offset = first.GetProperty("nextOffset").GetInt32();
            var last = await ReportPage(admin, "inventory_list_items_page", new { entityType = "Tag", query = prefix, limit = 2, offset });
            Assert.Equal(2, offset);
            Assert.Equal(3, last.GetProperty("total").GetInt32());
            Assert.Equal(JsonValueKind.Null, last.GetProperty("nextOffset").ValueKind);
            Assert.Equal(tags.Select(t => t.Id).Order(), ItemIds(first).Concat(ItemIds(last)));

            var application = await ReportPage(admin, "inventory_list_applications_page", new { applicationId = app.Id });
            Assert.Equal(1, application.GetProperty("total").GetInt32());
            Assert.Equal(app.Id, Assert.Single(ItemIds(application)));
            Assert.Equal(JsonValueKind.Null, application.GetProperty("nextOffset").ValueKind);

            foreach (var (name, args) in new (string, object)[] {
                ("inventory_list_items", new { entityType = "Tag", query = prefix, limit = 2 }),
                ("inventory_list_applications", new { applicationId = app.Id })
            })
            {
                var result = (await ReportingCall(admin, name, args)).GetProperty("result");
                var legacy = JsonSerializer.Deserialize<JsonElement>(Assert.Single(result.GetProperty("content").EnumerateArray()).GetProperty("text").GetString()!);
                Assert.Equal(JsonValueKind.Array, legacy.ValueKind);
                Assert.Equal(name == "inventory_list_items" ? 2 : 1, legacy.GetArrayLength());
                if (name == "inventory_list_applications")
                    Assert.True(JsonElement.DeepEquals(legacy, application.GetProperty("items")));
            }
        }
        finally
        {
            await store.UpdateAsync(s => s with { Tags = before.Tags, Applications = before.Applications, AppSettings = before.AppSettings });
        }
    }

    [Fact]
    public async Task IntegrationReports_FilterSavedEvidenceAndTotalsByExplicitGrants()
    {
        using var admin = await CreateAdminMcpClient();
        var store = fixture.Services.GetRequiredService<IFuseStore>();
        var before = await store.GetAsync();
        var roles = fixture.Services.GetRequiredService<IFuseRoleService>();
        var role = (await roles.CreateRole($"Report reader {Guid.NewGuid():N}", "", [SqlIntegrationPermissions.ReadKey])).Value!;
        var key = (await fixture.Services.GetRequiredService<IFuseAPIKeyService>().GenerateNewAPIKey(
            $"Report test {Guid.NewGuid():N}", before.SecurityContext.Users.First(u => u.IsAdmin).Id, [role.Id])).Value;
        using var reader = fixture.CreateUnauthenticatedHttpClient();
        reader.DefaultRequestHeaders.Add("x-api-key", key.RawKey);
        reader.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        reader.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        try
        {
            var verified = DateTimeOffset.UtcNow.AddDays(-3);
            var checkedAt = verified.AddDays(1);
            var app = await SeedAccessAsync(store, verified);
            var instanceId = app.Instances.Single().Id;
            var snapshot = await store.GetAsync();
            var sql = snapshot.IntegrationReviews.Single(r => r.Input.Provider == "sql" && r.ApplicationInstanceIds.Contains(instanceId));
            var priorEvidence = new ReviewEvidence(ReviewStatus.Drift, "Missing database grant", ["Expected Execute"]) {
                ObservedAccess = ["Orders: Select"]
            };
            var priorAttempt = new ReviewAttempt(verified, priorEvidence);
            var latest = new ReviewAttempt(checkedAt, new ReviewEvidence(ReviewStatus.Unknown, "Metadata unavailable", []));
            var pending = sql with { Id = Guid.NewGuid(), Name = "Pending permissions", ApplicationInstanceIds = [],
                LastAttempt = null, LastVerified = null, History = [] };
            await store.UpdateAsync(s => s with {
                IntegrationReviews = [..s.IntegrationReviews.Select(r => r.Id == sql.Id
                    ? r with { LastAttempt = latest, LastVerified = priorAttempt, History = [latest, priorAttempt] }
                    : r.Input.Provider == "servicebus" && r.ApplicationInstanceIds.Contains(instanceId)
                        ? r with { ApplicationInstanceIds = [] } : r), pending],
                SqlIntegrations = s.SqlIntegrations.Select(i => i.Id == sql.Input.IntegrationId
                    ? i with { ConnectionString = "Server=moved;Database=Orders;Password=test-only-secret" } : i).ToArray()
            });

            await AssertReadOnlyTools(admin, "inventory_list_integrations", "inventory_list_findings");
            var listed = ToolNames(await SendMcpAsync(reader, 1, "tools/list", new { }));
            Assert.Contains("inventory_list_integrations", listed);
            Assert.DoesNotContain("inventory_list_findings", listed);
            AssertToolDenied(await ReportingCall(reader, "inventory_list_findings", new { }));
            var integrations = await ReportPage(reader, "inventory_list_integrations", new { });
            var rest = await reader.GetFromJsonAsync<JsonElement>("/api/integrations");
            Assert.Equal(rest.GetArrayLength(), integrations.GetProperty("total").GetInt32());
            Assert.Equal(rest.EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).Order(), ItemIds(integrations).Order());
            Assert.Contains(sql.Input.IntegrationId, ItemIds(integrations));
            Assert.All(integrations.GetProperty("items").EnumerateArray(), i => Assert.Equal("sql", i.GetProperty("provider").GetString()));
            Assert.DoesNotContain("test-only-secret", integrations.GetRawText());
            Assert.Equal(0, (await ReportPage(reader, "inventory_list_integrations", new { provider = "servicebus" })).GetProperty("total").GetInt32());

            var findings = await ReportPage(admin, "inventory_list_findings", new { applicationId = app.Id });
            var restReviews = await admin.GetFromJsonAsync<JsonElement>($"/api/integrationreviews?applicationId={app.Id}");
            Assert.Equal(3, findings.GetProperty("total").GetInt32());
            Assert.Equal(restReviews.EnumerateArray().Select(v => v.GetProperty("review").GetProperty("id").GetGuid()).Order(), ItemIds(findings).Order());
            var relationships = await ReportPage(admin, "inventory_relationships", new { kind = "Instance", id = instanceId });
            var checks = relationships.GetProperty("items").EnumerateArray()
                .Where(v => v.GetProperty("resource").GetProperty("kind").GetString() == "Review").ToArray();
            Assert.Equal(ItemIds(findings).Order(), checks.Select(x => x.GetProperty("resource").GetProperty("id").GetGuid()).Order());
            Assert.All(checks, row => Assert.Equal("incoming", row.GetProperty("direction").GetString()));
            Assert.Contains(checks, row => row.GetProperty("relationship").GetProperty("detail").GetString() == "Via identity · Orders worker");
            Assert.Contains(checks, row => row.GetProperty("relationship").GetProperty("detail").GetString() == "Via account · reader");
            Assert.DoesNotContain("private-reference", relationships.GetRawText());
            Assert.DoesNotContain("test-only-secret", relationships.GetRawText());
            var rows = findings.GetProperty("items").EnumerateArray().ToArray();
            var unknown = rows.Single(row => row.GetProperty("id").GetGuid() == sql.Id);
            Assert.Equal("Unknown", unknown.GetProperty("status").GetString());
            Assert.Equal(checkedAt, unknown.GetProperty("checkedAt").GetDateTimeOffset());
            Assert.Equal(verified, unknown.GetProperty("lastVerifiedAt").GetDateTimeOffset());
            Assert.Equal("Metadata unavailable", unknown.GetProperty("summary").GetString());
            var prior = unknown.GetProperty("previousVerified");
            Assert.Equal(verified, prior.GetProperty("checkedAt").GetDateTimeOffset());
            Assert.Equal("Drift", prior.GetProperty("status").GetString());
            Assert.Equal(priorEvidence.Summary, prior.GetProperty("summary").GetString());
            Assert.Equal("Expected Execute", Assert.Single(prior.GetProperty("details").EnumerateArray()).GetString());
            Assert.Equal("Orders: Select", Assert.Single(prior.GetProperty("observedAccess").EnumerateArray()).GetString());
            Assert.False(unknown.GetProperty("scopeMatches").GetBoolean());
            Assert.Equal(instanceId, Assert.Single(unknown.GetProperty("applications").EnumerateArray()).GetProperty("instanceId").GetGuid());
            var pendingRow = rows.Single(row => row.GetProperty("id").GetGuid() == pending.Id);
            Assert.Equal("Pending", pendingRow.GetProperty("status").GetString());
            Assert.False(pendingRow.TryGetProperty("checkedAt", out var absent) && absent.ValueKind != JsonValueKind.Null);
            Assert.All(rows.Where(r => r.GetProperty("id").GetGuid() != sql.Id), r => Assert.False(r.TryGetProperty("previousVerified", out _)));
            Assert.DoesNotContain("private-reference", findings.GetRawText());
            Assert.DoesNotContain("test-only-secret", findings.GetRawText());

            // Each review binds a principal. Provider and review permissions alone cannot reveal it, even via a count.
            await roles.UpdateRole(role.Id, role.Name, "", [IntegrationReviewPermissions.ReadKey, SqlIntegrationPermissions.ReadKey]);
            var hidden = await ReportPage(reader, "inventory_list_findings", new { integrationId = sql.Input.IntegrationId });
            Assert.Equal(0, hidden.GetProperty("total").GetInt32());
            await roles.UpdateRole(role.Id, role.Name, "", [IntegrationReviewPermissions.ReadKey, SqlIntegrationPermissions.ReadKey, AccountPermissions.ReadKey]);
            var visible = await ReportPage(reader, "inventory_list_findings", new { integrationId = sql.Input.IntegrationId, status = "Unknown" });
            Assert.Equal(1, visible.GetProperty("total").GetInt32());
            var visibleRow = Assert.Single(visible.GetProperty("items").EnumerateArray());
            Assert.Equal(sql.Id, visibleRow.GetProperty("id").GetGuid());
            Assert.Empty(visibleRow.GetProperty("applications").EnumerateArray());
            AssertToolDenied(await ReportingCall(reader, "inventory_list_findings", new { applicationId = app.Id }));
            Assert.Equal(0, (await ReportPage(reader, "inventory_list_findings", new { provider = "servicebus" })).GetProperty("total").GetInt32());

            await store.UpdateAsync(s => s with { SecurityContext = s.SecurityContext with { Posture = SecurityPosture.Unrestricted } });
            await roles.UpdateRole(role.Id, role.Name, "", []);
            var revoked = ToolNames(await SendMcpAsync(reader, 2, "tools/list", new { }));
            foreach (var name in new[] { "inventory_list_integrations", "inventory_list_findings", "inventory_list_items_page", "inventory_list_applications_page" })
            {
                Assert.DoesNotContain(name, revoked);
                AssertToolDenied(await ReportingCall(reader, name, name == "inventory_list_items_page" ? new { entityType = "Tag" } : new { }));
            }
        }
        finally
        {
            await store.UpdateAsync(s => s with {
                Applications = before.Applications, Environments = before.Environments, Accounts = before.Accounts, Identities = before.Identities,
                DataStores = before.DataStores, MessageBrokers = before.MessageBrokers, SqlIntegrations = before.SqlIntegrations,
                ServiceBusIntegrations = before.ServiceBusIntegrations, IntegrationReviews = before.IntegrationReviews, AppSettings = before.AppSettings,
                SecurityContext = s.SecurityContext with { Posture = before.SecurityContext.Posture,
                    Roles = s.SecurityContext.Roles.Where(r => r.Id != role.Id).ToArray(),
                    ApiKeys = s.SecurityContext.ApiKeys.Where(k => k.Id != key.ApiKey.Id).ToArray() }
            });
        }
    }

    private static async Task<JsonElement> ReportingCall(HttpClient client, string name, object arguments) =>
        McpMessage(await SendMcpAsync(client, 3, "tools/call", new { name, arguments }));

    private static async Task AssertReadOnlyTools(HttpClient client, params string[] names)
    {
        var tools = McpMessage(await SendMcpAsync(client, 1, "tools/list", new { })).GetProperty("result").GetProperty("tools");
        foreach (var name in names)
        {
            var tool = Assert.Single(tools.EnumerateArray(), t => t.GetProperty("name").GetString() == name);
            Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        }
    }

    private static void AssertToolDenied(JsonElement message) =>
        Assert.True(message.TryGetProperty("error", out _) || message.GetProperty("result").GetProperty("isError").GetBoolean(), message.GetRawText());

    private static async Task<JsonElement> ReportPage(HttpClient client, string name, object arguments)
    {
        var result = (await ReportingCall(client, name, arguments)).GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out var error) && error.GetBoolean(), result.GetRawText());
        var page = result.GetProperty("structuredContent");
        var text = Assert.Single(result.GetProperty("content").EnumerateArray()).GetProperty("text").GetString()!;
        Assert.True(JsonElement.DeepEquals(page, JsonSerializer.Deserialize<JsonElement>(text)));
        return page;
    }

    private static IEnumerable<Guid> ItemIds(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid());
}
