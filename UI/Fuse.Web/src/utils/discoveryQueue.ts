import {
  DiscoveryDecision, DiscoveryMatch, LinkDisposition, SaveDiscoverySchedule,
  type DiscoveryConnection, type DiscoveryFinding, type DiscoveryScheduleView
} from 'api/client'
import { canReviewLink, linkReason, type LinkRow } from './applicationLinks'
import { canImport, inventoryKey, matchDetails, sourceName, type DiscoveryRow } from './discovery'

export const queueFilters = ['To review', 'Accepted', 'Dismissed', 'Earlier'] as const
export type QueueFilter = typeof queueFilters[number]

export function bucket(finding: DiscoveryFinding): QueueFilter {
  if (finding.decision === DiscoveryDecision.Pending) return finding.current ? 'To review' : 'Earlier'
  return finding.decision === DiscoveryDecision.Dismissed ? 'Dismissed' : 'Accepted'
}

export function pending(connection: DiscoveryConnection) {
  return connection.findings?.filter(f => bucket(f) === 'To review').length ?? 0
}

export interface QueueEntry {
  connection: DiscoveryConnection
  finding: DiscoveryFinding
  row: DiscoveryRow
  inference?: LinkRow
  evidence: string
  category: QueueFilter
  search: string
}

export function queueEntries(connections: DiscoveryConnection[]) {
  const entries: QueueEntry[] = []
  for (const connection of connections) {
    const source = connection.source
    if (!source) continue
    for (const finding of connection.findings ?? []) {
      const { candidate, link, id } = finding
      if (!id || !candidate?.item || !candidate.match || !finding.decision) continue
      const { item, match } = candidate
      const search = [item.name, item.scope, item.kind, sourceName(source), link?.application,
        link?.destination, matchDetails[match]?.label, finding.decision].join(' ').toLowerCase()
      const row: DiscoveryRow = {
        source, candidate, match, key: id, search,
        focus: inventoryKey(source, item.kind, candidate.inventoryId)
      }
      const inference = link && { key: id, link, row, checkedAt: finding.lastSeen }
      const evidence = inference ? linkReason(inference) : candidate.reason ?? matchDetails[match].help
      entries.push({ connection, finding, row, inference, evidence, category: bucket(finding), search })
    }
  }
  const date = (e: QueueEntry) => (e.finding.decidedAt ?? e.finding.lastSeen)?.getTime() ?? 0
  return entries.sort((a, b) => queueFilters.indexOf(a.category) - queueFilters.indexOf(b.category) || (a.category === 'To review'
    ? Number(!a.inference) - Number(!b.inference) : 0) || date(b) - date(a) || a.search.localeCompare(b.search))
}

export function canAccept(entry: QueueEntry, can: (permission: string) => boolean) {
  return entry.category === 'To review' && !entry.connection.schedule?.suspension &&
    (entry.inference ? canReviewLink(entry.inference, can) : canImport(entry.row, can))
}

export function linkAction(entry: QueueEntry) {
  switch (entry.row.source.provider) {
    case 'rabbitmq': return 'Consumes from'
    case 'keycloak': return entry.category === 'Accepted' ? 'Owns client' : 'May own client'
    default: return 'Connects as'
  }
}

export function reviewLabel(entry: QueueEntry) {
  const { finding, row, inference, connection } = entry
  switch (finding.decision) {
    case DiscoveryDecision.Accepted: return 'Accepted'
    case DiscoveryDecision.AutoAccepted: return 'Auto-accepted'
    case DiscoveryDecision.Resolved: return 'Already saved'
    case DiscoveryDecision.Dismissed: return 'Dismissed'
  }
  if (!finding.current) return 'Last seen earlier'
  if (connection.schedule?.suspension) return 'On hold'
  if (inference?.link.disposition === LinkDisposition.CheckExisting) return 'Check mapping'
  if (!inference) return matchDetails[row.match].label
  if (finding.ruleNote || finding.manualOnly) return 'Manual review'
  if (connection.schedule?.autoAcceptAfter && !connection.schedule.paused) {
    if ((finding.consecutive ?? 0) >= connection.schedule.autoAcceptAfter) return 'Awaiting verification'
    return (finding.consecutive ?? 0) + ' of ' + connection.schedule.autoAcceptAfter + ' checks'
  }
  return 'Inferred'
}

export function needsAttention(schedule?: DiscoveryScheduleView) {
  const run = schedule?.lastRun
  return !!schedule?.suspension || !!(run && (run.truncated || run.coverage !== 'complete' ||
    (run.activityCoverage && run.activityCoverage !== 'visible')))
}

export function scheduleLabel(minutes?: number) {
  if (!minutes) return 'Manual only'
  if (minutes === 1440) return 'Daily'
  if (minutes === 10080) return 'Weekly'
  if (minutes === 60) return 'Hourly'
  if (minutes % 60 === 0) return 'Every ' + (minutes / 60) + ' hours'
  return 'Every ' + minutes + ' minutes'
}

export function scheduleDraft(connection: DiscoveryConnection) {
  const { source, schedule } = connection
  return new SaveDiscoverySchedule({
    provider: source?.provider, integrationId: source?.id,
    intervalMinutes: schedule?.intervalMinutes ?? 1440,
    includeInventory: schedule?.includeInventory ?? !['postgresql', 'rabbitmq', 'keycloak'].includes(source?.provider ?? ''),
    paused: !!schedule?.paused, autoAcceptAfter: schedule?.autoAcceptAfter ?? 0,
    trustedIds: [...(schedule?.trustedIds ?? [])], expectedRevision: schedule?.revision
  })
}

export const checkMapping = (entry: QueueEntry) => entry.inference?.link.disposition === LinkDisposition.CheckExisting ||
  [DiscoveryMatch.Conflict, DiscoveryMatch.Unobserved].includes(entry.row.match)

export function formatWhen(date?: Date) {
  return date?.toLocaleString(undefined, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) ?? '—'
}
