using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.Identity;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Areas.ServiceBusIntegration;
using Fuse.Core.Helpers;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

public sealed record CheckServiceBusAccess(Guid IdentityId, Guid IntegrationId, string Queue, string Role, bool QueueOnly = false);

public sealed partial class IntegrationReviewService
{
    public async Task<Result<InstanceAccessRow>> CheckDependencyAsync(Guid appId, Guid instanceId, Guid dependencyId,
        CheckServiceBusAccess command, Func<Snapshot, string, bool> can, CancellationToken ct)
    {
        bool CanCheck(Snapshot s) => can(s, ApplicationPermissions.ReadKey) && can(s, MessageBrokerPermissions.ReadKey)
            && can(s, IdentityPermissions.ReadKey) && can(s, ServiceBusIntegrationPermissions.ReadKey)
            && can(s, IntegrationReviewPermissions.ReadKey) && can(s, IntegrationReviewPermissions.RefreshKey);

        IEnumerable<InstanceAccessRow> Rows(Snapshot s)
        {
            var instance = s.Applications.FirstOrDefault(a => a.Id == appId)?.Instances.FirstOrDefault(i => i.Id == instanceId);
            if (instance is null) return [];
            var dependency = instance.Dependencies.FirstOrDefault(d => d.Id == dependencyId && d.IdentityId == command.IdentityId);
            if (dependency is null) return [];
            return InstanceAccess.Describe(s, instance with { Dependencies = [dependency] }, key => can(s, key)).Rows
                .Where(r => r.Provider == "servicebus" && r.PrincipalId == command.IdentityId);
        }

        var queue = command.Queue?.Trim() ?? "";
        var result = Result<ReviewDefinition>.Failure("Service Bus dependency not found.", ErrorType.NotFound);
        bool created = false;
        await store.UpdateAsync(s =>
        {
            if (!CanCheck(s))
            {
                result = Result<ReviewDefinition>.Failure("Checking access requires permission to refresh Service Bus reviews.", ErrorType.Unauthorized);
                return s;
            }
            var rows = Rows(s).ToArray();
            if (rows.Length == 0 || !s.ServiceBusIntegrations.Any(i => i.Id == command.IntegrationId && i.MessageBrokerId == rows[0].TargetId))
                return s;
            var input = new ReviewInput("servicebus", command.IntegrationId, "data-role", null, new()
            {
                ["identityId"] = command.IdentityId.ToString(), ["queue"] = queue, ["role"] = command.Role,
                ["assignmentScope"] = command.QueueOnly ? "Queue only" : "Queue or inherited"
            });
            var title = $"{command.Role} on {queue}";
            var save = new SaveReview(title.Length > 150 ? title[..150] : title, input, ApplicationInstanceIds: [instanceId]);
            if (Validate(s, save, null) is {} error)
            {
                result = Result<ReviewDefinition>.Failure(error);
                return s;
            }

            // Reuse the same visible expectation across retries, including reviews made in the full editor.
            var visible = rows.Select(r => r.ReviewId).ToHashSet();
            var existing = s.IntegrationReviews.FirstOrDefault(r => visible.Contains(r.Id) && r.Input.IntegrationId == command.IntegrationId
                && string.Equals(r.Input.Fields.GetValueOrDefault("queue")?.Trim().Replace('/', '~'), queue.Replace('/', '~'), StringComparison.OrdinalIgnoreCase)
                && r.Input.Fields.GetValueOrDefault("role") == command.Role
                && (r.Input.Fields.GetValueOrDefault("assignmentScope") == "Queue only") == command.QueueOnly);
            if (existing is not null)
            {
                result = Result<ReviewDefinition>.Success(existing);
                return s;
            }
            if (!can(s, IntegrationReviewPermissions.ManageKey))
            {
                result = Result<ReviewDefinition>.Failure("Creating a queue expectation requires permission to manage reviews.", ErrorType.Unauthorized);
                return s;
            }
            var review = BuildReview(s, save);
            created = true;
            result = Result<ReviewDefinition>.Success(review);
            return s with { IntegrationReviews = [..s.IntegrationReviews, review] };
        }, ct);
        if (!result.IsSuccess) return Result<InstanceAccessRow>.Failure(result.Error!, result.ErrorType!.Value);
        var selected = result.Value!;
        if (created) await Log(AuditAction.IntegrationReviewCreated, selected, ct);
        var refreshed = await RefreshAsync(selected.Id, ct, (s, review) => CanCheck(s) && review.Revision == selected.Revision
            && Rows(s).Any(r => r.ReviewId == selected.Id));
        if (!refreshed.IsSuccess) return Result<InstanceAccessRow>.Failure(refreshed.Error!, refreshed.ErrorType!.Value);
        var snapshot = await store.GetAsync(ct);
        var row = CanCheck(snapshot) ? Rows(snapshot).FirstOrDefault(r => r.ReviewId == selected.Id) : null;
        return row is null ? Result<InstanceAccessRow>.Failure(Missing, ErrorType.NotFound) : Result<InstanceAccessRow>.Success(row);
    }
}
