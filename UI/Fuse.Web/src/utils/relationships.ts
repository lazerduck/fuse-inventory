import { RelationshipType, ResourceType, type InventoryRelationship, type IRelationshipMap, type RelationshipResource } from 'api/client'
import type { RouteLocationRaw } from 'vue-router'
import { dependencyKey, interactionLabels } from './dependencyIntent'
import { impactKind } from './blastRadius'
import { providerNames } from '../components/integrations/reviewDisplay'
import { integrationProviders } from '../components/integrations/integrationProviders'

export const resourceStyle: Record<ResourceType, [string, string, string?]> = {
  Application: ['Application', 'apps', 'viewApp'],
  Instance: ['Application instance', 'layers', 'viewInstance'],
  DataStore: ['Data store', 'storage', 'viewDatastore'],
  External: ['External resource', 'language', 'viewExternal'],
  MessageBroker: ['Message broker', 'hub', 'viewMessageBroker'],
  Queue: ['Queue', 'inbox'], Topic: ['Topic', 'podcasts'], Subscription: ['Subscription', 'subscriptions'],
  Platform: ['Platform', 'dns', 'viewPlatform'],
  Account: ['Account', 'person', 'viewAccount'],
  Identity: ['Identity', 'badge', 'viewIdentity'],
  SecretProvider: ['Secret provider', 'key'],
  Position: ['Position', 'groups', 'viewPosition'],
  Risk: ['Risk', 'warning_amber', 'viewRisk'],
  Integration: ['Integration', 'cloud_sync'], Review: ['Review', 'fact_check']
}

const captions: Record<RelationshipType, [string, string]> = {
  DependsOn: ['Dependencies', 'Depends on'], UsesChannel: ['Dependencies', 'Uses'],
  SubscriptionOf: ['Infrastructure', 'Subscription on'], ConsumesVia: ['Dependencies', 'Consumes via'],
  HostedOn: ['Infrastructure', 'Runs on'], ChannelOf: ['Infrastructure', 'Belongs to'],
  InstanceOf: ['Infrastructure', 'Instance of'], ConfiguredBy: ['Infrastructure', 'Configured by'],
  AuthenticatesAs: ['Access', 'Authenticates as'], AccountFor: ['Access', 'Account for'],
  OwnsIdentity: ['Access', 'Owns'], AssignedTo: ['Access', 'Assigned to'], UsesVault: ['Access', 'Uses credentials from'],
  ResponsibleFor: ['Ownership', 'Responsible for'], Affects: ['Risks', 'Affects'],
  OwnsRisk: ['Ownership', 'Owns risk'], RiskApproverFor: ['Ownership', 'Approver for'],
  Inspects: ['Checks', 'Inspects'], Checks: ['Checks', 'Checks'], ImportedFrom: ['Checks', 'Imported from']
}

export function recordRoute(node: RelationshipResource, from?: string): RouteLocationRaw | undefined {
  if (!node.kind || !node.id) return
  const name = resourceStyle[node.kind][2]
  if (name) return { name, params: { id: node.id }, query: from ? { from } : {} }
  if (node.kind === ResourceType.Queue || node.kind === ResourceType.Topic || node.kind === ResourceType.Subscription)
    return { name: 'viewMessageBroker', params: { id: node.parentId }, query: from ? { from } : {} }
  if (node.kind === ResourceType.Review) return { name: 'integrationReviews', query: { review: node.id } }
  if (node.kind === ResourceType.SecretProvider) return { name: 'secretProviders' }
  if (node.kind === ResourceType.Integration) {
    const provider = integrationProviders.find(p => p.key === node.provider)
    if (provider) return { name: provider.route, query: { connection: node.id, kind: provider.key } }
  }
}

export function impactRoute(node: RelationshipResource) {
  const kind = node.kind && impactKind(node.kind)
  if (kind) return { name: 'blastRadius', query: { kind, id: kind === 'Queue' || kind === 'Topic' || kind === 'Subscription' ? node.key : node.id } }
}

export interface RelatedRow {
  resource: RelationshipResource
  link: InventoryRelationship
  caption: string
  group: string
  description: string
  incoming: boolean
  discovery?: InventoryRelationship['discovery']
}

export function relationshipIndex(map?: IRelationshipMap) {
  const nodes = new Map((map?.resources ?? []).map(n => [n.key, n]))
  const clientOrigins = new Map((map?.links ?? [])
    .filter(l => l.type === RelationshipType.ImportedFrom && nodes.get(l.target)?.provider === 'keycloak')
    .map(l => [l.source, ['Keycloak client', l.detail].filter(Boolean).join(' · ')]))
  const dependencies = new Map((map?.links ?? []).filter(l => l.dependency && l.dependencyId).map(l => [dependencyKey(l), l]))
  const subscriptions = new Set((map?.links ?? []).filter(l => l.type === RelationshipType.ConsumesVia && nodes.has(l.target))
    .map(dependencyKey))
  const related = new Map<string, RelatedRow[]>()
  function append(key: string, row: RelatedRow) {
    const list = related.get(key) ?? []
    list.push(row)
    related.set(key, list)
  }
  for (const link of map?.links ?? []) {
    if (!link.source || !link.target || !link.type) continue
    const source = nodes.get(link.source)
    const target = nodes.get(link.target)
    if (!source?.kind || !target?.kind) continue
    const [group, verb] = captions[link.type]
    const dependency = dependencies.get(dependencyKey(link))
    const dep = dependency?.dependency
    const discovery = link.discovery ?? dependency?.discovery
    const via = link.type === RelationshipType.ConsumesVia
    const operational = link.type === RelationshipType.DependsOn || link.type === RelationshipType.UsesChannel || via
    const caption = operational && !via && dep?.interaction ? interactionLabels[dep.interaction] : verb
    const credential = dep?.accountId ? nodes.get('account-' + dep.accountId) : dep?.identityId ? nodes.get('identity-' + dep.identityId) : undefined
    const confirmation = dep?.discoveryConfirmedAt
      ? (discovery?.automatic ? 'Auto-accepted' : 'Confirmed via discovery') + ' · ' + dep.discoveryConfirmedAt.toLocaleDateString()
      : undefined
    const context = operational ? [via ? undefined : dep?.subscription, dep?.purpose, credential ? 'As ' + credential.name : undefined, dep?.severity === 'Partial' ? 'Partial impact' : undefined,
      link.resolvedFromApplication ? 'Matched by environment' : undefined,
      confirmation] : [link.type === RelationshipType.AccountFor ? clientOrigins.get(link.source) ?? link.detail : link.detail]
    const channel = dep?.channelId && nodes.get(`channel-${dep.targetId}-${dep.channelId}`)
    const description = link.type === RelationshipType.AuthenticatesAs && link.detail
      ? ['For ' + link.detail, confirmation].filter(Boolean).join(' · ') : context.filter(Boolean).join(' · ')
    // A scoped dependency appears once on each page. Show the channel on the instance
    // and its broker as context, and retain the direct incoming link on the broker.
    const summarized = (link.type === RelationshipType.DependsOn && channel) ||
      (link.type === RelationshipType.UsesChannel && subscriptions.has(dependencyKey(link)))
    if (!summarized) {
      append(link.source, { link, resource: target, group, caption, description, discovery, incoming: false })
    }
    if (source !== target) {
      const detail = link.type === RelationshipType.DependsOn && channel ? [channel.name, description].filter(Boolean).join(' · ') : description
      append(link.target, { link, resource: source, group, caption, description: detail, discovery, incoming: true })
    }
  }
  function context(node: RelationshipResource) {
    const topic = node.kind === 'Subscription' && node.key
      ? related.get(node.key)?.find(r => r.link.type === RelationshipType.SubscriptionOf)?.resource.name : undefined
    const broker = node.kind === 'Queue' || node.kind === 'Topic' || node.kind === 'Subscription' ? nodes.get('mb-' + node.parentId)?.name : undefined
    const accountTarget = node.kind === 'Account' && node.key ? related.get(node.key)?.find(r => r.link.type === RelationshipType.AccountFor)?.resource.name : undefined
    return [topic, broker, accountTarget, node.environmentName, providerNames[node.provider ?? ''] ?? node.provider, node.status].filter(Boolean).join(' · ')
  }
  return { nodes, related, context }
}

export interface OverviewGroup {
  label: string
  group: string
  icon: string
  items: RelationshipResource[]
}

// Keep this read model derived from visible links. Hidden neighbours must not influence
// either the displayed names or the counts in a record summary.
export function overviewGroups(rows: RelatedRow[]): OverviewGroup[] {
  const buckets = new Map<string, OverviewGroup>()
  const seen = new Set<string>()
  for (const row of rows) {
    const { resource, link, incoming, group } = row
    let label = group
    let icon = resourceStyle[resource.kind!][1]
    switch (link.type) {
      case RelationshipType.InstanceOf:
        if (!incoming) continue // The parent is already in the documentation breadcrumb.
        label = 'Instances'
        break
      case RelationshipType.DependsOn:
      case RelationshipType.UsesChannel:
      case RelationshipType.ConsumesVia:
        label = incoming ? 'Used by' : 'Depends on'
        icon = incoming ? 'south_east' : 'north_east'
        break
      case RelationshipType.HostedOn:
        label = incoming ? 'Hosts' : 'Runs on'
        icon = 'dns'
        break
      case RelationshipType.SubscriptionOf:
        label = incoming ? 'Subscriptions' : 'Topic'
        break
      case RelationshipType.ChannelOf:
        label = incoming ? 'Queues and topics' : 'Broker'
        break
      case RelationshipType.AccountFor:
        label = incoming ? 'Accounts' : 'Account for'
        break
      case RelationshipType.AuthenticatesAs:
        label = incoming ? 'Used by' : 'Access'
        icon = incoming ? 'south_east' : 'key'
        break
      case RelationshipType.OwnsIdentity:
        label = incoming ? 'Owned by' : 'Identities'
        break
      case RelationshipType.AssignedTo:
        label = incoming ? 'Assigned identities' : 'Assignments'
        break
      case RelationshipType.UsesVault:
        label = incoming ? 'Credentials for' : 'Secret provider'
        break
      case RelationshipType.ResponsibleFor:
        label = incoming ? 'Responsibility' : 'Responsible for'
        break
      case RelationshipType.OwnsRisk:
        label = incoming ? 'Risk owner' : 'Owned risks'
        break
      case RelationshipType.RiskApproverFor:
        label = incoming ? 'Risk approver' : 'Risks for approval'
        break
      case RelationshipType.Affects:
        label = incoming ? 'Risks' : 'Affects'
        break
      case RelationshipType.Inspects:
        label = incoming ? 'Connections' : 'Inspects'
        break
      case RelationshipType.ImportedFrom:
        label = incoming ? 'Imported items' : 'Imported from'
        break
    }
    const key = group + '/' + label
    const bucket = buckets.get(key) ?? { label, group, icon, items: [] as RelationshipResource[] }
    const identity = key + '/' + resource.key
    if (seen.has(identity)) continue
    seen.add(identity)
    bucket.items.push(resource)
    buckets.set(key, bucket)
  }
  const priority = ['Runs on', 'Hosts', 'Instances', 'Used by', 'Depends on', 'Access', 'Accounts', 'Responsibility', 'Checks']
  const rank = (bucket: OverviewGroup) => priority.indexOf(bucket.label) < 0 ? priority.length : priority.indexOf(bucket.label)
  return [...buckets.values()].sort((a, b) => rank(a) - rank(b))
}

export function overviewNames(group: OverviewGroup) {
  const counts = new Map<string | undefined, number>()
  for (const i of group.items) counts.set(i.name, (counts.get(i.name) ?? 0) + 1)
  // Surface changes ahead of healthy checks when a busy record has room for only two names.
  const items = group.items.every(i => i.kind === ResourceType.Review)
    ? [...group.items].sort((a, b) => Number(a.status === 'Matched') - Number(b.status === 'Matched'))
    : group.items
  return items.map(i => {
    const context = group.label === 'Instances' ? i.environmentName : undefined
    if (context) return context
    const name = counts.get(i.name) === 1 ? i.name :
      [i.name, i.environmentName || i.id?.slice(0, 8)].filter(Boolean).join(' · ')
    return i.kind === ResourceType.Review && i.status ? [i.status, name].filter(Boolean).join(' · ') : name
  })
}

export type RelationshipIndex = ReturnType<typeof relationshipIndex>

// Build both directions from the same visible, most specific links. A scoped
// publisher goes through its queue, never straight through the whole broker.
export function connectionPath(index: RelationshipIndex, start: string, end: string): RelatedRow[] {
  if (start === end || !index.nodes.has(start) || !index.nodes.has(end)) return []
  const adjacency = new Map<string, RelatedRow[]>()
  function add(key: string, row: RelatedRow) {
    const rows = adjacency.get(key) ?? []
    rows.push(row)
    adjacency.set(key, rows)
  }
  for (const [key, rows] of index.related) {
    const node = index.nodes.get(key)
    if (!node) continue
    for (const row of rows) {
      if (row.incoming || !row.resource.key) continue
      add(key, row)
      add(row.resource.key, { ...row, resource: node, incoming: true })
    }
  }

  const queue = [start]
  const previous = new Map<string, { from: string; row: RelatedRow }>()
  for (let i = 0; i < queue.length; i++) {
    const from = queue[i]!
    for (const row of adjacency.get(from) ?? []) {
      const key = row.resource.key!
      if (key === start || previous.has(key)) continue
      previous.set(key, { from, row })
      if (key === end) {
        const path: RelatedRow[] = []
        for (let step = previous.get(end); step; step = previous.get(step.from)) path.push(step.row)
        return path.reverse()
      }
      queue.push(key)
    }
  }
  return []
}
