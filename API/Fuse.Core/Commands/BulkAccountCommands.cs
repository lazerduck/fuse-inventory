using Fuse.Core.Models;

namespace Fuse.Core.Commands;

public record BulkAccountRow(Guid Id, CreateAccount Account);
public record BulkAccountVersion(Guid Id, DateTime UpdatedAt);
public record BulkCreateAccounts(
    IReadOnlyList<BulkAccountRow> Rows,
    bool Preview = true,
    bool SkipExisting = false,
    BulkAccountVersion? CloneSource = null);

public record BulkAssignGrants(
    Guid TargetId,
    TargetKind TargetKind,
    IReadOnlyList<BulkAccountVersion> Accounts,
    IReadOnlyList<Grant> Grants,
    bool Preview = true);

public record BulkGrantAddition(string Database, string? Schema, IReadOnlyList<Privilege> Privileges);
public enum BulkAccountStatus { Added, Extended, AddedAndExtended, Unchanged, Duplicate, Skipped, Blocked }

public record BulkAccountResult(
    Guid Id,
    BulkAccountStatus Status,
    string? Error = null,
    IReadOnlyList<BulkGrantAddition>? Additions = null);
public record BulkAccountResponse(bool Applied, IReadOnlyList<BulkAccountResult> Results);
