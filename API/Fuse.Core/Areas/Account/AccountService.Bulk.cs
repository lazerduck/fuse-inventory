using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Models;
using static Fuse.Core.Commands.BulkAccountStatus;

namespace Fuse.Core.Areas.Account;

public partial class AccountService
{
    private const int BatchLimit = 100;

    private sealed record BulkPlan(List<BulkAccountResult> Results, Dictionary<Guid, Models.Account> Changes)
    {
        public static BulkPlan Invalid(string message) => new([new(Guid.Empty, Blocked, message)], []);
        public bool CanApply => Results.All(r => r.Status is not (Blocked or Duplicate));
    }

    public Task<BulkAccountResponse> BulkCreateAsync(BulkCreateAccounts command) =>
        RunBulkAsync(command.Preview, AuditAction.AccountCreated, s => PlanCreation(s, command));

    public Task<BulkAccountResponse> BulkGrantsAsync(BulkAssignGrants command) =>
        RunBulkAsync(command.Preview, AuditAction.AccountUpdated, s => PlanGrants(s, command));

    private async Task<BulkAccountResponse> RunBulkAsync(bool preview, AuditAction action, Func<Snapshot, BulkPlan> plan)
    {
        if (preview) return new(false, plan(await _fuseStore.GetAsync()).Results);

        // Recheck the entire batch under the write lock. Never mutate the cached account or grant collections.
        BulkPlan batch = null!;
        await _fuseStore.UpdateAsync(snapshot =>
        {
            batch = plan(snapshot);
            if (!batch.CanApply || batch.Changes.Count == 0) return snapshot;
            var accounts = action == AuditAction.AccountCreated
                ? snapshot.Accounts.Concat(batch.Changes.Values)
                : snapshot.Accounts.Select(a => batch.Changes.GetValueOrDefault(a.Id, a));
            return snapshot with { Accounts = accounts.ToList() };
        });

        if (batch.CanApply)
            foreach (var account in batch.Changes.Values)
                await AuditAccountAsync(action, account);
        return new(batch.CanApply, batch.Results);
    }

    private static BulkPlan PlanCreation(Snapshot snapshot, BulkCreateAccounts command)
    {
        if (command.Rows is null || command.Rows.Count is < 1 or > BatchLimit)
            return BulkPlan.Invalid("Provide between 1 and 100 accounts.");
        if (command.Rows.Any(r => r is null || r.Id == Guid.Empty || r.Account is null) ||
            command.Rows.Select(r => r.Id).Distinct().Count() != command.Rows.Count)
            return BulkPlan.Invalid("Each account needs a unique row ID.");

        if (command.CloneSource is { } clone)
        {
            var source = snapshot.Accounts.FirstOrDefault(a => a.Id == clone.Id);
            if (source is null || !SameVersion(source, clone.UpdatedAt))
                return BulkPlan.Invalid("The original account changed. Reopen it before creating copies.");
            var targets = AccountCloneTargets(snapshot, source).Select(t => t.Id).ToHashSet();
            if (command.Rows.Any(r => r.Account.TargetKind != source.TargetKind || !targets.Contains(r.Account.TargetId)))
                return BulkPlan.Invalid("A selected environment is no longer compatible. Choose the environments again.");
        }

        var batch = new BulkPlan([], []);
        var accounts = snapshot.Accounts.ToList();
        var working = snapshot with { Accounts = accounts };
        foreach (var (id, account) in command.Rows)
        {
            var error = ValidateAccountCommand(snapshot, account.TargetId, account.TargetKind, account.AuthKind,
                account.SecretBinding, account.UserName, account.TagIds ?? []);
            if (error is not null)
            {
                batch.Results.Add(new(id, Blocked, error.Error));
                continue;
            }

            var grants = PrepareGrants(account.Grants, IsSqlTarget(snapshot, account.TargetId, account.TargetKind));
            if (!grants.IsSuccess)
            {
                batch.Results.Add(new(id, Blocked, grants.Error));
                continue;
            }

            // Keep the same ID on a retry, even when the first response was lost.
            var previous = snapshot.Accounts.FirstOrDefault(a => a.Id == id);
            if (previous is not null)
            {
                batch.Results.Add(SameRequest(previous, account) ? new(id, Unchanged)
                    : new(id, Blocked, "This account was already saved with different settings. Edit it from Accounts."));
                continue;
            }

            var duplicate = FindDuplicate(working, account.TargetId, account.TargetKind, account.AuthKind,
                account.UserName, account.Parameters);
            if (duplicate is not null)
            {
                var reason = batch.Changes.ContainsKey(duplicate.Id) ? "Repeated in this list." : "Already on this target.";
                batch.Results.Add(command.SkipExisting ? new(id, Skipped) : new(id, Duplicate, reason));
                continue;
            }

            var now = DateTime.UtcNow;
            var created = new Models.Account(id, account.TargetId, account.TargetKind, account.AuthKind,
                account.SecretBinding, account.UserName, account.Parameters, grants.Value!, account.TagIds ?? [], now, now);
            accounts.Add(created);
            batch.Changes.Add(id, created);
            batch.Results.Add(new(id, Added));
        }
        return batch;
    }

    private static BulkPlan PlanGrants(Snapshot snapshot, BulkAssignGrants command)
    {
        if (command.Accounts is null || command.Accounts.Count is < 1 or > BatchLimit ||
            command.Accounts.Any(a => a is null) || command.Accounts.Select(a => a.Id).Distinct().Count() != command.Accounts.Count)
            return BulkPlan.Invalid("Select 1 to 100 different accounts.");
        if (!TargetExists(snapshot, command.TargetId, command.TargetKind))
            return BulkPlan.Invalid("This target no longer exists. Select another target.");
        if (command.Grants is null || command.Grants.Count == 0 || command.Grants.Any(g => string.IsNullOrWhiteSpace(g?.Database)))
            return BulkPlan.Invalid("Enter a database for each grant.");

        var sql = IsSqlTarget(snapshot, command.TargetId, command.TargetKind);
        var requested = PrepareGrants(command.Grants, sql);
        if (!requested.IsSuccess) return BulkPlan.Invalid(requested.Error!);

        var batch = new BulkPlan([], []);
        foreach (var (id, updatedAt) in command.Accounts)
        {
            var account = snapshot.Accounts.FirstOrDefault(a => a.Id == id);
            if (account is null || account.TargetId != command.TargetId || account.TargetKind != command.TargetKind)
            {
                batch.Results.Add(new(id, Blocked, "This account is no longer on the selected target."));
                continue;
            }

            var grants = account.Grants.ToList();
            // Imported accounts can have more than one grant on the same database. Count
            // all their privileges, and keep legacy SQL scopes separate and untouched.
            var existing = grants.Where(g => !sql || SqlPermissionDiff.IsDatabaseScope(g.Database, g.Schema))
                .ToLookup(Scope);
            var additions = new List<BulkGrantAddition>();
            var added = false;
            var extended = false;
            foreach (var grant in requested.Value!)
            {
                var matching = existing[Scope(grant)];
                var missing = grant.Privileges.Except(matching.SelectMany(g => g.Privileges)).ToHashSet();
                if (missing.Count == 0) continue;
                additions.Add(new(grant.Database!, grant.Schema, missing.Order().ToList()));
                if (!matching.Any())
                {
                    grants.Add(grant with { Id = Guid.NewGuid(), Privileges = [.. missing] });
                    added = true;
                }
                else
                {
                    var index = grants.IndexOf(matching.First());
                    grants[index] = grants[index] with { Privileges = [.. grants[index].Privileges, .. missing] };
                    extended = true;
                }
            }

            if (!added && !extended)
            {
                batch.Results.Add(new(id, Unchanged));
                continue;
            }

            // A retry that already has all requested privileges is a no-op, even after the version changed.
            if (!SameVersion(account, updatedAt))
            {
                batch.Results.Add(new(id, Blocked, "This account changed. Refresh the list and review it again."));
                continue;
            }
            batch.Results.Add(new(id, added && extended ? AddedAndExtended : added ? Added : Extended, Additions: additions));
            batch.Changes.Add(id, account with { Grants = grants, UpdatedAt = DateTime.UtcNow });
        }
        return batch;
    }

    // JavaScript dates round-trip timestamps at millisecond precision.
    private static bool SameVersion(Models.Account account, DateTime updatedAt) =>
        account.UpdatedAt.Ticks / TimeSpan.TicksPerMillisecond == updatedAt.Ticks / TimeSpan.TicksPerMillisecond;

    private static Result<IReadOnlyList<Grant>> PrepareGrants(IReadOnlyList<Grant>? grants, bool sql)
    {
        if (grants is null || grants.Count > BatchLimit || grants.Any(g => g is null))
            return Result<IReadOnlyList<Grant>>.Failure("Provide at most 100 grants.", ErrorType.Validation);
        if (grants.Select(Scope).Distinct().Count() != grants.Count)
            return Result<IReadOnlyList<Grant>>.Failure("Combine duplicate grants for the same database and schema.", ErrorType.Validation);

        // Every created account, including a clone, owns new grant IDs.
        return ValidateAndNormalizeGrants(grants.Select(g => g with { Id = Guid.Empty }).ToList(), sql);
    }

    // Match the single-grant editor. Catalog identifiers can be case-sensitive.
    private static (string? Database, string? Schema) Scope(Grant g) =>
        (string.IsNullOrWhiteSpace(g.Database) ? null : g.Database, string.IsNullOrWhiteSpace(g.Schema) ? null : g.Schema);

    private static bool SameRequest(Models.Account saved, CreateAccount incoming) =>
        saved.TargetId == incoming.TargetId && saved.TargetKind == incoming.TargetKind &&
        saved.AuthKind == incoming.AuthKind && saved.UserName == incoming.UserName &&
        saved.SecretBinding == incoming.SecretBinding && saved.TagIds.SetEquals(incoming.TagIds ?? []) &&
        (saved.Parameters ?? []).OrderBy(p => p.Key, StringComparer.Ordinal)
            .SequenceEqual((incoming.Parameters ?? []).OrderBy(p => p.Key, StringComparer.Ordinal)) &&
        saved.Grants.Count == incoming.Grants.Count && incoming.Grants.All(grant =>
            saved.Grants.Any(g => Scope(g) == Scope(grant) && g.Privileges.SetEquals(grant.Privileges)));
}
