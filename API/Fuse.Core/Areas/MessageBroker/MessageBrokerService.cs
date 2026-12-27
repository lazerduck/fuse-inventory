using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Areas.Tag;

namespace Fuse.Core.Areas.MessageBroker;

public class MessageBrokerService : IMessageBrokerService
{
    private readonly IFuseStore _fuseStore;
    private readonly ITagService _tagService;

    public MessageBrokerService(IFuseStore fuseStore, ITagService tagService)
    {
        _fuseStore = fuseStore;
        _tagService = tagService;
    }

    public async Task<IReadOnlyList<Models.MessageBroker>> GetMessageBrokersAsync()
        => (await _fuseStore.GetAsync()).MessageBrokers;

    public async Task<Models.MessageBroker?> GetMessageBrokerByIdAsync(Guid id)
        => (await _fuseStore.GetAsync()).MessageBrokers.FirstOrDefault(m => m.Id == id);

    public async Task<Result<Models.MessageBroker>> CreateMessageBrokerAsync(CreateMessageBroker command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<Models.MessageBroker>.Failure("Message broker name cannot be empty.", ErrorType.Validation);

        if (string.IsNullOrWhiteSpace(command.Kind))
            return Result<Models.MessageBroker>.Failure("Message broker kind cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<Models.MessageBroker>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        var now = DateTime.UtcNow;
        var broker = new Models.MessageBroker(
            Id: Guid.NewGuid(),
            Name: command.Name,
            Description: command.Description,
            Kind: command.Kind,
            EnvironmentId: command.EnvironmentId,
            ConnectionUri: command.ConnectionUri,
            TagIds: tagIds,
            CreatedAt: now,
            UpdatedAt: now,
            Queues: command.Queues?.Select(q => new BrokerQueue(Guid.NewGuid(), q.Name, q.Description)).ToList(),
            Topics: command.Topics?.Select(t => new BrokerTopic(Guid.NewGuid(), t.Name, t.Description, t.Subscribers ?? new List<string>())).ToList()
        );

        if (ValidateChannels(broker) is {} error)
            return Result<Models.MessageBroker>.Failure(error);

        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            if (!store.Environments.Any(e => e.Id == command.EnvironmentId))
                return Result<Models.MessageBroker>.Failure($"Environment with ID '{command.EnvironmentId}' not found.", ErrorType.Validation);

            if (store.MessageBrokers.Any(m => string.Equals(m.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<Models.MessageBroker>.Failure($"Message broker with name '{command.Name}' already exists.", ErrorType.Conflict);

            return Result<Models.MessageBroker>.Success(broker);
        }, (s, created) => s with { MessageBrokers = s.MessageBrokers.Append(created).ToList() });
    }

    public async Task<Result<Models.MessageBroker>> UpdateMessageBrokerAsync(UpdateMessageBroker command)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            return Result<Models.MessageBroker>.Failure("Message broker name cannot be empty.", ErrorType.Validation);

        if (string.IsNullOrWhiteSpace(command.Kind))
            return Result<Models.MessageBroker>.Failure("Message broker kind cannot be empty.", ErrorType.Validation);

        var tagIds = command.TagIds ?? new HashSet<Guid>();
        foreach (var tagId in tagIds)
        {
            if (await _tagService.GetTagByIdAsync(tagId) is null)
                return Result<Models.MessageBroker>.Failure($"Tag with ID '{tagId}' not found.", ErrorType.Validation);
        }

        return await _fuseStore.UpdateInventoryAsync(store =>
        {
            var existing = store.MessageBrokers.FirstOrDefault(m => m.Id == command.Id);
            if (existing is null)
                return Result<Models.MessageBroker>.Failure($"Message broker with ID '{command.Id}' not found.", ErrorType.NotFound);

            if (!store.Environments.Any(e => e.Id == command.EnvironmentId))
                return Result<Models.MessageBroker>.Failure($"Environment with ID '{command.EnvironmentId}' not found.", ErrorType.Validation);

            if (store.MessageBrokers.Any(m => m.Id != command.Id && string.Equals(m.Name, command.Name, StringComparison.OrdinalIgnoreCase)))
                return Result<Models.MessageBroker>.Failure($"Message broker with name '{command.Name}' already exists.", ErrorType.Conflict);

            if (!string.Equals(command.Kind, "Azure Service Bus", StringComparison.OrdinalIgnoreCase) && store.ServiceBusIntegrations.Any(i => i.MessageBrokerId == command.Id))
                return Result<Models.MessageBroker>.Failure("Remove the Service Bus integration before changing broker kind.", ErrorType.Conflict);

            if (!string.Equals(command.Kind, "RabbitMQ", StringComparison.OrdinalIgnoreCase) && store.RabbitMqIntegrations.Any(i => i.MessageBrokerId == command.Id))
                return Result<Models.MessageBroker>.Failure("Remove the RabbitMQ integration before changing broker kind.", ErrorType.Conflict);

            // Older clients omit IDs. Reuse exact names in that case, and never accept
            // an ID belonging to another broker or a different kind of channel.
            var queues = new List<BrokerQueue>();
            foreach (var q in command.Queues ?? [])
            {
                var old = existing.Queues?.FirstOrDefault(x => q.Id.HasValue ? x.Id == q.Id : x.Name == q.Name);
                if (q.Id.HasValue && old is null)
                    return Result<Models.MessageBroker>.Failure("The queue changed. Reload the broker before editing.", ErrorType.Conflict);
                if (old?.ImportedFrom is not null && old.Name != q.Name)
                    return Result<Models.MessageBroker>.Failure("An imported queue must keep its observed name.", ErrorType.Conflict);
                queues.Add(old is null ? new BrokerQueue(Guid.NewGuid(), q.Name, q.Description)
                    : old with { Name = q.Name, Description = q.Description });
            }
            var topics = new List<BrokerTopic>();
            foreach (var t in command.Topics ?? [])
            {
                var old = existing.Topics?.FirstOrDefault(x => t.Id.HasValue ? x.Id == t.Id : x.Name == t.Name);
                if (t.Id.HasValue && old is null)
                    return Result<Models.MessageBroker>.Failure("The topic changed. Reload the broker before editing.", ErrorType.Conflict);
                topics.Add(new(old?.Id ?? Guid.NewGuid(), t.Name, t.Description, t.Subscribers ?? []));
            }
            var updated = existing with
            {
                Name = command.Name,
                Description = command.Description,
                Kind = command.Kind,
                EnvironmentId = command.EnvironmentId,
                ConnectionUri = command.ConnectionUri,
                TagIds = tagIds,
                UpdatedAt = DateTime.UtcNow,
                Queues = command.Queues is null ? null : queues,
                Topics = command.Topics is null ? null : topics
            };
            if (ValidateChannels(updated) is {} problem)
                return Result<Models.MessageBroker>.Failure(problem);
            if (Dependencies(store, updated.Id).Any(d => d.ChannelId.HasValue && DependencyRules.Validate(d, updated) is not null))
                return Result<Models.MessageBroker>.Failure(
                    "A queue, topic or subscription is still in use. Update its application dependencies first.", ErrorType.Conflict);
            return Result<Models.MessageBroker>.Success(updated);
        }, (s, saved) => s with
        {
            MessageBrokers = s.MessageBrokers.Select(x => x.Id == saved.Id ? saved : x).ToList()
        });
    }

    private static string? ValidateChannels(Models.MessageBroker broker)
    {
        var queues = broker.Queues ?? [];
        var topics = broker.Topics ?? [];
        var ids = queues.Select(q => q.Id).Concat(topics.Select(t => t.Id));
        if (ids.Distinct().Count() != queues.Count + topics.Count)
            return "The same channel cannot appear more than once.";
        if (queues.Any(q => string.IsNullOrWhiteSpace(q.Name)) || topics.Any(t => string.IsNullOrWhiteSpace(t.Name)) ||
            queues.Select(q => q.Name).Distinct().Count() != queues.Count ||
            topics.Select(t => t.Name).Distinct().Count() != topics.Count)
            return "Give each queue a unique name and each topic a unique name.";
        return null;
    }

    private static IEnumerable<ApplicationInstanceDependency> Dependencies(Snapshot s, Guid brokerId) =>
        s.Applications.SelectMany(a => a.Instances).SelectMany(i => i.Dependencies)
            .Where(d => d.TargetKind == TargetKind.MessageBroker && d.TargetId == brokerId);

    public async Task<Result> DeleteMessageBrokerAsync(DeleteMessageBroker command)
    {
        var result = await _fuseStore.UpdateInventoryAsync(store =>
        {
            var broker = store.MessageBrokers.FirstOrDefault(m => m.Id == command.Id);
            if (broker is null)
                return Result<Models.MessageBroker>.Failure($"Message broker with ID '{command.Id}' not found.", ErrorType.NotFound);
            if (store.ServiceBusIntegrations.Any(i => i.MessageBrokerId == command.Id))
                return Result<Models.MessageBroker>.Failure("Remove the Service Bus integration before deleting this broker.", ErrorType.Conflict);
            if (store.RabbitMqIntegrations.Any(i => i.MessageBrokerId == command.Id))
                return Result<Models.MessageBroker>.Failure("Remove the RabbitMQ integration before deleting this broker.", ErrorType.Conflict);
            if (Dependencies(store, command.Id).Any() ||
                store.Accounts.Any(a => a.TargetKind == TargetKind.MessageBroker && a.TargetId == command.Id) ||
                store.Identities.SelectMany(i => i.Assignments).Any(a => a.TargetKind == TargetKind.MessageBroker && a.TargetId == command.Id))
                return Result<Models.MessageBroker>.Failure("Remove dependencies, accounts and identity assignments before deleting this broker.", ErrorType.Conflict);
            return Result<Models.MessageBroker>.Success(broker);
        }, (s, broker) => s with { MessageBrokers = s.MessageBrokers.Where(m => m.Id != broker.Id).ToArray() });
        return result.IsSuccess ? Result.Success() : Result.Failure(result.Error!, result.ErrorType!.Value);
    }
}
