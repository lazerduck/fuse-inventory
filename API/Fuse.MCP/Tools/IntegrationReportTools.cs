using System.ComponentModel;
using System.Text.Json.Serialization;
using Fuse.Core.Areas.Account;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Fuse.MCP;

public sealed record FindingVerification(DateTimeOffset CheckedAt, string Status, string Summary,
    IReadOnlyList<string> Details, IReadOnlyList<string> ObservedAccess);

public sealed record IntegrationFinding(
    Guid Id, string Name, string Provider, Guid IntegrationId, string? IntegrationName, string Kind,
    string Status, DateTimeOffset? CheckedAt, DateTimeOffset? LastVerifiedAt, string? Summary,
    IReadOnlyList<string> Details, IReadOnlyList<string> ObservedAccess,
    bool SourceAvailable, bool? ScopeMatches, IReadOnlyList<ReviewApplication> Applications,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FindingVerification? PreviousVerified);

[McpServerToolType]
public sealed class IntegrationReportTools(IFuseStore store, McpToolAuthorization authorization)
{
    [McpServerTool(Name = "inventory_list_integrations", ReadOnly = true, UseStructuredContent = true)]
    [Authorize(Policy = McpAuthorizationPolicies.IntegrationRead)]
    [Description("List configured integrations visible to the caller by name, provider and ID. Optionally filter by provider. Returns the filtered total and nextOffset. This reads the Fuse inventory without contacting providers.")]
    public async Task<ReportPage<ConfiguredIntegration>> ListIntegrations(string? provider = null, int offset = 0,
        int limit = 50, CancellationToken ct = default)
    {
        var snapshot = await store.GetAsync(ct);
        var can = authorization.RequireAnyOnSnapshot(McpAuthorizationPolicies.IntegrationReadKeys, snapshot);
        var integrations = ConfiguredIntegration.Visible(snapshot, can).Where(row => Matches(row.Provider, provider));
        return ReportPage<ConfiguredIntegration>.From(integrations, offset, limit);
    }

    [McpServerTool(Name = "inventory_list_findings", ReadOnly = true, UseStructuredContent = true)]
    [Authorize(Policy = IntegrationReviewPermissions.ReadKey)]
    [Description("List saved integration findings with the latest attempt's status, evidence and checkedAt, lastVerifiedAt, and visible related applications. Status is Matched, Drift, Unknown or Pending (never checked). When the latest attempt is Unknown, previousVerified contains the earlier conclusive evidence if available. scopeMatches describes whether saved evidence still belongs to the current connection and principal, when verifiable. Filter by provider, integration, status, account, application or instance. Returns the filtered total and nextOffset without running checks.")]
    public async Task<ReportPage<IntegrationFinding>> ListFindings(string? provider = null, Guid? integrationId = null,
        string? status = null, Guid? accountId = null, Guid? applicationId = null, Guid? instanceId = null,
        int offset = 0, int limit = 50, CancellationToken ct = default)
    {
        var snapshot = await store.GetAsync(ct);
        var can = authorization.RequireOnSnapshot(IntegrationReviewPermissions.ReadKey, snapshot);
        if (accountId.HasValue && !can(AccountPermissions.ReadKey))
            throw new McpException($"Filtering by account requires '{AccountPermissions.ReadKey}'.");
        var filterApplications = applicationId.HasValue || instanceId.HasValue;
        if (filterApplications && !can(ApplicationPermissions.ReadKey))
            throw new McpException($"Filtering by application or instance requires '{ApplicationPermissions.ReadKey}'.");
        if (status is not null && !new[] { "Pending", "Matched", "Drift", "Unknown" }.Contains(status, StringComparer.OrdinalIgnoreCase))
            throw new McpException("status must be Pending, Matched, Drift or Unknown.");

        var visible = snapshot.IntegrationReviews.Where(review =>
            ReviewView.CanRead(review.Input, can) && Matches(review.Input.Provider, provider)
            && (!integrationId.HasValue || review.Input.IntegrationId == integrationId)
            && (!accountId.HasValue || review.Input.AccountId == accountId)
            && Matches(Status(review), status));
        if (filterApplications)
            visible = visible.Where(review => ReviewSources.Applications(snapshot, review,
                applicationId: applicationId, instanceId: instanceId).Count > 0);
        var page = ReportPage<ReviewDefinition>.From(visible.OrderBy(review => review.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(review => review.Id), offset, limit);
        return page.Select(review => Describe(snapshot, review, can));
    }

    private static string Status(ReviewDefinition review) => review.LastAttempt?.Evidence.Status.ToString() ?? "Pending";
    private static bool Matches(string value, string? filter) => filter is null || value.Equals(filter, StringComparison.OrdinalIgnoreCase);

    private static IntegrationFinding Describe(Snapshot snapshot, ReviewDefinition review, Func<string, bool> can)
    {
        var input = review.Input;
        var source = ReviewSources.Find(snapshot, input);
        var attempt = review.LastAttempt;
        FindingVerification? previous = null;
        if (attempt?.Evidence.Status == ReviewStatus.Unknown && review.LastVerified is { } verified
            && verified.CheckedAt < attempt.CheckedAt && verified.Evidence.Status is ReviewStatus.Matched or ReviewStatus.Drift)
        {
            var evidence = verified.Evidence;
            previous = new(verified.CheckedAt, evidence.Status.ToString(), evidence.Summary, evidence.Details, evidence.ObservedAccess ?? []);
        }
        bool? scopeMatches = source is not null && attempt is not null && review.ScopeFingerprint is not null
            ? review.ScopeFingerprint == ReviewSources.Scope(snapshot, input) : null;
        return new(review.Id, review.Name, input.Provider, input.IntegrationId, source?.Name, input.Kind,
            Status(review), attempt?.CheckedAt, review.LastVerified?.CheckedAt, attempt?.Evidence.Summary,
            attempt?.Evidence.Details ?? [], attempt?.Evidence.ObservedAccess ?? [], source is not null, scopeMatches,
            ReviewView.VisibleApplications(snapshot, review, can), previous);
    }
}
