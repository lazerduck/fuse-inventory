using Fuse.Core.Commands;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Services;
using Fuse.Tests.TestInfrastructure;
using Moq;
using Xunit;
using static Fuse.Core.Commands.BulkAccountStatus;

namespace Fuse.Tests.Services;

public partial class AccountServiceTests
{
    private static Application BulkApp() => new(Guid.NewGuid(), "Target", null, null, null, null, null,
        null, null, [], [], [], DateTime.UtcNow, DateTime.UtcNow);

    private static BulkAccountRow BulkRow(Guid target, string name = "reader") => new(Guid.NewGuid(),
        new(target, TargetKind.Application, AuthKind.UserPassword, new(SecretBindingKind.None, null, null), name, null, [], []));

    private static BulkAssignGrants Assign(Account account, params Grant[] grants) =>
        new(account.TargetId, account.TargetKind, [new(account.Id, account.UpdatedAt)], grants, Preview: false);

    [Fact]
    public async Task BulkCreate_PreviewIsReadOnlyAndRetriesCheckTheEntireAccount()
    {
        var app = BulkApp();
        var store = NewStore(apps: [app]);
        var service = CreateService(store);
        var row = BulkRow(app.Id);
        var grant = new Grant(Guid.NewGuid(), "Orders", null, [Privilege.Insert, Privilege.Select]);
        row = row with { Account = row.Account with { Grants = [grant] } };

        var preview = await service.BulkCreateAsync(new([row]));
        Assert.False(preview.Applied);
        Assert.Equal(Added, Assert.Single(preview.Results).Status);
        Assert.Empty(store.Current!.Accounts);
        Assert.True((await service.BulkCreateAsync(new([row], false))).Applied);
        var retry = await service.BulkCreateAsync(new([row], false));
        Assert.Equal(Unchanged, Assert.Single(retry.Results).Status);
        var saved = Assert.Single(store.Current!.Accounts);
        Assert.NotEqual(grant.Id, Assert.Single(saved.Grants).Id);

        var changed = row with { Account = row.Account with { Grants = [grant with { Database = "orders" }] } };
        var blocked = await service.BulkCreateAsync(new([changed], false, true));
        Assert.False(blocked.Applied);
        Assert.Equal(Blocked, Assert.Single(blocked.Results).Status);
        Assert.Equal("Orders", Assert.Single(Assert.Single(store.Current.Accounts).Grants).Database);
    }

    [Fact]
    public async Task BulkCreate_BlocksWholeBatchForInvalidRowsOrTargetsRemovedAfterPreview()
    {
        var app = BulkApp();
        var store = NewStore(apps: [app]);
        var service = CreateService(store);
        var row = BulkRow(app.Id);
        foreach (var rows in new BulkAccountRow[][]
        {
            [], [row, null!], [row, row], [row, BulkRow(app.Id, "")],
            [row, BulkRow(Guid.NewGuid())], [row, new(Guid.NewGuid(), row.Account with { TagIds = [Guid.NewGuid()] })],
            [row, new(Guid.NewGuid(), row.Account with { SecretBinding = new(SecretBindingKind.PlainReference, null, null) })],
            Enumerable.Range(0, 101).Select(i => BulkRow(app.Id, $"user{i}")).ToArray()
        })
        {
            var response = await service.BulkCreateAsync(new(rows, false));
            Assert.False(response.Applied);
            Assert.Contains(response.Results, r => r.Status == Blocked);
            Assert.Empty(store.Current!.Accounts);
        }

        await service.BulkCreateAsync(new([row]));
        await store.UpdateAsync(s => s with { Applications = [] });
        Assert.False((await service.BulkCreateAsync(new([row], false))).Applied);
        Assert.Empty(store.Current!.Accounts);
    }

    [Fact]
    public async Task BulkCreate_UsesEditorIdentityRulesAndRequiresExplicitSkip()
    {
        var db = new DataStore(Guid.NewGuid(), "Demo", null, "MongoDB", Guid.NewGuid(), null, null, [], default, default);
        var store = NewStore(ds: [db]);
        var service = CreateService(store);
        var account = BulkRow(db.Id).Account with
        {
            TargetKind = TargetKind.DataStore,
            Parameters = new() { ["authSource"] = "app" }
        };
        Assert.True((await service.CreateAccountAsync(account)).IsSuccess);
        BulkAccountRow[] rows =
        [
            new(Guid.NewGuid(), account),
            new(Guid.NewGuid(), account with { Parameters = new() { ["authSource"] = "reporting" } }),
            new(Guid.NewGuid(), account with { UserName = "Reader" }),
            new(Guid.NewGuid(), account with { UserName = "Reader" }),
            new(Guid.NewGuid(), account with { AuthKind = AuthKind.ApiKey }),
            new(Guid.NewGuid(), account with { AuthKind = AuthKind.ManagedIdentity, UserName = null })
        ];
        Assert.False((await service.BulkCreateAsync(new(rows, false))).Applied);
        Assert.Single(store.Current!.Accounts);
        var response = await service.BulkCreateAsync(new(rows, false, true));
        Assert.True(response.Applied);
        Assert.Equal([Skipped, Added, Added, Skipped, Added, Added], response.Results.Select(r => r.Status));
        Assert.Equal(5, store.Current.Accounts.Count);
    }

    [Theory]
    [InlineData("SQL Server", false)]
    [InlineData("Other", true)]
    public async Task BulkCreateAndGrants_EnforceWholeDatabaseSqlScope(string kind, bool linked)
    {
        var db = new DataStore(Guid.NewGuid(), "Demo", null, kind, Guid.NewGuid(), null, null, [], default, default);
        var integration = new SqlIntegration(Guid.NewGuid(), "SQL", db.Id, "Server=test;", null, SqlPermissions.Read, default, default);
        var store = NewStore(ds: [db], sqlIntegrations: linked ? [integration] : []);
        var service = CreateService(store);
        var row = BulkRow(db.Id);
        var account = row.Account with { TargetKind = TargetKind.DataStore };
        var saved = (await service.CreateAccountAsync(account)).Value!;

        foreach (var grant in new Grant[] { new(Guid.Empty, "Orders", "billing", [Privilege.Select]), new(Guid.Empty, "", null, [Privilege.Select]) })
        {
            var invalid = row with { Account = account with { UserName = "writer", Grants = [grant] } };
            Assert.Equal(Blocked, Assert.Single((await service.BulkCreateAsync(new([invalid]))).Results).Status);
            Assert.False((await service.BulkCreateAsync(new([invalid], false))).Applied);
            Assert.False((await service.BulkGrantsAsync(Assign(saved, grant))).Applied);
        }
        Assert.Empty(Assert.Single(store.Current!.Accounts).Grants);
    }

    [Fact]
    public async Task BulkGrants_PreviewShowsOnlyNewPrivilegesAndApplyPreservesGrantsAndIsRetryable()
    {
        var app = BulkApp();
        var store = NewStore(apps: [app]);
        var service = CreateService(store);
        var original = new Grant(Guid.NewGuid(), "Orders", "dbo", [Privilege.Select]);
        var account = (await service.CreateAccountAsync(BulkRow(app.Id).Account with { Grants = [original] })).Value!;
        var command = Assign(account,
            new(Guid.Empty, "Orders", "dbo", [Privilege.Select, Privilege.Insert]),
            new(Guid.Empty, "orders", "dbo", [Privilege.Execute]));
        var preview = await service.BulkGrantsAsync(command with { Preview = true });
        Assert.False(preview.Applied);
        var result = Assert.Single(preview.Results);
        Assert.Equal(AddedAndExtended, result.Status);
        Assert.Equal([Privilege.Insert], result.Additions![0].Privileges);
        Assert.Equal([Privilege.Execute], result.Additions[1].Privileges);
        Assert.Equal([Privilege.Select], Assert.Single(Assert.Single(store.Current!.Accounts).Grants).Privileges);

        Assert.True((await service.BulkGrantsAsync(command)).Applied);
        var saved = Assert.Single(store.Current!.Accounts);
        Assert.Equal(2, saved.Grants.Count);
        Assert.Equal(original.Id, saved.Grants[0].Id);
        Assert.True(saved.Grants[0].Privileges.SetEquals([Privilege.Select, Privilege.Insert]));
        Assert.Equal(Unchanged, Assert.Single((await service.BulkGrantsAsync(command)).Results).Status);
        Assert.Equal(saved.UpdatedAt, Assert.Single(store.Current.Accounts).UpdatedAt);
    }

    [Fact]
    public async Task BulkGrants_InvalidOrChangedSelectionPreventsPartialWrites()
    {
        var a = BulkApp();
        var b = BulkApp();
        var store = NewStore(apps: [a, b]);
        var service = CreateService(store);
        var first = (await service.CreateAccountAsync(BulkRow(a.Id).Account)).Value!;
        var second = (await service.CreateAccountAsync(BulkRow(a.Id, "other").Account)).Value!;
        var grant = new Grant(Guid.Empty, "Orders", null, [Privilege.Select]);
        var one = Assign(first, grant);
        var both = one with { Accounts = [.. one.Accounts, new(second.Id, second.UpdatedAt)] };
        Assert.All((await service.BulkGrantsAsync(both with { Preview = true })).Results, r => Assert.Equal(Added, r.Status));

        foreach (var invalid in new[]
        {
            one with { Grants = [grant, grant with { Schema = "" }] },
            one with { Grants = [grant with { Privileges = [(Privilege)999] }] },
            one with { Accounts = [.. one.Accounts, new(Guid.NewGuid(), default)] },
            one with { Accounts = [.. one.Accounts, new(second.Id, second.UpdatedAt.AddSeconds(-1))] }
        })
            Assert.False((await service.BulkGrantsAsync(invalid)).Applied);
        await store.UpdateAsync(s => s with { Accounts = [first, second with { TargetId = b.Id }] });
        Assert.False((await service.BulkGrantsAsync(both)).Applied);
        Assert.False((await service.BulkGrantsAsync(Assign(second, grant))).Applied);
        Assert.All(store.Current!.Accounts, account => Assert.Empty(account.Grants));
    }

    [Fact]
    public async Task BulkClone_RechecksTheSavedSourceAndCompatibleTargets()
    {
        var original = new DataStore(Guid.NewGuid(), "Demo", null, "SQL Server", Guid.NewGuid(), null, null, [], default, default);
        var other = original with { Id = Guid.NewGuid(), EnvironmentId = Guid.NewGuid() };
        var store = NewStore(ds: [original, other]);
        var service = CreateService(store);
        var account = BulkRow(original.Id).Account with { TargetKind = TargetKind.DataStore };
        var source = (await service.CreateAccountAsync(account)).Value!;
        var command = new BulkCreateAccounts([new(Guid.NewGuid(), account with { TargetId = other.Id })],
            CloneSource: new(source.Id, source.UpdatedAt));
        Assert.Equal(Added, Assert.Single((await service.BulkCreateAsync(command)).Results).Status);

        await store.UpdateAsync(s => s with { Accounts = [source with { UpdatedAt = source.UpdatedAt.AddSeconds(1) }] });
        Assert.False((await service.BulkCreateAsync(command with { Preview = false })).Applied);
        await store.UpdateAsync(s => s with { Accounts = [source], DataStores = [original, other with { Kind = "MongoDB" }] });
        Assert.False((await service.BulkCreateAsync(command with { Preview = false })).Applied);
        Assert.Single(store.Current!.Accounts);
    }

    [Fact]
    public async Task BulkGrants_CombinesExistingPrivilegesWithoutTouchingLegacySqlScopes()
    {
        var db = new DataStore(Guid.NewGuid(), "Demo", null, "SQL", Guid.NewGuid(), null, null, [], default, default);
        var legacy = new Grant(Guid.NewGuid(), "Sales", "billing", [Privilege.Select]);
        var first = new Grant(Guid.NewGuid(), "Sales", null, [Privilege.Insert]);
        var second = new Grant(Guid.NewGuid(), "Sales", null, [Privilege.Update]);
        var account = new Account(Guid.NewGuid(), db.Id, TargetKind.DataStore, AuthKind.UserPassword,
            new(SecretBindingKind.None, null, null), "reader", null, [legacy, first, second], [], default, default);
        var store = NewStore(ds: [db], accounts: [account]);
        var result = await CreateService(store).BulkGrantsAsync(Assign(account, new Grant(Guid.Empty, "Sales", null,
            [Privilege.Update, Privilege.Select, Privilege.Insert])));
        var addition = Assert.Single(Assert.Single(result.Results).Additions!);
        Assert.Equal([Privilege.Select], addition.Privileges);
        var grants = Assert.Single(store.Current!.Accounts).Grants;
        Assert.Equal(legacy, grants[0]);
        Assert.Equal(second, grants[2]);
        Assert.Equal(first.Id, grants[1].Id);
        Assert.True(grants[1].Privileges.SetEquals([Privilege.Insert, Privilege.Select]));
    }

    [Fact]
    public async Task BulkChanges_AuditOnlyCommittedChangesWithoutSecrets()
    {
        var app = BulkApp();
        var store = NewStore(apps: [app]);
        var audit = new FakeAuditService();
        var service = new AccountService(store, new SqlPermissionsInspector(Mock.Of<IAccountSqlInspector>()), audit, Mock.Of<ICurrentUser>());
        var row = BulkRow(app.Id);
        row = row with { Account = row.Account with { SecretBinding = new(SecretBindingKind.PlainReference, "sensitive-reference", null) } };
        await service.BulkCreateAsync(new([row]));
        await service.BulkCreateAsync(new([row, BulkRow(Guid.NewGuid())], false));
        Assert.Empty(audit.Logs);
        await service.BulkCreateAsync(new([row], false));
        await service.BulkCreateAsync(new([row, BulkRow(app.Id)], false, true));

        var command = Assign(Assert.Single(store.Current!.Accounts), new Grant(Guid.Empty, "db", null, [Privilege.Select]));
        await service.BulkGrantsAsync(command with { Preview = true });
        await service.BulkGrantsAsync(command);
        await service.BulkGrantsAsync(command);
        Assert.Equal([AuditAction.AccountCreated, AuditAction.AccountUpdated], audit.Logs.Select(l => l.Action));
        Assert.All(audit.Logs, log => Assert.DoesNotContain("sensitive-reference", log.ChangeDetails));
    }
}
