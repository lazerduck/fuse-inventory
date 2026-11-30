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
    private const string AccessTool = "inventory_get_instance_access";

    [Fact]
    public async Task InstanceAccess_DiscoveryAndResultsRespectTheCallersRoles()
    {
        using var admin = await CreateAdminMcpClient();
        var store = fixture.Services.GetRequiredService<IFuseStore>();
        var before = await store.GetAsync();
        var roles = fixture.Services.GetRequiredService<IFuseRoleService>();
        var role = (await roles.CreateRole($"Access reader {Guid.NewGuid():N}", "", [ApplicationPermissions.ReadKey])).Value!;
        var owner = before.SecurityContext.Users.First(u => u.IsAdmin);
        var key = (await fixture.Services.GetRequiredService<IFuseAPIKeyService>()
            .GenerateNewAPIKey($"Access key {Guid.NewGuid():N}", owner.Id, [role.Id])).Value;
        using var reader = fixture.CreateUnauthenticatedHttpClient();
        reader.DefaultRequestHeaders.Add("x-api-key", key.RawKey);
        reader.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        reader.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var checkedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var app = await SeedAccessAsync(store, checkedAt);
        var instanceId = app.Instances.Single().Id;
        try
        {
            var listing = McpMessage(await SendMcpAsync(reader, 1, "tools/list", new { }));
            var tool = Assert.Single(listing.GetProperty("result").GetProperty("tools").EnumerateArray(),
                t => t.GetProperty("name").GetString() == AccessTool);
            Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.Equal(new[] { "applicationId", "instanceId" },
                tool.GetProperty("inputSchema").GetProperty("required").EnumerateArray().Select(p => p.GetString()).Order());

            var rows = await ReadAndCompareAsync(admin, app.Id, instanceId);
            Assert.Equal(new[] { "sql", "servicebus" }, rows.EnumerateArray().Select(r => r.GetProperty("provider").GetString()));
            Assert.Equal("Drift", rows[0].GetProperty("status").GetString());
            Assert.Equal("SQL grant missing", rows[0].GetProperty("observed")[0].GetString());
            var bus = rows[1];
            Assert.Equal(checkedAt, bus.GetProperty("checkedAt").GetDateTimeOffset());
            Assert.Equal("Matched", bus.GetProperty("status").GetString());
            Assert.Contains("Sender on queue orders", bus.GetProperty("expected")[0].GetString());
            Assert.Equal("Saved queue observation", bus.GetProperty("observed")[0].GetString());
            Assert.DoesNotContain("private-reference", rows.GetRawText());

            Assert.Empty((await ReadAndCompareAsync(reader, app.Id, instanceId)).EnumerateArray());
            await roles.UpdateRole(role.Id, role.Name, "", [ApplicationPermissions.ReadKey,
                AccountPermissions.ReadKey, DataStorePermissions.ReadKey, SqlIntegrationPermissions.ReadKey]);
            var onlySql = Assert.Single((await ReadAndCompareAsync(reader, app.Id, instanceId)).EnumerateArray());
            Assert.Equal("sql", onlySql.GetProperty("provider").GetString());
            Assert.Equal("Unknown", onlySql.GetProperty("status").GetString());
            Assert.Contains("Select", onlySql.GetProperty("expected")[0].GetString());
            Assert.Contains("unavailable with your permissions", onlySql.GetProperty("observed")[0].GetString());
            Assert.DoesNotContain("SQL grant missing", onlySql.GetRawText());

            var wrongApp = await CallAccessAsync(admin, Guid.NewGuid(), instanceId);
            Assert.True(wrongApp.GetProperty("result").GetProperty("isError").GetBoolean());

            // Opening the UI's posture must never implicitly open MCP data.
            await store.UpdateAsync(s => s with { SecurityContext = s.SecurityContext with { Posture = SecurityPosture.Unrestricted } });
            await roles.UpdateRole(role.Id, role.Name, "", [ApplicationPermissions.ReadKey]);
            Assert.Empty(AccessRows(await CallAccessAsync(reader, app.Id, instanceId)).EnumerateArray());
            await roles.UpdateRole(role.Id, role.Name, "", []);
            Assert.DoesNotContain(AccessTool, ToolNames(await SendMcpAsync(reader, 2, "tools/list", new { })));
            var denied = await CallAccessAsync(reader, app.Id, instanceId);
            Assert.True(denied.TryGetProperty("error", out _) || denied.GetProperty("result").GetProperty("isError").GetBoolean());
        }
        finally
        {
            await store.UpdateAsync(s => s with {
                Applications = before.Applications, Environments = before.Environments, Identities = before.Identities,
                Accounts = before.Accounts, DataStores = before.DataStores, MessageBrokers = before.MessageBrokers,
                SqlIntegrations = before.SqlIntegrations, ServiceBusIntegrations = before.ServiceBusIntegrations,
                IntegrationReviews = before.IntegrationReviews,
                AppSettings = s.AppSettings with { McpServerEnabled = before.AppSettings.McpServerEnabled },
                SecurityContext = s.SecurityContext with {
                    Posture = before.SecurityContext.Posture,
                    Roles = s.SecurityContext.Roles.Where(r => r.Id != role.Id).ToArray(),
                    ApiKeys = s.SecurityContext.ApiKeys.Where(k => k.Id != key.ApiKey.Id).ToArray()
                }
            });
        }
    }

    private static async Task<JsonElement> CallAccessAsync(HttpClient client, Guid applicationId, Guid instanceId) =>
        McpMessage(await SendMcpAsync(client, 3, "tools/call", new { name = AccessTool, arguments = new { applicationId, instanceId } }));

    private static JsonElement AccessRows(JsonElement message)
    {
        var result = message.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out var error) && error.GetBoolean(), result.GetRawText());
        var text = Assert.Single(result.GetProperty("content").EnumerateArray()).GetProperty("text").GetString()!;
        var structured = result.GetProperty("structuredContent");
        Assert.True(JsonElement.DeepEquals(structured, JsonSerializer.Deserialize<JsonElement>(text)));
        return structured.GetProperty("rows");
    }

    private static async Task<JsonElement> ReadAndCompareAsync(HttpClient client, Guid applicationId, Guid instanceId)
    {
        var rest = await client.GetFromJsonAsync<JsonElement>($"/api/application/{applicationId}/instances/{instanceId}/access");
        var mcpRows = AccessRows(await CallAccessAsync(client, applicationId, instanceId));
        // MCP omits absent optional fields; the REST serializer emits them as null.
        var presentFields = rest.GetProperty("rows").EnumerateArray()
            .Select(row => row.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null)
                .ToDictionary(p => p.Name, p => p.Value));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(presentFields), mcpRows), mcpRows.GetRawText());
        return mcpRows;
    }

    private static async Task<Application> SeedAccessAsync(IFuseStore store, DateTimeOffset checkedAt)
    {
        var env = new EnvironmentInfo(Guid.NewGuid(), "MCP access lab", null, []);
        var database = new DataStore(Guid.NewGuid(), "Orders SQL", null, "SQL Server", env.Id, null, null, [], default, default);
        var broker = new MessageBroker(Guid.NewGuid(), "Orders bus", null, "Azure Service Bus", env.Id, null, [], default, default);
        var account = new Account(Guid.NewGuid(), database.Id, TargetKind.DataStore, AuthKind.UserPassword,
            new(SecretBindingKind.PlainReference, "private-reference", null), "reader", null,
            [new(Guid.NewGuid(), "Orders", null, [Privilege.Select])], [], default, default);
        var identity = new Identity(Guid.NewGuid(), "Orders worker", IdentityKind.AzureManagedIdentity, null, null,
            [], [], default, default, new(Guid.NewGuid(), Guid.NewGuid()));
        var instance = new ApplicationInstance(Guid.NewGuid(), env.Id, null, null, null, null, null,
            [new(Guid.NewGuid(), database.Id, TargetKind.DataStore, null, DependencyAuthKind.Account, account.Id, null),
             new(Guid.NewGuid(), broker.Id, TargetKind.MessageBroker, null, DependencyAuthKind.Identity, null, identity.Id)], [], default, default);
        var app = new Application(Guid.NewGuid(), "Orders", null, null, null, null, null, null, null, [], [instance], [], default, default);
        var sql = new SqlIntegration(Guid.NewGuid(), "SQL", database.Id, "Server=sql;Database=Orders", null, SqlPermissions.Read, default, default);
        var bus = new ServiceBusConnection(Guid.NewGuid(), "Bus", broker.Id, "/subscriptions/s/resourceGroups/lab/providers/Microsoft.ServiceBus/namespaces/lab",
            SecretProviderAuthMode.ManagedIdentity, default, default);
        var input = new ReviewInput("servicebus", bus.Id, "data-role", null,
            new() { ["queue"] = "orders", ["role"] = "Sender", ["identityId"] = identity.Id.ToString() });
        var sqlInput = new ReviewInput("sql", sql.Id, "account-grants", account.Id, new());
        await store.UpdateAsync(s =>
        {
            var next = s with {
                Applications = [.. s.Applications, app], Environments = [.. s.Environments, env], Identities = [.. s.Identities, identity],
                Accounts = [.. s.Accounts, account], DataStores = [.. s.DataStores, database], MessageBrokers = [.. s.MessageBrokers, broker],
                SqlIntegrations = [.. s.SqlIntegrations, sql], ServiceBusIntegrations = [.. s.ServiceBusIntegrations, bus],
                SecurityContext = s.SecurityContext with { Posture = SecurityPosture.FullyRestricted },
                AppSettings = s.AppSettings with { McpServerEnabled = true }
            };
            ReviewDefinition Review(ReviewInput check, ReviewEvidence evidence)
            {
                var attempt = new ReviewAttempt(checkedAt, evidence);
                return new(Guid.NewGuid(), Guid.NewGuid(), check.Kind, check, 0, [instance.Id],
                    attempt, attempt, [attempt], ReviewSources.Scope(next, check));
            }
            return next with { IntegrationReviews = [.. next.IntegrationReviews,
                Review(sqlInput, new(ReviewStatus.Drift, "SQL grant missing", [])),
                Review(input, new(ReviewStatus.Matched, "Saved queue observation", []))] };
        });
        return app;
    }
}
