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
        "Set parentId to the broker ID for a queue, topic or subscription. For channel links check dependency.interaction " +
        "to distinguish publishing and consuming. These describe documented associations.")]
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
        // A focused queue or subscription page can omit the broker link. Carry
        // its permission-filtered interaction so each result stands on its own.
        var dependencies = map.Links.Where(l => l.Type == RelationshipType.DependsOn)
            .ToLookup(l => (l.Source, l.DependencyId), l => l.Dependency);
        var entries = map.Links.Where(l => l.Source == key || l.Target == key)
            .Select(l => l.Type is RelationshipType.UsesChannel or RelationshipType.ConsumesVia
                ? l with { Dependency = dependencies[(l.Source, l.DependencyId)].FirstOrDefault() }
                : l)
            .Select(l => l.Source == key ? new RelatedInventoryItem(l, nodes[l.Target], "outgoing")
                : new RelatedInventoryItem(l, nodes[l.Source], "incoming"))
            .OrderBy(row => row.Resource.Key, StringComparer.Ordinal).ThenBy(row => row.Relationship.Type)
            .ThenBy(row => row.Relationship.DependencyId);
        return ReportPage<RelatedInventoryItem>.From(entries, offset, limit);
    }
}
