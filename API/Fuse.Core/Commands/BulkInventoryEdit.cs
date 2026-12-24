namespace Fuse.Core.Commands;

public enum InventoryEditTarget { Unspecified, Application, DataStore, Platform }
public enum InventoryEditAction { Unspecified, AddTag, RemoveTag, FillOwner }
public enum InventoryEditStatus { Ready, Updated, Unchanged, Stale, Missing }

public record InventoryEditRow(Guid Id, DateTime UpdatedAt, Guid? Revision = null);
public record BulkInventoryEdit(
    InventoryEditTarget Target,
    InventoryEditAction Action,
    IReadOnlyList<InventoryEditRow> Rows,
    bool Preview = true,
    Guid? TagId = null,
    string? TagName = null,
    string? Owner = null);

public record InventoryEditResult(Guid Id, InventoryEditStatus Status);
public record InventoryEditResponse(IReadOnlyList<InventoryEditResult> Results);
