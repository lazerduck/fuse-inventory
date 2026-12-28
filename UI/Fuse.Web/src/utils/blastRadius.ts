import { DependencySeverity, RelationshipType, ResourceType, type IRelationshipMap } from 'api/client'
import { dependencyKey } from './dependencyIntent'

// Keep existing kind=Application deep links pointing at an instance.
export type ResourceKind = 'Application' | 'DataStore' | 'External' | 'MessageBroker' | 'Platform' |
  'Account' | 'Identity' | 'Queue' | 'Topic' | 'Subscription' | 'SecretProvider'
export function impactKind(kind: ResourceType): ResourceKind | undefined {
  if (kind === ResourceType.Instance) return 'Application'
  if ([ResourceType.DataStore, ResourceType.External, ResourceType.MessageBroker, ResourceType.Platform,
    ResourceType.Account, ResourceType.Identity, ResourceType.Queue, ResourceType.Topic, ResourceType.Subscription, ResourceType.SecretProvider].includes(kind))
    return kind as ResourceKind
}

const propagating = new Set([RelationshipType.HostedOn, RelationshipType.DependsOn, RelationshipType.UsesChannel,
  RelationshipType.ConsumesVia, RelationshipType.AuthenticatesAs, RelationshipType.UsesVault, RelationshipType.ConfiguredBy])
interface Route { key: string; path: string[]; strength: number }
interface Affected {
  instanceId: string; appId: string; appName: string; envName: string; reasons: string[]
  impact: 'Degraded' | 'Unavailable' | 'At risk'
}

/**
 * Follow operational links in reverse. An assignment alone does not imply use.
 * Retain the shortest path at each increasing severity, plus direct reasons. A
 * later full-impact path can upgrade an earlier partial path through a diamond.
 */
export function calculateBlastRadius(origin: string, map: IRelationshipMap) {
  const resources = new Map((map.resources ?? []).map(node => [node.key, node]))
  const links = map.links ?? []
  const dependencies = new Map(links.filter(l => l.dependencyId && l.dependency).map(l => [dependencyKey(l), l.dependency]))
  const incoming = new Map<string, { source: string; strength: number }[]>()
  for (const link of links) {
    if (!link.source || !link.target || !link.type || !propagating.has(link.type)) continue
    const edges = incoming.get(link.target) ?? []
    const optional = dependencies.get(dependencyKey(link))?.severity === DependencySeverity.Partial
    // A vault outage may only matter on restart or on the next credential fetch.
    const uncertain = link.type === RelationshipType.UsesVault || link.type === RelationshipType.ConfiguredBy
    edges.push({ source: link.source, strength: uncertain ? 1 : optional ? 2 : 3 })
    incoming.set(link.target, edges)
  }
  function label(key: string) {
    const node = resources.get(key)
    return [node?.name ?? key, node?.environmentName].filter(Boolean).join(' — ')
  }
  const queue: Route[] = [{ key: origin, path: [origin], strength: 3 }]
  const reached = new Map<string, { strength: number; direct: boolean; reasons: Set<string> }>()
  for (let i = 0; i < queue.length; i++) {
    const current = queue[i]!
    for (const { source, strength } of incoming.get(current.key) ?? []) {
      if (current.path.includes(source) || !resources.has(source)) continue
      const next = Math.min(current.strength, strength)
      const info = reached.get(source) ?? { strength: 0, direct: false, reasons: new Set<string>() }
      info.direct ||= current.key === origin
      const path = [source, ...current.path]
      info.reasons.add(path.map(label).join(' → '))
      reached.set(source, info)
      if (next <= info.strength) continue
      info.strength = next
      queue.push({ key: source, path, strength: next })
    }
  }
  const directlyAffected: Affected[] = []
  const indirectlyAffected: Affected[] = []
  for (const [key, info] of reached) {
    const node = resources.get(key)
    if (node?.kind !== ResourceType.Instance || !node.id || !node.parentId) continue
    const group = info.direct ? directlyAffected : indirectlyAffected
    group.push({ instanceId: node.id, appId: node.parentId, appName: node.name || node.id,
      envName: node.environmentName ?? '—', reasons: [...info.reasons],
      impact: info.strength === 3 ? 'Unavailable' : info.strength === 2 ? 'Degraded' : 'At risk' })
  }
  for (const group of [directlyAffected, indirectlyAffected]) group.sort((a, b) => a.appName.localeCompare(b.appName))
  return { failedResourceName: label(origin), directlyAffected, indirectlyAffected, total: directlyAffected.length + indirectlyAffected.length }
}
