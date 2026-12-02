using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace Fuse.MCP;

public sealed record ReportPage<T>(
    IReadOnlyList<T> Items, int Total, int Offset, int Limit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? NextOffset)
{
    internal static void ValidateBounds(int offset, int limit)
    {
        if (offset < 0) throw new McpException("offset must be zero or greater.");
        if (limit is < 1 or > 200) throw new McpException("limit must be between 1 and 200.");
    }

    internal static ReportPage<T> From(IEnumerable<T> orderedItems, int offset, int limit)
    {
        ValidateBounds(offset, limit);
        var matches = orderedItems.ToList();
        var items = matches.Skip(offset).Take(limit).ToList();
        var end = offset + items.Count;
        return new(items, matches.Count, offset, limit, end < matches.Count ? end : null);
    }

    internal ReportPage<TResult> Select<TResult>(Func<T, TResult> project) =>
        new(Items.Select(project).ToList(), Total, Offset, Limit, NextOffset);
}
