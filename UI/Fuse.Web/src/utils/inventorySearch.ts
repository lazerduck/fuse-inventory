import type { QTableProps } from 'quasar'
import type { TagInfo } from '../composables/useTags'

export function normalizeSearch(text: string): string {
  return text.normalize('NFKD').replace(/\p{M}/gu, '').toLowerCase()
}

export function searchTerms(query?: string | null) {
  return normalizeSearch(query ?? '').split(/\s+/).filter(Boolean)
}

export function matchesSearch(terms: string[], fields: unknown[]) {
  if (!terms.length) return true
  const text = normalizeSearch(fields.filter(value => typeof value === 'string' || typeof value === 'number').join(' '))
  return terms.every(term => text.includes(term))
}

// Only index display columns. Row objects can also contain secrets and internal identifiers.
export const filterInventory: NonNullable<QTableProps['filterMethod']> = (rows, query, cols, value) => {
  const terms = searchTerms(query)
  if (!terms.length) return rows
  const fields = cols.filter(col => col.name !== 'actions' && col.field !== 'id')
  return rows.filter(row => matchesSearch(terms, fields.map(col => value(col, row))))
}

export function tagNames(ids: string[] | undefined, tags: Record<string, TagInfo>) {
  return ids?.map(id => tags[id]?.name).filter(Boolean).join(' ') ?? ''
}
