import { DependencyInteraction, TargetKind, type IApplicationInstanceDependency, type IInventoryRelationship, type IMessageBroker } from 'api/client'

// A dependency is addressed within its source instance. Older snapshots may
// reuse an ID in another application.
export const dependencyKey = (link: IInventoryRelationship) => link.source + '/' + link.dependencyId

export const interactionLabels: Record<DependencyInteraction, string> = {
  DependsOn: 'Depends on', Calls: 'Calls', Reads: 'Reads from', Writes: 'Writes to',
  ReadsAndWrites: 'Reads and writes', Publishes: 'Publishes to', Consumes: 'Consumes from'
}

export function interactionsFor(kind: TargetKind) {
  const modes = kind === TargetKind.MessageBroker ? [DependencyInteraction.Publishes, DependencyInteraction.Consumes]
    : kind === TargetKind.DataStore ? [DependencyInteraction.Reads, DependencyInteraction.Writes, DependencyInteraction.ReadsAndWrites]
    : [DependencyInteraction.Calls]
  return [DependencyInteraction.DependsOn, ...modes].map(value => ({ value, label: interactionLabels[value] }))
}

export function dependencyIntent(dep?: IApplicationInstanceDependency | null) {
  return {
    interaction: dep?.interaction ?? DependencyInteraction.DependsOn,
    channelId: dep?.channelId,
    subscription: dep?.subscription,
    purpose: dep?.purpose
  }
}
export type DependencyIntent = ReturnType<typeof dependencyIntent>

export function channelLabel(dep: IApplicationInstanceDependency, broker?: IMessageBroker) {
  if (!dep.channelId) return ''
  const queue = broker?.queues?.find(q => q.id === dep.channelId)
  const topic = broker?.topics?.find(t => t.id === dep.channelId)
  return queue ? 'Queue · ' + queue.name : topic ? ['Topic', topic.name, dep.subscription].filter(Boolean).join(' · ') : 'Channel unavailable'
}
