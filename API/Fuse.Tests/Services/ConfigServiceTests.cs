using System.IO.Compression;
using Fuse.Core.Configs;
using Fuse.Data.Stores;
using System.Text.Json;
using Fuse.Core.Areas.Config;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.Logging;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Tests.Helpers;
using Fuse.Tests.TestInfrastructure;
using Moq;
using Xunit;

namespace Fuse.Tests.Services;

public class ConfigServiceTests
{
    private static ConfigService CreateService(IFuseStore store, FakeAuditService? audit = null) =>
        new(store, audit ?? new FakeAuditService(), Mock.Of<ILogService>(), new FakeCurrentUser());

    private static InMemoryFuseStore NewStoreWith(
        Application[]? applications = null,
        DataStore[]? dataStores = null,
        Platform[]? platforms = null,
        ExternalResource[]? externalResources = null,
        Account[]? accounts = null,
        Tag[]? tags = null,
        EnvironmentInfo[]? environments = null)
    {
        var snapshot = new Snapshot(
            Applications: applications ?? Array.Empty<Application>(),
            DataStores: dataStores ?? Array.Empty<DataStore>(),
            Platforms: platforms ?? Array.Empty<Platform>(),
            ExternalResources: externalResources ?? Array.Empty<ExternalResource>(),
            Accounts: accounts ?? Array.Empty<Account>(),
            Identities: Array.Empty<Identity>(),
            Tags: tags ?? Array.Empty<Tag>(),
            Environments: environments ?? Array.Empty<EnvironmentInfo>(),
            KumaIntegrations: Array.Empty<KumaIntegration>(),
            SecretProviders: Array.Empty<SecretProvider>(),
            SqlIntegrations: Array.Empty<SqlIntegration>(),
            Positions: Array.Empty<Position>(),
            ResponsibilityTypes: Array.Empty<ResponsibilityType>(),
            ResponsibilityAssignments: Array.Empty<ResponsibilityAssignment>(),
            Risks: Array.Empty<Risk>(),
            MessageBrokers: Array.Empty<MessageBroker>(),
            SecurityContext: SecurityContextHelper.Get,
            AppSettings: new AppSettings()
        );
        return new InMemoryFuseStore(snapshot);
    }

    private static string TagDocument(Guid id, string name) =>
        JsonSerializer.Serialize(new { tags = new[] { new { id, name } } });

    private static async Task<string?> ReadBackedUpTagAsync(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        await using var entry = archive.GetEntry("tags.json")!.Open();
        using var backup = await JsonDocument.ParseAsync(entry);
        return backup.RootElement[0].GetProperty("name").GetString();
    }

    [Fact]
    public async Task ImportAsync_QueuedImportsBackUpTheImmediatelyPrecedingSave()
    {
        var directory = Directory.CreateTempSubdirectory("fuse-import-");
        try
        {
            var options = new JsonFuseStoreOptions { DataDirectory = directory.FullName };
            using var store = new JsonFuseStore(options);
            var service = CreateService(store);
            var tag = new Tag(Guid.NewGuid(), "Before", null, null);
            await store.UpdateAsync(s => s with { Tags = [tag] });

            // Queue both imports behind an in-flight update so the second is
            // already waiting for the store when the first starts its backup.
            var acquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            var holding = Task.Run(() => store.UpdateAsync(s =>
            {
                acquired.SetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                return s;
            }));
            await acquired.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Task first, second;
            try
            {
                first = service.ImportAsync(TagDocument(tag.Id, "First"), ConfigFormat.Json);
                second = service.ImportAsync(TagDocument(tag.Id, "Second"), ConfigFormat.Json);
            }
            finally { release.Set(); }

            await Task.WhenAll(holding, first, second).WaitAsync(TimeSpan.FromSeconds(15));
            using var reopened = new JsonFuseStore(options);
            Assert.Equal("Second", Assert.Single((await reopened.GetAsync()).Tags).Name);
            var path = Path.Combine(directory.FullName, "fuse-data.bak");
            Assert.Equal("First", await ReadBackedUpTagAsync(path));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task ImportAsync_FailedSaveKeepsThePreviousRecoveryPoint()
    {
        var directory = Directory.CreateTempSubdirectory("fuse-import-");
        try
        {
            var options = new JsonFuseStoreOptions { DataDirectory = directory.FullName };
            using var store = new JsonFuseStore(options);
            var service = CreateService(store);
            var tag = new Tag(Guid.NewGuid(), "Before", null, null);
            await store.UpdateAsync(s => s with { Tags = [tag] });
            await service.ImportAsync(TagDocument(tag.Id, "Accepted"), ConfigFormat.Json);
            var path = Path.Combine(directory.FullName, "fuse-data.bak");
            var backup = await File.ReadAllBytesAsync(path);

            Directory.CreateDirectory(Path.Combine(directory.FullName, "tags.json.tmp"));
            var error = await Record.ExceptionAsync(() => service.ImportAsync(TagDocument(tag.Id, "Rejected"), ConfigFormat.Json));
            Assert.True(error is IOException or UnauthorizedAccessException, $"Unexpected error: {error}");

            using var reopened = new JsonFuseStore(options);
            Assert.Equal("Accepted", Assert.Single((await reopened.GetAsync()).Tags).Name);
            Assert.Equal("Before", await ReadBackedUpTagAsync(path));
            Assert.Equal(backup, await File.ReadAllBytesAsync(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task ExportAsync_Json_ReturnsValidJson()
    {
        var app = new Application(
            Guid.NewGuid(),
            "TestApp",
            "1.0",
            null,
            null,
            null,
            null,
            null,
            null,
            new HashSet<Guid>(),
            Array.Empty<ApplicationInstance>(),
            Array.Empty<ApplicationPipeline>(),
            DateTime.UtcNow,
            DateTime.UtcNow
        );
        
        var store = NewStoreWith(applications: new[] { app });
        var service = CreateService(store);

        var result = await service.ExportAsync(ConfigFormat.Json);

        Assert.False(string.IsNullOrEmpty(result));
        var parsed = JsonDocument.Parse(result);
        Assert.True(parsed.RootElement.TryGetProperty("applications", out var applications));
        Assert.Contains("TestApp", result);
        Assert.Equal(1, applications.GetArrayLength());
    }

    [Fact]
    public async Task ExportAsync_RecordsAuditEvent()
    {
        var audit = new FakeAuditService();
        var service = CreateService(NewStoreWith(), audit);

        await service.ExportAsync(ConfigFormat.Json);

        var log = Assert.Single(audit.Logs);
        Assert.Equal(AuditAction.ConfigExported, log.Action);
    }

    [Fact]
    public async Task ExportAsync_Yaml_ReturnsValidYaml()
    {
        var tag = new Tag(Guid.NewGuid(), "Production", "Production environment", TagColor.Red);
        
        var store = NewStoreWith(tags: new[] { tag });

        var service = CreateService(store);

        var result = await service.ExportAsync(ConfigFormat.Yaml);

        Assert.False(string.IsNullOrEmpty(result));
        Assert.Contains("Production", result);
        Assert.Contains("tags:", result);
    }

    [Fact]
    public async Task GetTemplateAsync_Json_ReturnsTemplate()
    {
        var store = NewStoreWith();
        var service = CreateService(store);

        var result = await service.GetTemplateAsync(ConfigFormat.Json);

        Assert.False(string.IsNullOrEmpty(result));
        Assert.Contains("Example", result);

        var parsed = JsonDocument.Parse(result);
        Assert.True(parsed.RootElement.TryGetProperty("applications", out _));
    }

    [Fact]
    public async Task GetTemplateAsync_Yaml_ReturnsTemplate()
    {
        var store = NewStoreWith();
        var service = CreateService(store);

        var result = await service.GetTemplateAsync(ConfigFormat.Yaml);

        Assert.False(string.IsNullOrEmpty(result));
        Assert.Contains("Example", result);
    }

    [Fact]
    public async Task ImportAsync_Json_AddsNewItems()
    {
        var store = NewStoreWith();
        var service = CreateService(store);

        var newAppId = Guid.NewGuid();
        var importJson = $$"""
            {
                "applications": [
                    {
                        "id": "{{newAppId}}",
                        "name": "ImportedApp",
                        "version": "1.0",
                        "tagIds": [],
                        "instances": [],
                        "pipelines": [],
                        "createdAt": "2024-01-01T00:00:00Z",
                        "updatedAt": "2024-01-01T00:00:00Z"
                    }
                ]
            }
            """;

        await service.ImportAsync(importJson, ConfigFormat.Json);

        var snapshot = await store.GetAsync();
        var app = Assert.Single(snapshot.Applications);
        Assert.Equal(newAppId, app.Id);
        Assert.Equal("ImportedApp", app.Name);
    }

    [Fact]
    public async Task ImportAsync_RecordsAuditEvent()
    {
        var audit = new FakeAuditService();
        var service = CreateService(NewStoreWith(), audit);

        await service.ImportAsync("{}", ConfigFormat.Json);

        var log = Assert.Single(audit.Logs);
        Assert.Equal(AuditAction.ConfigImported, log.Action);
    }

    [Fact]
    public async Task ImportAsync_Json_UpdatesExistingItems()
    {
        var appId = Guid.NewGuid();
        var existingApp = new Application(
                appId,
                "OldName",
                "1.0",
                null,
                null,
                null,
                null,
                null,
                null,
                new HashSet<Guid>(),
                Array.Empty<ApplicationInstance>(),
                Array.Empty<ApplicationPipeline>(),
                DateTime.UtcNow,
                DateTime.UtcNow
            );

        var store = NewStoreWith(applications: new[] { existingApp });
        var service = CreateService(store);

        var importJson = $$"""
            {
                "applications": [
                    {
                        "id": "{{appId}}",
                        "name": "UpdatedName",
                        "version": "2.0",
                        "tagIds": [],
                        "instances": [],
                        "pipelines": [],
                        "createdAt": "2024-01-01T00:00:00Z",
                        "updatedAt": "2024-01-01T00:00:00Z"
                    }
                ]
            }
            """;

        await service.ImportAsync(importJson, ConfigFormat.Json);

        var snapshot = await store.GetAsync();
        var app = Assert.Single(snapshot.Applications);
        Assert.Equal(appId, app.Id);
        Assert.Equal("UpdatedName", app.Name);
        Assert.Equal("2.0", app.Version);
    }

    [Fact]
    public async Task ImportAsync_Json_PreservesUnmentionedItems()
    {
        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var app1 = new Application(
                app1Id,
                "App1",
                "1.0",
                null,
                null,
                null,
                null,
                null,
                null,
                new HashSet<Guid>(),
                Array.Empty<ApplicationInstance>(),
                Array.Empty<ApplicationPipeline>(),
                DateTime.UtcNow,
                DateTime.UtcNow
            );
        var app2 = new Application(
                app2Id,
                "App2",
                "1.0",
                null,
                null,
                null,
                null,
                null,
                null,
                new HashSet<Guid>(),
                Array.Empty<ApplicationInstance>(),
                Array.Empty<ApplicationPipeline>(),
                DateTime.UtcNow,
                DateTime.UtcNow
            );

        var store = NewStoreWith(applications: new[] { app1, app2 });
        var service = CreateService(store);

        var importJson = $$"""
            {
                "applications": [
                    {
                        "id": "{{app1Id}}",
                        "name": "UpdatedApp1",
                        "version": "2.0",
                        "tagIds": [],
                        "instances": [],
                        "pipelines": [],
                        "createdAt": "2024-01-01T00:00:00Z",
                        "updatedAt": "2024-01-01T00:00:00Z"
                    }
                ]
            }
            """;

        await service.ImportAsync(importJson, ConfigFormat.Json);

        var snapshot = await store.GetAsync();
        Assert.Equal(2, snapshot.Applications.Count);
        Assert.Contains(snapshot.Applications, app => app.Id == app1Id && app.Name == "UpdatedApp1");
        Assert.Contains(snapshot.Applications, app => app.Id == app2Id && app.Name == "App2");
    }

    [Fact]
    public async Task ImportAsync_Yaml_Works()
    {
        var store = NewStoreWith();
        var service = CreateService(store);

        var tagId = Guid.NewGuid();
        var importYaml = $@"
tags:
  - id: {tagId}
    name: ImportedTag
    description: A test tag
    color: Blue
";

        await service.ImportAsync(importYaml, ConfigFormat.Yaml);

        var snapshot = await store.GetAsync();
        var tag = Assert.Single(snapshot.Tags);
        Assert.Equal(tagId, tag.Id);
        Assert.Equal("ImportedTag", tag.Name);
        Assert.Equal(TagColor.Blue, tag.Color);
    }

    [Theory]
    [InlineData(ConfigFormat.Json)]
    [InlineData(ConfigFormat.Yaml)]
    public async Task ExportAndImport_PreserveNestedInventoryAndOptionalValues(ConfigFormat format)
    {
        var now = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567);
        var env = Guid.NewGuid();
        var platform = Guid.NewGuid();
        var store = Guid.NewGuid();
        var account = Guid.NewGuid();
        var instance = Guid.NewGuid();
        var tag = Guid.NewGuid();
        var source = NewStoreWith(
            tags: [new Tag(tag, "Dispatch", null, TagColor.Teal)],
            environments: [new EnvironmentInfo(env, "Live", null, [tag])],
            platforms: [new Platform(platform, "Cluster", null, null, PlatformKind.Cluster, ["192.0.2.4"], null,
                [tag], now, now, [new PlatformNode(Guid.NewGuid(), "Node", null, null, ["192.0.2.5"], null)])],
            dataStores: [new DataStore(store, "Orders", null, "PostgreSQL", env, platform, null, [], now, now)],
            applications: [new Application(Guid.NewGuid(), "Dispatch", "1.0", null, "", "Línea 1\nLine 2", null,
                new Uri("https://example.test/Repo"), null, [tag],
                [new ApplicationInstance(instance, env, platform, null, new Uri("https://example.test/Health?mode=A"),
                    null, null, [new ApplicationInstanceDependency(Guid.NewGuid(), store, TargetKind.DataStore, 5432,
                        DependencyAuthKind.Account, account, null)], [], now, now)],
                [new ApplicationPipeline(Guid.NewGuid(), "Build", new Uri("https://example.test/build"))], now, now)],
            accounts: [new Account(account, store, TargetKind.DataStore, AuthKind.UserPassword,
                new SecretBinding(SecretBindingKind.None, null, null), "reader", new() { ["label"] = "001" },
                [new Grant(Guid.NewGuid(), "orders", "public", [Privilege.Select])], [tag], now, now)]);
        await source.UpdateAsync(s => s with
        {
            Identities = [new Identity(Guid.NewGuid(), "Dispatcher", IdentityKind.Custom, null, instance,
                [new IdentityAssignment(Guid.NewGuid(), TargetKind.DataStore, store, "Reader", null)], [], now, now)],
            KumaIntegrations = [new KumaIntegration(Guid.NewGuid(), "Status", [env], null, null,
                new Uri("https://kuma.example.test"), "fixture", now, now)]
        });
        var original = CreateService(source);
        var expected = await original.ExportAsync(ConfigFormat.Json);
        var backup = await original.ExportAsync(format);
        var destination = CreateService(NewStoreWith());

        await destination.ImportAsync(backup, format);
        Assert.Equal(expected, await destination.ExportAsync(ConfigFormat.Json));
        await destination.ImportAsync(backup, format);
        Assert.Equal(expected, await destination.ExportAsync(ConfigFormat.Json));
    }

    [Theory]
    [InlineData(ConfigFormat.Json, "instances")]
    [InlineData(ConfigFormat.Json, "pipelines")]
    [InlineData(ConfigFormat.Yaml, "instances")]
    [InlineData(ConfigFormat.Yaml, "pipelines")]
    public async Task Import_RejectsAnIncompleteApplicationWithoutErasingChildren(ConfigFormat format, string missing)
    {
        var now = DateTime.UtcNow;
        var app = new Application(Guid.NewGuid(), "Freight", null, null, null, null, null, null, null, [],
            [new ApplicationInstance(Guid.NewGuid(), Guid.NewGuid(), null, null, null, null, null, [], [], now, now)],
            [new ApplicationPipeline(Guid.NewGuid(), "Deploy", null)], now, now);
        var store = NewStoreWith(applications: [app]);
        var service = CreateService(store);
        var present = missing == "instances" ? "pipelines" : "instances";
        var content = format == ConfigFormat.Yaml
            ? $"applications:\n- id: {app.Id}\n  name: Edited\n  {present}: []\n  tagIds: []"
            : $$"""{"applications":[{"id":"{{app.Id}}","name":"Edited","{{present}}":[],"tagIds":[]}]}""";

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ImportAsync(content, format));
        Assert.Contains(missing, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(app, Assert.Single(store.Current!.Applications));
    }

    [Theory]
    [InlineData(ConfigFormat.Json)]
    [InlineData(ConfigFormat.Yaml)]
    public async Task Import_RejectsRepeatedIdsBeforeMergingAnyRecords(ConfigFormat format)
    {
        var store = NewStoreWith();
        var service = CreateService(store);
        var tagId = Guid.NewGuid();
        var file = format == ConfigFormat.Yaml
            ? $"tags:\n- id: {tagId}\n  name: Operations\n- id: {tagId}\n  name: Logistics\n"
            : $$"""{"tags":[{"id":"{{tagId}}","name":"Operations"},{"id":"{{tagId}}","name":"Logistics"}]}""";

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ImportAsync(file, format));
        Assert.Contains("duplicate", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(tagId.ToString(), error.Message);
        Assert.Empty(store.Current!.Tags);
    }

    [Fact]
    public async Task Import_RejectsAmbiguousNestedIdsAndIncompleteDependencies()
    {
        var store = NewStoreWith();
        var service = CreateService(store);
        var id = Guid.NewGuid();
        var file = $$"""
            applications:
            - id: {{Guid.NewGuid()}}
              name: Dispatch
              tagIds: []
              instances:
              - id: {{Guid.NewGuid()}}
                tagIds: []
              pipelines:
              - id: {{id}}
                name: Build
              - id: {{id}}
                name: Deploy
            """;
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ImportAsync(file, ConfigFormat.Yaml));
        Assert.Contains("pipelines", duplicate.Message, StringComparison.OrdinalIgnoreCase);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ImportAsync(file[..file.IndexOf("  pipelines:", StringComparison.Ordinal)] + "  pipelines: []", ConfigFormat.Yaml));
        Assert.Contains("dependencies", missing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(store.Current!.Applications);
    }

    [Theory]
    [InlineData("applications: [null]", "applications")]
    [InlineData("tags: [{name: Unkeyed}]", "tags")]
    [InlineData("platforms: [{id: 00000000-0000-0000-0000-000000000001}]", "ipAddresses")]
    [InlineData("kumaIntegrations: [{id: 00000000-0000-0000-0000-000000000001}]", "environmentIds")]
    public async Task Import_MalformedRecordReportsTheAffectedField(string yaml, string field)
    {
        var store = NewStoreWith();
        var initial = store.Current;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(store).ImportAsync(yaml, ConfigFormat.Yaml));
        Assert.Contains(field, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(initial, store.Current);
    }

    [Fact]
    public async Task Import_ExplicitlyEmptyChildListRemainsAnIntentionalReplacement()
    {
        var now = DateTime.UtcNow;
        var app = new Application(Guid.NewGuid(), "Freight", null, null, null, null, null, null, null, [],
            [], [new ApplicationPipeline(Guid.NewGuid(), "Deploy", null)], now, now);
        var store = NewStoreWith(applications: [app], tags: [new Tag(Guid.NewGuid(), "Operations", null, null)]);
        var service = CreateService(store);
        await service.ImportAsync($"applications:\n- id: {app.Id}\n  name: Freight\n  instances: []\n  pipelines: []\n  tagIds: []", ConfigFormat.Yaml);
        Assert.Empty(Assert.Single(store.Current!.Applications).Pipelines);
        Assert.Single(store.Current.Tags);
    }

    [Fact]
    public async Task ImportAsync_AcceptsLegacyYamlWithUriObjectAndNestedSegments()
    {
        var store = NewStoreWith();
        await CreateService(store).ImportAsync("""
            applications:
            - id: 00000000-0000-0000-0000-000000000001
              name: Warehouse
              repositoryUri:
                absoluteUri: https://example.test/Repo
                segments:
                - /
                - Repo
                originalString: https://example.test/Repo
              pipelines: []
              instances: []
            """, ConfigFormat.Yaml);
        Assert.Equal("https://example.test/Repo", Assert.Single(store.Current!.Applications).RepositoryUri?.OriginalString);
    }

    [Theory]
    [InlineData(ConfigFormat.Json)]
    [InlineData(ConfigFormat.Yaml)]
    public async Task Import_ChangedApplicationInvalidatesDraftWithoutVersioningIdenticalReplays(ConfigFormat format)
    {
        var now = DateTime.UtcNow;
        var app = new Application(Guid.NewGuid(), "Billing", "1", null, "Finance", null, null, null,
            null, [], [], [], now, now, Guid.NewGuid());
        var store = NewStoreWith(applications: [app]);
        var service = CreateService(store);
        var original = await service.ExportAsync(format);
        var changed = original.Replace("Finance", "Operations", StringComparison.Ordinal);
        Assert.NotEqual(original, changed);

        await service.ImportAsync(changed, format);
        var updated = Assert.Single(store.Current!.Applications);
        Assert.Equal("Operations", updated.Owner);
        Assert.NotEqual(app.Revision, updated.Revision);
        Assert.NotEqual(Guid.Empty, updated.Revision);
        Assert.DoesNotContain("revision", original, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(changed, await service.ExportAsync(format));

        await service.ImportAsync(changed, format);
        Assert.Equal(updated.Revision, Assert.Single(store.Current!.Applications).Revision);
        await service.ImportAsync(original, format);
        var restored = Assert.Single(store.Current!.Applications);
        Assert.Equal("Finance", restored.Owner);
        Assert.NotEqual(updated.Revision, restored.Revision);
        Assert.NotEqual(app.Revision, restored.Revision);
        Assert.Equal(original, await service.ExportAsync(format));
    }

    [Theory]
    [InlineData(ConfigFormat.Json)]
    [InlineData(ConfigFormat.Yaml)]
    public async Task Import_OldFileCannotSetTheLiveEditRevision(ConfigFormat format)
    {
        var now = DateTime.UtcNow;
        var app = new Application(Guid.NewGuid(), "Billing", "1", null, "Finance", null, null, null,
            null, [], [], [], now, now, Guid.NewGuid());
        var source = CreateService(NewStoreWith(applications: [app]));
        var backup = await source.ExportAsync(format);
        if (!backup.Contains("revision", StringComparison.OrdinalIgnoreCase))
        {
            backup = format == ConfigFormat.Json
                ? backup.Replace("\"owner\":", $"\"revision\": \"{app.Revision}\", \"owner\":")
                : backup.Replace("owner: Finance", $"revision: {app.Revision}\n  owner: Finance");
        }
        Assert.Contains(app.Revision.ToString(), backup);
        var destination = NewStoreWith();
        await CreateService(destination).ImportAsync(backup, format);
        var imported = Assert.Single(destination.Current!.Applications);
        Assert.Equal("Finance", imported.Owner);
        Assert.NotEqual(Guid.Empty, imported.Revision);
        Assert.NotEqual(app.Revision, imported.Revision);
    }

    [Fact]
    public async Task ImportAsync_ReconstructsSelfReferencingUrlsInLegacyYaml()
    {
        var store = NewStoreWith();
        await CreateService(store).ImportAsync("""
            applications:
            - id: 00000000-0000-0000-0000-000000000001
              name: Warehouse
              repositoryUri: &o0
                absoluteUri: *o0
                authority: example.test:8080
                pathAndQuery: /Health?mode=A%20B
                scheme: http
                fragment: '#Tab'
                originalString: *o0
              pipelines: &o1 []
              instances: []
            - id: 00000000-0000-0000-0000-000000000002
              name: Returns
              pipelines: *o1
              instances: []
            """, ConfigFormat.Yaml);

        var applications = store.Current!.Applications;
        Assert.Equal("http://example.test:8080/Health?mode=A%20B#Tab", applications[0].RepositoryUri?.OriginalString);
        Assert.Empty(applications[1].Pipelines);
    }

    [Fact]
    public async Task ImportAsync_InvalidJson_ThrowsException()
    {
        var store = NewStoreWith();
        var service = CreateService(store);

        var invalidJson = "{ invalid json }";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await service.ImportAsync(invalidJson, ConfigFormat.Json));
        Assert.Contains("Failed to parse", ex.Message);
    }

    [Fact]
    public async Task ImportAsync_PartialImport_Works()
    {
        var store = NewStoreWith();
        var service = CreateService(store);

        var envId = Guid.NewGuid();
        var importJson = $$"""
            {
                "environments": [
                    {
                        "id": "{{envId}}",
                        "name": "Production",
                        "description": "Production environment",
                        "tagIds": []
                    }
                ]
            }
            """;

        await service.ImportAsync(importJson, ConfigFormat.Json);

        var snapshot = await store.GetAsync();
        var environment = Assert.Single(snapshot.Environments);
        Assert.Equal(envId, environment.Id);
        Assert.Equal("Production", environment.Name);
        Assert.Empty(snapshot.Applications);
    }

    [Fact]
    public async Task ImportAsync_Json_AddsKumaIntegrations()
    {
        var store = NewStoreWith();
        var service = CreateService(store);

        var kumaId = Guid.NewGuid();
        var importJson = $$"""
        {
            "kumaIntegrations": [
                {
                    "id": "{{kumaId}}",
                    "name": "Kuma Prod",
                    "environmentIds": [],
                    "platformId": null,
                    "accountId": null,
                    "uri": "https://kuma.example.com",
                    "apiKey": "token",
                    "createdAt": "2024-01-01T00:00:00Z",
                    "updatedAt": "2024-01-01T00:00:00Z"
                }
            ]
        }
        """;

        await service.ImportAsync(importJson, ConfigFormat.Json);

        var snapshot = await store.GetAsync();
        var kuma = Assert.Single(snapshot.KumaIntegrations);
        Assert.Equal(kumaId, kuma.Id);
        Assert.Equal("Kuma Prod", kuma.Name);
    }
}
