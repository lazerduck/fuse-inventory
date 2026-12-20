import { computed, reactive, ref, shallowRef } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import {
  ApiException, BulkAccountRow, BulkAccountStatus as Status, BulkAssignGrants,
  BulkCreateAccounts, BulkAccountVersion, type Account, type Grant
} from 'api/client'
import { useFuseClient } from './useFuseClient'
import type { DraftRow, ReviewRow } from '../components/accounts/bulkAccounts'

export function useBulkAccounts(canSubmit: () => boolean, source?: Account) {
  const client = useFuseClient()
  const cache = useQueryClient()
  const busy = ref(false)
  const error = ref('')
  const saved = ref(false)
  const skipDuplicates = ref(false)
  const review = shallowRef<ReviewRow[]>([])
  const omitted = reactive(new Set<string>())
  let reviewedGrants: Grant[] | undefined

  const duplicates = computed(() => review.value.filter(r => r.result.status === Status.Duplicate))
  const blocked = computed(() => review.value.some(r => r.result.status === Status.Blocked))
  const changes = computed(() => review.value.filter(r => !omitted.has(r.id) &&
    (r.result.status === Status.Added || r.result.status === Status.Extended || r.result.status === Status.AddedAndExtended)))
  const ready = computed(() => !blocked.value && (!duplicates.value.length || skipDuplicates.value)
    && changes.value.length > 0 && canSubmit() && !busy.value && !saved.value)

  async function request(rows: DraftRow[], grants: Grant[] | undefined, preview: boolean) {
    if (!canSubmit() || busy.value || !rows.length || saved.value) return false
    busy.value = true
    error.value = ''
    try {
      const target = rows[0]!.target
      const response = grants
        ? await client.accountBulkGrants(new BulkAssignGrants({
            preview, targetId: target.id, targetKind: target.kind, grants,
            accounts: rows.map(({ id, updatedAt }) => new BulkAccountVersion({ id, updatedAt }))
          }))
        : await client.accountBulkCreate(new BulkCreateAccounts({
            preview, skipExisting: false,
            cloneSource: source ? new BulkAccountVersion({ id: source.id, updatedAt: source.updatedAt }) : undefined,
            rows: rows.map(({ id, account }) => new BulkAccountRow({ id, account }))
          }))

      const results = new Map(response.results?.map(r => [r.id, r]))
      if (rows.some(r => !results.get(r.id)?.status)) {
        error.value = response.results?.[0]?.error || 'Could not verify all accounts. Review the list again.'
        return false
      }

      if (preview) {
        reviewedGrants = grants
        const skipped = new Map(duplicates.value.map(r => [r.id, JSON.stringify(r.account)]))
        review.value = rows.map(row => ({ ...row, result: results.get(row.id)! }))
        // Keep a skip decision only for duplicates the user already saw.
        skipDuplicates.value = skipDuplicates.value && duplicates.value.length > 0 && duplicates.value.every(r => skipped.get(r.id) === JSON.stringify(r.account))
      } else {
        review.value = review.value.map(r => ({ ...r, result: results.get(r.id) ?? r.result }))
        if (!response.applied) {
          skipDuplicates.value = false
          if (!blocked.value && !duplicates.value.length) error.value = 'Nothing was saved. Please review again.'
        } else {
          saved.value = true
          for (const key of ['accounts', 'account', 'account-sql-status', 'sql-permissions-overview']) {
            void cache.invalidateQueries({ queryKey: [key] })
          }
        }
      }
      return true
    } catch (e) {
      error.value = e instanceof ApiException && e.status === 403
        ? 'You no longer have permission to do this.'
        : preview ? 'Could not check these accounts. Your entries are still here. Try again.'
          : 'Could not confirm the save. You can retry these same changes safely.'
      return false
    } finally {
      busy.value = false
    }
  }

  // Submit exactly the previewed changes. An account marked duplicate must never turn into
  // a new account if someone removes the original between review and confirmation.
  function confirm() {
    if (ready.value) return request(changes.value, reviewedGrants, false)
  }
  function preview(rows: DraftRow[], grants?: Grant[]) {
    return request(rows, grants, true)
  }

  async function refreshAccounts() {
    busy.value = true
    try {
      await cache.refetchQueries({ queryKey: ['accounts'] }, { throwOnError: true })
      return true
    } catch {
      error.value = 'Could not refresh the account list. Try again.'
      return false
    } finally {
      busy.value = false
    }
  }

  return { busy, error, saved, review, duplicates, skipDuplicates, blocked, changes, ready, preview, confirm, omitted, refreshAccounts }
}
