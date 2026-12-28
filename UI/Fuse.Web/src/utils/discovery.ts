import { DiscoveryMatch, ResourceType, type DiscoveryCandidate, type DiscoveryReport, type RelationshipResource, type ReviewSource } from 'api/client'
import { providerNames } from '../components/integrations/reviewDisplay'

const { New, Documented, Linked, SelectOwner, Conflict, Unobserved } = DiscoveryMatch

export const matchDetails = {
  [New]:        { label: 'New', icon: 'add_circle_outline', help: 'No matching record at this destination.' },
  [Documented]: { label: 'Documented', icon: 'link', help: 'An existing record matches. Review before attaching evidence.' },
  [Linked]:     { label: 'Linked', icon: 'check_circle_outline', help: 'The observed identity matches a saved source.' },
  [SelectOwner]:{ label: 'Needs owner', icon: 'person_search', help: 'Choose the instance that owns this client.' },
  [Conflict]:   { label: 'Conflict', icon: 'report_problem', help: 'Check the existing records before importing.' },
  [Unobserved]: { label: 'Not observed', icon: 'visibility_off', help: 'Previously imported, absent from this result.' }
}

export const filters = [
  { label: 'All items', matches: [New, Documented, Linked, SelectOwner, Conflict, Unobserved] },
  { label: 'To review', matches: [New, Documented, SelectOwner] },
  { label: 'Linked', matches: [Linked] },
  { label: 'Check manually', matches: [Conflict, Unobserved] }
]

export function canInspect(source: ReviewSource, can: (permission: string) => boolean) {
  const key = source.provider
  if (!key || !source.id || !can(key + 'integrations:read')) return false
  if (key === 'rabbitmq' || key === 'servicebus') return can('messagebrokers:read')
  if (!can('accounts:read')) return false
  if (key === 'keycloak') return can('application:read')
  return ['mongodb', 'postgresql', 'redis'].includes(key) && can('datastores:read')
}

export function sourceName(source: ReviewSource) {
  return [source.name, providerNames[source.provider ?? '']].filter(Boolean).join(' · ')
}

export interface ScanResult {
  source: ReviewSource
  report?: DiscoveryReport
  error?: string
}
export interface DiscoveryRow {
  source: ReviewSource
  candidate: DiscoveryCandidate
  match: DiscoveryMatch
  key: string
  focus?: string
  search: string
}

export function inventoryKey(source: ReviewSource, kind?: string, id?: string) {
  if (!id) return
  return kind === 'queue' ? 'channel-' + source.targetId + '-' + id : 'account-' + id
}

export function discoveryRows(results: ScanResult[]) {
  const rows: DiscoveryRow[] = []
  for (const { source, report } of results) {
    if (report?.coverage === 'unavailable' || report?.coverage === 'denied') continue
    for (const candidate of report?.candidates ?? []) {
      const { item, match, inventoryId } = candidate
      if (!item || !match || !matchDetails[match]) continue
      rows.push({
        source, candidate, match,
        key: JSON.stringify([source.provider, source.id, item.kind, item.scope, item.name, item.nativeId, inventoryId]),
        focus: inventoryKey(source, item.kind, inventoryId),
        search: [item.name, item.scope, item.kind, sourceName(source), matchDetails[match].label].join(' ').toLowerCase()
      })
    }
  }
  return rows
}

export function canImport(row: DiscoveryRow, can: (permission: string) => boolean) {
  if (row.match === Conflict || row.match === Unobserved) return false
  if (row.match === Linked)
    return row.candidate.item?.kind !== 'client' && can('application:read') && can('application:instance:update')
  if (row.candidate.item?.kind === 'queue') return can('messagebrokers:update')
  if (row.match === SelectOwner) return can('accounts:create') || can('accounts:update')
  return can(row.match === Documented ? 'accounts:update' : 'accounts:create')
}

export function instanceOptions(resources: RelationshipResource[] = []) {
  const options = resources.filter(i => i.kind === ResourceType.Instance && i.id).map(i => ({
    value: i.id!, label: [i.name, i.environmentName, i.version].filter(Boolean).join(' · ')
  }))
  const counts = new Map<string, number>()
  for (const { label } of options) counts.set(label, (counts.get(label) ?? 0) + 1)
  for (const option of options)
    if (counts.get(option.label)! > 1) option.label += ' · ' + option.value.slice(0, 8)
  return options.sort((a, b) => a.label.localeCompare(b.label))
}
