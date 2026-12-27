using Fuse.Core.Models;

namespace Fuse.Core.Helpers;

internal static class DependencyRules
{
    public static string? Validate(ApplicationInstanceDependency dependency, MessageBroker? broker)
    {
        var valid = dependency.Interaction switch
        {
            DependencyInteraction.DependsOn => true,
            DependencyInteraction.Calls => dependency.TargetKind is TargetKind.Application or TargetKind.External,
            DependencyInteraction.Reads or DependencyInteraction.Writes or DependencyInteraction.ReadsAndWrites =>
                dependency.TargetKind == TargetKind.DataStore,
            DependencyInteraction.Publishes or DependencyInteraction.Consumes => dependency.TargetKind == TargetKind.MessageBroker,
            _ => false
        };
        if (!valid) return "Choose an interaction that matches the dependency target.";
        if (dependency.Purpose?.Length > 240) return "Purpose cannot exceed 240 characters.";
        if (!Enum.IsDefined(dependency.Severity) || !Enum.IsDefined(dependency.AuthKind))
            return "Choose a valid severity and authentication method.";
        if (dependency.ChannelId is not Guid channel)
            return dependency.Subscription is null ? null : "Choose a topic before selecting a subscription.";
        if (dependency.TargetKind != TargetKind.MessageBroker || broker is null || broker.Id != dependency.TargetId)
            return "Only a message broker dependency can specify a queue or topic.";
        var topic = broker.Topics?.FirstOrDefault(t => t.Id == channel);
        var queue = broker.Queues?.FirstOrDefault(q => q.Id == channel);
        if ((topic is null) == (queue is null)) return "Select a queue or topic on this broker.";
        if (dependency.Subscription is {} subscription &&
            (string.IsNullOrWhiteSpace(subscription) || dependency.Interaction != DependencyInteraction.Consumes ||
             topic?.Subscribers?.Contains(subscription, StringComparer.Ordinal) != true))
            return "Only a consumer can select a subscription listed on this topic.";
        return null;
    }
}
