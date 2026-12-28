import { ReviewSource, type RelationshipResource } from 'api/client'
import type { LinkRow } from './applicationLinks'
import { canInspect, sourceName } from './discovery'
import type { relationshipIndex } from './relationships'

type Index = ReturnType<typeof relationshipIndex>
export interface LinkScope {
  focus: RelationshipResource
  sources: ReviewSource[]
  includes: (row: LinkRow) => boolean
}

// The permission-filtered map is the only source of possible destinations here.
// Each comparison still has to pass the provider's live server-side checks.
export function linkScope(focus: RelationshipResource | undefined, index: Index, can: (key: string) => boolean): LinkScope | undefined {
  if (!focus?.key || !focus.id || !can('application:read') || !can('integrationreviews:read') || !can('integrationreviews:import')) return
  const neighbours = (key: string) => index.related.get(key) ?? []
  const apps = focus.kind === 'Instance' ? [focus] : focus.kind === 'Application'
    ? neighbours(focus.key).filter(r => r.incoming && r.link.type === 'InstanceOf').map(r => r.resource) : []
  const instances = new Set(apps.map(r => r.id))
  const environments = new Set(apps.map(r => r.environmentId).filter(Boolean))
  const accountTarget = focus.kind === 'Account'
    ? neighbours(focus.key).find(r => !r.incoming && r.link.type === 'AccountFor')?.resource : undefined
  const owner = focus.kind === 'Queue' ? 'mb-' + focus.parentId : accountTarget?.key ?? focus.key
  if (!instances.size && !['Account', 'Queue', 'DataStore', 'MessageBroker', 'Integration'].includes(focus.kind ?? '')) return

  const sources: ReviewSource[] = []
  for (const node of index.nodes.values()) {
    const { provider, id, key, name } = node
    if (!key || !id || node.kind !== 'Integration' || !['postgresql', 'rabbitmq', 'keycloak'].includes(provider ?? '')) continue
    const target = neighbours(key).find(r => !r.incoming && r.link.type === 'Inspects')?.resource
    const realm = provider === 'keycloak'
    if (!realm && !target) continue
    if (focus.kind === 'Integration') {
      if (key !== focus.key) continue
    } else if (instances.size) {
      // A hidden environment never authorises broadening a database or broker check.
      if (!realm && (!target?.environmentId || !environments.has(target.environmentId))) continue
    } else if (realm) {
      if (accountTarget?.kind !== 'Instance') continue
    } else if (target?.key !== owner || (focus.kind === 'Account' && provider !== 'postgresql')) continue
    const source = new ReviewSource({ id, name, provider, targetId: target?.id })
    if (canInspect(source, can)) sources.push(source)
  }
  if (!sources.length) return
  sources.sort((a, b) => sourceName(a).localeCompare(sourceName(b)))
  return {
    focus, sources,
    includes: ({ row, link }) => instances.size
      ? instances.has(link.instanceId) || (!!row.candidate.ownerInstanceId && instances.has(row.candidate.ownerInstanceId)) :
      focus.kind === 'Account' || focus.kind === 'Queue' ? row.focus === focus.key : true
  }
}
