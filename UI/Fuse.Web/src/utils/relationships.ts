import { RelationshipType, ResourceType, type InventoryRelationship, type IRelationshipMap, type RelationshipResource } from 'api/client'
import type { RouteLocationRaw } from 'vue-router'
import { interactionLabels } from './dependencyIntent'
import { impactKind } from './blastRadius'
import { providerNames } from '../components/integrations/reviewDisplay'
import { integrationProviders } from '../components/integrations/integrationProviders'

export const resourceStyle: Record<ResourceType, [string, string, string?]> = {
  Application: ['Application', 'apps', 'viewApp'],
  Instance: ['Application instance', 'layers', 'viewInstance'],
  DataStore: ['Data store', 'storage', 'viewDatastore'],
  External: ['External resource', 'language', 'viewExternal'],
  MessageBroker: ['Message broker', 'hub', 'viewMessageBroker'],
  Queue: ['Queue', 'inbox'], Topic: ['Topic', 'podcasts'],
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
  HostedOn: ['Infrastructure', 'Runs on'], ChannelOf: ['Infrastructure', 'Belongs to'],
  InstanceOf: ['Infrastructure', 'Instance of'], ConfiguredBy: ['Infrastructure', 'Configured by'],
  AuthenticatesAs: ['Access', 'Authenticates as'], AccountFor: ['Access', 'Account for'],
  OwnsIdentity: ['Access', 'Owns'], AssignedTo: ['Access', 'Assigned to'], UsesVault: ['Access', 'Uses credentials from'],
  ResponsibleFor: ['Ownership', 'Responsible for'], Affects: ['Risks', 'Affects'],
  Inspects: ['Checks', 'Inspects'], Checks: ['Checks', 'Checks'], ImportedFrom: ['Checks', 'Imported from']
}

export function recordRoute(node: RelationshipResource, from?: string): RouteLocationRaw | undefined {
  if (!node.kind || !node.id) return
  const name = resourceStyle[node.kind][2]
  if (name) return { name, params: { id: node.id }, query: from ? { from } : {} }
  if (node.kind === ResourceType.Queue || node.kind === ResourceType.Topic)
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
  if (kind) return { name: 'blastRadius', query: { kind, id: kind === 'Queue' || kind === 'Topic' ? node.key : node.id } }
}

export interface RelatedRow {
  resource: RelationshipResource
  link: InventoryRelationship
  caption: string
  group: string
  description: string
  incoming: boolean
}

export function relationshipIndex(map?: IRelationshipMap) {
  const nodes = new Map((map?.resources ?? []).map(n => [n.key, n]))
  const dependencies = new Map((map?.links ?? []).filter(l => l.dependency && l.dependencyId).map(l => [l.dependencyId, l.dependency]))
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
    const dep = dependencies.get(link.dependencyId)
    const operational = link.type === RelationshipType.DependsOn || link.type === RelationshipType.UsesChannel
    const caption = operational && dep?.interaction ? interactionLabels[dep.interaction] : verb
    const context = operational ? [dep?.subscription, dep?.purpose, dep?.severity === 'Partial' ? 'Partial impact' : undefined,
      link.resolvedFromApplication ? 'Matched by environment' : undefined] : [link.detail]
    const channel = dep?.channelId && nodes.get(`channel-${dep.targetId}-${dep.channelId}`)
    const description = link.type === RelationshipType.AuthenticatesAs ? '' : context.filter(Boolean).join(' · ')
    // A scoped dependency appears once on each page. Show the channel on the instance
    // and its broker as context, and retain the direct incoming link on the broker.
    if (link.type !== RelationshipType.DependsOn || !channel) {
      append(link.source, { link, resource: target, group, caption, description, incoming: false })
    }
    if (source !== target) {
      const detail = link.type === RelationshipType.DependsOn && channel ? [channel.name, description].filter(Boolean).join(' · ') : description
      append(link.target, { link, resource: source, group, caption, description: detail, incoming: true })
    }
  }
  function context(node: RelationshipResource) {
    const broker = node.kind === 'Queue' || node.kind === 'Topic' ? nodes.get('mb-' + node.parentId)?.name : undefined
    const accountTarget = node.kind === 'Account' && node.key ? related.get(node.key)?.find(r => r.link.type === RelationshipType.AccountFor)?.resource.name : undefined
    return [broker, accountTarget, node.environmentName, providerNames[node.provider ?? ''] ?? node.provider, node.status].filter(Boolean).join(' · ')
  }
  return { nodes, related, context }
}
