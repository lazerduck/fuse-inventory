namespace Fuse.Core.Models;

/// <summary>
/// Represents a versioned snapshot of an entity at a specific point in time
/// </summary>
public record EntityVersion
{
    /// <summary>
    /// Unique identifier for this version entry
    /// </summary>
    public Guid Id { get; init; }
    
    /// <summary>
    /// The ID of the entity that was versioned
    /// </summary>
    public Guid EntityId { get; init; }
    
    /// <summary>
    /// The type of entity
    /// </summary>
    public EntityType EntityType { get; init; }
    
    /// <summary>
    /// Sequential version number for this entity (1, 2, 3, etc.)
    /// </summary>
    public int Version { get; init; }
    
    /// <summary>
    /// JSON snapshot of the entity state at this version
    /// Null indicates the entity was deleted
    /// </summary>
    public string? EntitySnapshot { get; init; }

    // An existing application's first tracked change has no earlier history entry.
    public string? InitialApplicationSnapshot { get; init; }

    // Preserve the older application field for stored histories and change comparisons.
    public string? InitialSnapshot { get; init; }
    public bool? IsCreation { get; init; }

    internal bool TryGetUndoSnapshot(EntityVersion? previous, out string? snapshot)
    {
        // A retention boundary or an upgrade can leave an edit without a predecessor.
        // Only undoing a known creation is allowed to remove a record.
        snapshot = previous is null
            ? InitialApplicationSnapshot ?? InitialSnapshot
            : previous.Version == Version - 1 ? previous.EntitySnapshot : null;
        if (snapshot is not null)
            return true;

        // Older versions use explicit Created actions, except for ambiguous
        // actions such as SqlIntegrationDriftResolved. Those must fail closed.
        return EntitySnapshot is not null &&
            (IsCreation ?? Action.ToString().EndsWith("Created", StringComparison.Ordinal));
    }
    
    /// <summary>
    /// Timestamp when this version was created
    /// </summary>
    public DateTime Timestamp { get; init; }
    
    /// <summary>
    /// The audit action that created this version
    /// </summary>
    public AuditAction Action { get; init; }
    
    /// <summary>
    /// The username who made this change
    /// </summary>
    public string UserName { get; init; } = "Anonymous";
    
    /// <summary>
    /// The ID of the user who made this change (null if anonymous)
    /// </summary>
    public Guid? UserId { get; init; }
    
    /// <summary>
    /// Optional description of what changed
    /// </summary>
    public string? ChangeDescription { get; init; }
    
    public EntityVersion()
    {
    }
    
    public EntityVersion(
        Guid id,
        Guid entityId,
        EntityType entityType,
        int version,
        string? entitySnapshot,
        DateTime timestamp,
        AuditAction action,
        string userName,
        Guid? userId,
        string? changeDescription)
    {
        Id = id;
        EntityId = entityId;
        EntityType = entityType;
        Version = version;
        EntitySnapshot = entitySnapshot;
        Timestamp = timestamp;
        Action = action;
        UserName = userName;
        UserId = userId;
        ChangeDescription = changeDescription;
    }
}
