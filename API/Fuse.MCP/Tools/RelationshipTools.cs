using System.ComponentModel;
using Fuse.Core.Areas.Relationships;
using Fuse.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Fuse.MCP;

public sealed record RelatedInventoryItem(InventoryRelationship Relationship, RelationshipResource Resource, string Direction);

[McpServerToolType]
public sealed class RelationshipTools(IFuseStore store, McpToolAuthorization authorization)
{
    [McpServerTool(Name = "inventory_relationships", ReadOnly = true, UseStructuredContent = true)]
    [Authorize(Policy = McpAuthorizationPolicies.RelationshipRead)]
    [Description("List direct incoming and outgoing relationships for one visible inventory record. " +
        "Use Instance for one deployment, Application for its parent. Follow resource kind and id to explore further. " +
        "Use parentId for a queue or topic scoped to a broker. Relationships are documented associations, not proof of live traffic.")]
    public async Task<ReportPage<RelatedInventoryItem>> Relationships(ResourceType kind, Guid id,
        Guid? parentId = null, int offset = 0, int limit = 50, CancellationToken ct = default)
    {
        ReportPage<RelatedInventoryItem>.ValidateBounds(offset, limit);
        var snapshot = await store.GetAsync(ct);
        var can = authorization.RequireAnyOnSnapshot(McpAuthorizationPolicies.RelationshipReadKeys, snapshot);
        var map = InventoryRelationships.Build(snapshot, can);
        var matches = map.Resources.Where(r => r.Kind == kind && r.Id == id && (parentId is null || parentId == r.ParentId)).ToArray();
        if (matches.Length != 1) throw new McpException("Select a unique visible inventory resource.");
        var key = matches[0].Key;
        var nodes = map.Resources.ToDictionary(r => r.Key);
        var entries = map.Links.Where(l => l.Source == key || l.Target == key)
            .Select(l => l.Source == key ? new RelatedInventoryItem(l, nodes[l.Target], "outgoing")
                : new RelatedInventoryItem(l, nodes[l.Source], "incoming"))
            .OrderBy(row => row.Resource.Key, StringComparer.Ordinal).ThenBy(row => row.Relationship.Type)
            .ThenBy(row => row.Relationship.DependencyId);
        return ReportPage<RelatedInventoryItem>.From(entries, offset, limit);
    }
}
