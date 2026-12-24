import { computed, ref, shallowReactive, watch } from 'vue'
import { uid } from 'quasar'
import {
  AuthKind, CreateAccount, SecretBindingKind, TargetKind, type Account, type CloneTarget
} from 'api/client'
import { useAccountTargets, type AccountTarget } from '../../composables/useAccountTargets'
import { useSqlIntegrations } from '../../composables/useSqlIntegrations'
import { useUnsavedChanges } from '../../composables/useUnsavedChanges'
import { copyAccount, parseNames, requestedGrants, type DraftRow, type GrantFields, type Mode } from './bulkAccounts'

export function useAccountBatchDraft(props: { mode: Mode, source?: Account, accounts?: Account[], initialAccounts?: Account[] }) {
  const { targets, lookup, resolveTargetName } = useAccountTargets()
  const integrations = useSqlIntegrations()
  const names = ref('')
  const auth = ref(AuthKind.UserPassword)
  const tagIds = ref<string[]>([])
  const reuse = ref(false)
  const destinations = ref<AccountTarget[]>([])
  const clones = ref<CloneTarget[]>([])
  const selected = ref<string[]>([])
  const fields = ref<GrantFields>({ databases: '', schema: '', privileges: [] })
  const custom = shallowReactive(new Map<string, CreateAccount>())
  const ids = new Map<string, string>()
  const grantsOnly = props.mode === 'grants'
  const source = props.source
  const withGrants = ref(grantsOnly)

  const draft = useUnsavedChanges(() => ({
    names: names.value, auth: auth.value, tagIds: tagIds.value, reuse: reuse.value,
    targets: destinations.value.map(t => t.id), clones: clones.value.map(t => t.id),
    selected: selected.value, fields: fields.value, withGrants: withGrants.value, custom: [...custom]
  }))
  // Turning reuse off must also remove inherited references from edited copies.
  watch(reuse, enabled => {
    if (enabled || !source?.secretBinding) return
    const original = JSON.stringify(source.secretBinding)
    for (const [id, copy] of custom) {
      if (JSON.stringify(copy.secretBinding) === original) {
        custom.set(id, CreateAccount.fromJS({ ...copy, secretBinding: { kind: SecretBindingKind.None } }))
      }
    }
  })
  const options = computed(() => {
    if (!grantsOnly) return targets.value
    const onTarget = new Map<string, AccountTarget>()
    for (const a of props.accounts ?? []) {
      if (!a.targetId || !a.targetKind) continue
      onTarget.set(a.targetId, lookup.value.get(a.targetId) ?? {
        id: a.targetId, kind: a.targetKind, label: resolveTargetName(a), description: 'Saved target'
      })
    }
    return [...onTarget.values()].sort((a, b) => a.label.localeCompare(b.label))
  })

  const chosen = computed(() => source ? clones.value.map(t => lookup.value.get(t.id!) ?? {
    id: t.id!, kind: source.targetKind!, label: t.label ?? t.id!, description: ''
  }) : destinations.value)
  const accountsOnTarget = computed(() => (props.accounts ?? []).filter(a =>
    a.targetId === chosen.value[0]?.id && a.targetKind === chosen.value[0]?.kind))
  const initial = props.initialAccounts
  if (grantsOnly && initial?.length) {
    const target = options.value.find(t => t.id === initial[0]?.targetId && t.kind === initial[0]?.targetKind)
    if (target) {
      destinations.value = [target]
      const available = new Set(accountsOnTarget.value.map(a => a.id))
      // Never silently substitute or narrow the selection if the list changed.
      if (initial.every(a => a.id && available.has(a.id))) selected.value = initial.map(a => a.id!)
      draft.markClean()
    }
  }
  watch(() => destinations.value[0]?.id, () => {
    if (grantsOnly) selected.value = []
  })

  function isSql(target: AccountTarget) {
    return target.kind === TargetKind.DataStore &&
      (['sql', 'sql server', 'sqlserver', 'mssql'].includes(target.storeKind?.trim().toLowerCase() ?? '') ||
        !!integrations.data.value?.some(i => i.dataStoreId === target.id))
  }
  const sql = computed(() => chosen.value.some(isSql))
  const parsed = computed(() => parseNames(names.value))
  const count = computed(() => grantsOnly ? selected.value.length :
    chosen.value.length * (source ? 1 : parsed.value.entries.length))
  const grants = computed(() => withGrants.value ? requestedGrants(fields.value) : [])
  watch(accountsOnTarget, current => {
    if (grantsOnly && selected.value.some(id => !current.some(a => a.id === id))) {
      selected.value = selected.value.filter(id => current.some(a => a.id === id))
    }
  })
  const issue = computed(() => {
    if (parsed.value.error) return parsed.value.error
    if (count.value > 100) return 'This would affect ' + count.value + ' accounts. Choose up to 100 at a time.'
    if (grants.value.length > 100) return 'Enter up to 100 databases at a time.'
    return ''
  })
  const grantReady = computed(() => !withGrants.value || (grants.value.length > 0 &&
    fields.value.privileges.length > 0 && !(sql.value && fields.value.schema)))
  const canContinue = computed(() => count.value > 0 && !issue.value)

  function buildRows(): DraftRow[] {
    if (grantsOnly) {
      return accountsOnTarget.value.filter(a => selected.value.includes(a.id!)).map(a => ({
        id: a.id!, target: chosen.value[0]!, updatedAt: a.updatedAt,
        account: new CreateAccount({ userName: a.userName, authKind: a.authKind, parameters: a.parameters })
      }))
    }
    const rows: DraftRow[] = []
    const occurrences = new Map<string, number>()
    for (const target of chosen.value) {
      for (const entry of source ? [{ userName: source.userName, reference: undefined }] : parsed.value.entries) {
        // Reordering the list or going Back must not move a customisation to another account.
        const key = JSON.stringify([target.id, entry.userName, entry.reference])
        const index = occurrences.get(key) ?? 0
        occurrences.set(key, index + 1)
        const rowKey = key + index
        const id = ids.get(rowKey) ?? uid()
        ids.set(rowKey, id)
        const account = custom.get(id) ?? (source ? copyAccount(source, reuse.value) : CreateAccount.fromJS({
          userName: entry.userName, authKind: auth.value, tagIds: tagIds.value, grants: grants.value,
          secretBinding: entry.reference
            ? { kind: SecretBindingKind.PlainReference, plainReference: entry.reference }
            : { kind: SecretBindingKind.None }
        }))
        account.targetId = target.id
        account.targetKind = target.kind
        rows.push({ id, target, account })
      }
    }
    return rows
  }

  return {
    names, parsed, auth, tagIds, reuse, destinations, clones, selected, fields, draft, custom,
    chosen, options, accountsOnTarget, isSql, sql, count, grants, withGrants, issue, grantReady, canContinue,
    buildRows, resolveTargetName
  }
}
