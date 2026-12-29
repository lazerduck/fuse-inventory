import { LinkDisposition, type ApplicationLink, type ObservedItem, type ReviewSource } from 'api/client'
import { canImport, type DiscoveryRow, type ScanResult } from './discovery'

export interface LinkRow {
  key: string
  row: DiscoveryRow
  link: ApplicationLink
  checkedAt?: Date
}

const identity = (source: ReviewSource, item: ObservedItem) =>
  JSON.stringify([source.provider, source.id, item.kind, item.name, item.scope, item.nativeId])

export const dispositions = {
  [LinkDisposition.Suggested]: { label: 'Inferred', icon: 'auto_awesome', style: 'New', rank: 0 },
  [LinkDisposition.CheckExisting]: { label: 'Check mapping', icon: 'difference', style: 'Conflict', rank: 1 },
  [LinkDisposition.Documented]: { label: 'Documented', icon: 'check_circle_outline', style: 'Linked', rank: 2 }
}

export function applicationLinks(results: ScanResult[], rows: DiscoveryRow[]) {
  const candidates = new Map(rows.map(row => [identity(row.source, row.candidate.item!), row]))
  const links: LinkRow[] = []
  for (const { source, report } of results) {
    const data = report?.applicationLinks
    if (!data || !['visible', 'limited'].includes(data.coverage ?? '')) continue
    for (const link of data.matches ?? []) {
      if (!link.item || !link.instanceId || !link.disposition || !dispositions[link.disposition]) continue
      const row = candidates.get(identity(source, link.item))
      if (row) links.push({ key: row.key + link.instanceId, row, link, checkedAt: data.checkedAt })
    }
  }
  return links.sort((a, b) => dispositions[a.link.disposition!].rank - dispositions[b.link.disposition!].rank ||
    // Prioritise live activity over registration-only hints.
    Number(a.row.source.provider === 'keycloak') - Number(b.row.source.provider === 'keycloak') ||
    (a.link.application ?? '').localeCompare(b.link.application ?? ''))
}

export function canReviewLink({ row, link }: LinkRow, can: (permission: string) => boolean) {
  return link.disposition === LinkDisposition.Suggested && can('application:read') && canImport(row, can) &&
    (row.source.provider === 'keycloak' ? can('accounts:create') : can('application:instance:update'))
}

export function linkReason({ row, link }: LinkRow) {
  const app = link.application
  const name = link.item?.name
  const count = link.observations ?? 1
  switch (row.source.provider) {
    case 'postgresql':
      return count === 1
        ? `A PostgreSQL session used ${name}. Its application name matched ${app} in this database’s environment.`
        : `${count} PostgreSQL sessions used ${name}. Their application names matched ${app} in this database’s environment.`
    case 'rabbitmq':
      return count === 1
        ? `RabbitMQ reported an active consumer on ${name}. Its connection name matched ${app} in this broker’s environment.`
        : `RabbitMQ reported ${count} active consumers on ${name}. Their connection names matched ${app} in this broker’s environment.`
    case 'keycloak':
      return `The client ID ${name} matched ${app}. Only one deployment matched across all environments. A registration alone cannot confirm a sign-in.`
    default:
      return ''
  }
}
