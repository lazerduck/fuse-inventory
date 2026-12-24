<template>
  <InventorySearch v-if="rows.length > 8" v-model="filter" label="Find by account or target"
    placeholder="Find by account or target" />
  <div class="review-list">
    <p v-if="!visible.length" class="q-pa-md q-ma-none">No matches. Clear the search to see all accounts.</p>
    <article v-for="row in visible" :key="row.id" class="review-item" :class="{ issue: issue(row) }">
      <div class="identity">
        <div class="text-weight-medium">{{ accountLabel(row.account) }}</div>
        <div class="fuse-text-muted">{{ grantsOnly ? authLabel(row.account.authKind) : row.target.label }}</div>
      </div>

      <div class="details">
        <template v-if="grantsOnly">
          <div v-for="grant in row.result.additions" :key="grant.database + '/' + grant.schema">
            {{ saved ? 'Added' : 'Add' }} {{ grant.privileges?.join(', ') }} on
            <strong>{{ grant.database }}{{ grant.schema ? '.' + grant.schema : '' }}</strong>
          </div>
          <span v-if="row.result.status === Status.Unchanged" class="fuse-text-muted">Already has all requested privileges</span>
        </template>
        <template v-else>
          <div>{{ authLabel(row.account.authKind) }}</div>
          <div v-if="row.account.secretBinding?.kind !== SecretBindingKind.None" class="reference">
            <q-icon name="key" size="16px" />
            {{ secretLabel(row.account.secretBinding, providers) }}
          </div>
          <div v-else-if="cloning" class="fuse-text-muted">No secret reference</div>
          <div v-if="row.account.tagIds?.length">Tags · {{ row.account.tagIds.map(id => tags[id] ?? 'Unavailable tag').join(', ') }}</div>
          <div v-for="(grant, i) in row.account.grants" :key="i">
            <strong>{{ grant.database || 'All databases' }}{{ grant.schema ? '.' + grant.schema : '' }}</strong>
            · {{ grant.privileges?.join(', ') }}
          </div>
        </template>
      </div>

      <div class="actions">
        <span class="status" :class="issue(row) ? 'problem' : isChange(row) ? 'change' : 'unchanged'">
          {{ statusLabel(row) }}
        </span>
        <q-btn v-if="!saved && omitted.has(row.id)" flat dense no-caps color="primary" label="Restore"
          :aria-label="'Restore ' + accountLabel(row.account) + ' on ' + row.target.label" @click="emit('restore', row.id)" />
        <q-btn v-else-if="!saved && !grantsOnly && row.result.status !== Status.Unchanged"
          flat dense no-caps color="primary" label="Edit" :aria-label="'Edit ' + accountLabel(row.account) + ' on ' + row.target.label"
          @click="emit('edit', row)" />
      </div>
      <div v-if="row.result.error && issue(row)" class="reason text-negative">{{ row.result.error }}</div>
    </article>
  </div>
</template>

<script setup lang="ts">
import InventorySearch from '../inventory/InventorySearch.vue'
import { matchesSearch, searchTerms } from '../../utils/inventorySearch'
import { computed, ref } from 'vue'
import { BulkAccountStatus as Status, SecretBindingKind } from 'api/client'
import { accountLabel, authLabel, secretLabel, type ReviewRow } from './bulkAccounts'
const props = defineProps<{
  rows: ReviewRow[]
  saved: boolean
  grantsOnly: boolean
  cloning: boolean
  skipDuplicates: boolean
  omitted: Set<string>
  tags: Record<string, string>
  providers: { id?: string, name?: string }[]
}>()
const emit = defineEmits<{ edit: [row: ReviewRow], restore: [id: string] }>()
const filter = ref('')
const visible = computed(() => {
  const terms = searchTerms(filter.value)
  return props.rows.filter(r => matchesSearch(terms, [accountLabel(r.account), r.target.label]))
    .sort((a, b) => priority(b) - priority(a))
})

defineExpose({ visibleCount: computed(() => visible.value.length), showAll: () => { filter.value = '' } })

function priority(row: ReviewRow) {
  if (props.rows.length <= 8) return 0
  return row.result.status === Status.Blocked ? 2 : row.result.status === Status.Duplicate ? 1 : 0
}
function issue(row: ReviewRow) {
  return row.result.status === Status.Blocked || (row.result.status === Status.Duplicate && !props.skipDuplicates)
}
function isChange(row: ReviewRow) {
  if (props.omitted.has(row.id)) return false
  return row.result.status === Status.Added || row.result.status === Status.Extended || row.result.status === Status.AddedAndExtended
}
function statusLabel(row: ReviewRow) {
  if (props.omitted.has(row.id)) return 'Skipped'
  switch (row.result.status) {
    case Status.Blocked: return 'Needs attention'
    case Status.Duplicate: return props.skipDuplicates ? 'Skipped' : 'Duplicate'
    case Status.Skipped: return 'Skipped'
    case Status.Unchanged: return 'No change'
    default: return props.grantsOnly ? (props.saved ? 'Updated' : 'Add grants') : (props.saved ? 'Created' : 'New')
  }
}
</script>

<style scoped>
.review-list { border: 1px solid var(--fuse-panel-border); border-radius: 10px; overflow: hidden; }
.review-item { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1.15fr) minmax(104px, auto); column-gap: 16px; padding: 14px 16px; align-items: center; }
.review-item + .review-item { border-top: 1px solid var(--fuse-panel-border); }
.review-item.issue { background: var(--fuse-status-error-bg); }
.identity, .details { min-width: 0; }
.fuse-text-muted, .details { font-size: 13px; }
.details > div + div { margin-top: 3px; }
.reference { color: var(--fuse-text-muted); }
.actions { display: flex; gap: 12px; align-items: center; justify-content: flex-end; }
.status { border-radius: 6px; font-size: 12px; line-height: 20px; font-weight: 600; padding: 2px 9px; }
.status.change { color: var(--q-positive); background: var(--fuse-status-in-sync-bg); }
.status.problem { color: var(--q-negative); background: var(--fuse-status-error-bg); }
.status.unchanged { color: var(--fuse-text-muted); background: var(--fuse-panel-bg); }
.reason { grid-column: 1 / -1; margin-top: 6px; }
@media (max-width: 600px) {
  .review-item { grid-template-columns: 1fr auto; gap: 4px; padding: 10px 12px; align-items: start; }
  .details { grid-column: 1 / -1; }
  .actions { grid-column: 2; grid-row: 1; gap: 6px; flex-wrap: wrap; }
  .reason { margin-top: 2px; }
}
</style>
