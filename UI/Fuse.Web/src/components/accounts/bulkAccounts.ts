import {
  AuthKind, CreateAccount, Grant, SecretBindingKind, type Account,
  type BulkAccountResult, type IAccount, type ISecretBinding, type Privilege
} from 'api/client'
import type { AccountTarget } from '../../composables/useAccountTargets'

export type Mode = 'create' | 'clone' | 'grants'
export interface DraftRow {
  id: string
  target: AccountTarget
  account: CreateAccount
  updatedAt?: Date
}
export interface ReviewRow extends DraftRow {
  result: BulkAccountResult
}

const authentication: Record<AuthKind, string> = {
  UserPassword: 'Username and password', ApiKey: 'API key', BearerToken: 'Bearer token',
  OAuthClient: 'OAuth client', ManagedIdentity: 'Managed identity', Certificate: 'Certificate',
  None: 'None', Other: 'Other'
}
export const authLabel = (kind?: AuthKind) => kind ? authentication[kind] : '—'
export const authOptions = Object.values(AuthKind).map(value => ({ value, label: authLabel(value) }))

export function accountLabel(account: IAccount) {
  const source = account.parameters?.authSource
  const name = account.userName || authLabel(account.authKind)
  return source ? name + ' (' + source + ')' : name
}

export function secretLabel(binding: ISecretBinding | undefined, providers: { id?: string, name?: string }[]) {
  if (binding?.kind === SecretBindingKind.PlainReference) return binding.plainReference
  if (binding?.kind !== SecretBindingKind.AzureKeyVault) return ''
  const vault = binding.azureKeyVault
  const name = providers.find(p => p.id === vault?.providerId)?.name ?? vault?.providerId
  return [name, vault?.secretName, vault?.version].filter(Boolean).join(' / ')
}

export function countLabel(n: number, noun: string) {
  return n + ' ' + noun + (n === 1 ? '' : 's')
}

export interface GrantFields {
  databases: string
  schema: string
  privileges: Privilege[]
}

export function requestedGrants(fields: GrantFields) {
  const names = new Set(fields.databases.split(/\r?\n/).map(x => x.trim()).filter(Boolean))
  return [...names].map(database => new Grant({
    database, schema: fields.schema.trim() || undefined, privileges: [...fields.privileges]
  }))
}

export function parseNames(text: string) {
  const entries: { userName: string, reference?: string }[] = []
  for (const [index, line] of text.split(/\r?\n/).entries()) {
    if (!line.trim()) continue
    const cells = line.split('\t').map(x => x.trim())
    if (!cells[0]) return { entries, error: 'Enter a username on line ' + (index + 1) + '.' }
    if (cells.length > 2) return { entries, error: 'Line ' + (index + 1) + ' has extra columns. Paste only usernames and optional secret references.' }
    entries.push({ userName: cells[0], reference: cells[1] || undefined })
  }
  return { entries, error: '' }
}

export function copyAccount(source: Account, reuse: boolean) {
  return CreateAccount.fromJS({
    userName: source.userName, authKind: source.authKind, tagIds: source.tagIds ?? [],
    parameters: source.parameters,
    secretBinding: reuse ? source.secretBinding : { kind: SecretBindingKind.None },
    grants: (source.grants ?? []).map(({ database, schema, privileges }) => ({ database, schema, privileges }))
  })
}
