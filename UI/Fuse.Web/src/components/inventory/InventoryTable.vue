<template>
  <q-table ref="table" v-bind="$attrs" flat bordered row-key="id" :rows="rows" :columns="columns"
    :loading="loading" :selection="selectable && !loading ? 'multiple' : 'none'" v-model:selected="selected" hide-selected-banner
    :filter="filter" :filter-method="filterInventory" class="inventory-table">
    <template #top>
      <div class="list-tools">
        <div class="selection-bar">
          <span v-if="loading" role="status">Loading…</span>
          <span v-else role="status" class="text-weight-medium">
            {{ selected.length ? selected.length + ' selected' : matches.length + (matches.length === 1 ? ' record' : ' records') }}
          </span>
          <q-btn v-if="selectable && target" no-caps dense :flat="!selected.length" unelevated color="primary"
            label="Bulk edit" icon="edit_note" :disable="!selected.length || overLimit" @click="editing = true" />
          <q-btn v-if="selected.length && matches.length <= limit && matches.length > selected.length && matches.length > pageSize && pageSize > 0"
            no-caps flat dense color="primary" :label="'Select all ' + matches.length + ' matches'" @click="selected = [...matches]" />
          <q-btn v-if="selected.length" no-caps flat dense label="Clear selection" @click="selected = []" />
          <span v-if="overLimit" role="alert" class="text-negative">Select up to {{ limit }} records at a time.</span>
          <span v-else-if="selected.length && matches.length > limit" class="fuse-text-muted">Up to {{ limit }} at a time</span>
          <span v-else-if="notice" role="status" class="fuse-text-muted">{{ notice }}</span>
        </div>
        <InventorySearch v-model="filter" :label="'Search ' + noun" :placeholder="placeholder" />
      </div>
    </template>
    <template #header-selection="scope">
      <q-checkbox dense v-model="scope.selected" aria-label="Select this page">
        <span class="compact-label">Select this page</span>
        <q-tooltip>Select this page</q-tooltip>
      </q-checkbox>
    </template>
    <template #body-selection="scope">
      <q-checkbox dense v-model="scope.selected" :aria-label="'Select ' + rowLabel(scope.row)" />
    </template>
    <template #body-cell="cell">
      <q-td :props="cell" :data-label="cell.col.label" :class="{ 'empty-value': cell.value == null || cell.value === '' }">
        {{ cell.value == null || cell.value === '' ? '—' : cell.value }}
      </q-td>
    </template>
    <template v-for="(_, name) in $slots" #[name]="scope">
      <slot :name="name" v-bind="scope ?? {}" />
    </template>
  </q-table>
  <BulkEditDialog v-if="target && editing && selected.length" :target="target" :rows="selected" :noun="noun"
    :row-label="rowLabel" @close="closeEditor" />
</template>

<script setup lang="ts" generic="T extends InventoryRecord">
import { computed, ref, watch } from 'vue'
import type { QTable, QTableColumn } from 'quasar'
import type { InventoryEditTarget } from 'api/client'
import { filterInventory } from '../../utils/inventorySearch'
import InventorySearch from './InventorySearch.vue'
import BulkEditDialog, { type InventoryRecord } from './BulkEditDialog.vue'

defineOptions({ inheritAttrs: false })
const props = defineProps<{
  rows: T[]
  columns: QTableColumn<T>[]
  noun: string
  placeholder?: string
  rowLabel: (row: T) => string
  loading?: boolean
  selectable: boolean
  pageSize: number
  target?: InventoryEditTarget
}>()
const filter = defineModel<string>('filter', { required: true })
const selected = defineModel<T[]>('selected', { default: () => [] })
const table = ref<QTable>()
const matches = computed<readonly T[]>(() => table.value?.filteredSortedRows ?? [])
const editing = ref(false)
const notice = ref('')
const limit = computed(() => props.target ? 1000 : 100)
const overLimit = computed(() => selected.value.length > limit.value)

function closeEditor(clearSelection: boolean) {
  editing.value = false
  if (clearSelection) selected.value = []
}

watch([filter, () => props.selectable], () => {
  if (selected.value.length) notice.value = 'Selection cleared.'
  selected.value = []
  editing.value = false
})
watch(selected, rows => { if (rows.length) notice.value = '' })
defineExpose({ matches })
</script>

<style scoped>
.list-tools, .selection-bar { display: flex; align-items: center; flex-wrap: wrap; gap: 12px; }
.list-tools { width: 100%; justify-content: space-between; }
.selection-bar { min-height: 36px; }
.selection-bar :deep(.q-btn) { padding: 5px 10px; }
.inventory-table { container: inventory / inline-size; }
.compact-label { display: none; }
.inventory-table :deep(.q-table--col-auto-width) { width: 40px; padding-right: 4px; }
.inventory-table :deep(tbody td:not(:last-child)) { max-width: 330px; white-space: normal; overflow-wrap: anywhere; }
.inventory-table :deep(tbody tr > :last-child) { position: sticky; right: 0; background: var(--fuse-card-bg); width: 1%; }
.inventory-table :deep(tbody tr > :last-child .q-btn) { min-width: 34px; }
.inventory-table :deep(.q-table tbody tr > :last-child .q-btn + .q-btn) { margin-left: 8px; }
.inventory-table :deep(tbody td:first-child:not(.q-table--col-auto-width)),
.inventory-table :deep(tbody .q-table--col-auto-width + td) { font-weight: 500; }
@container inventory (max-width: 1150px) {
  .inventory-table :deep(.q-table tr > :not(:first-child, :last-child)) { padding-inline: 8px; }
  .inventory-table :deep(.q-table tr > :last-child) { padding-left: 6px; padding-right: 10px; }
  .selection-bar { gap: 4px; }
  .selection-bar :deep(.q-btn) { padding-inline: 6px; }
}
@container inventory (max-width: 740px) {
  .list-tools { gap: 4px; }
  .selection-bar { order: 1; }
  .compact-label { display: inline; }
  .inventory-table :deep(.q-table__top) { padding-bottom: 4px; }
  .inventory-table :deep(.q-table), .inventory-table :deep(.q-table tbody) { display: block; }
  .inventory-table :deep(.q-table thead), .inventory-table :deep(.q-table thead tr) { display: block; height: auto; }
  .inventory-table :deep(.q-table thead th:not(.q-table--col-auto-width)) {
    position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%);
  }
  .inventory-table :deep(.q-table thead .q-table--col-auto-width) { display: flex; align-items: center; height: 38px; width: 100%; }
  .inventory-table :deep(.q-table tbody tr) {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr) auto;
    align-items: center;
    row-gap: 4px;
    height: auto;
    padding: 12px 14px;
  }
  .inventory-table :deep(.q-table tbody tr + tr) { border-top: 1px solid var(--fuse-panel-border); }
  .inventory-table :deep(.q-table tbody tr td:nth-child(n)) {
    width: auto; max-width: none; min-width: 0; height: auto; margin: 0; padding: 0; border: 0;
    grid-column: 2 / -1; background: transparent;
  }
  .inventory-table :deep(.q-table tbody tr td.q-table--col-auto-width) { grid-column: 1; grid-row: 1; margin-right: 10px; }
  .inventory-table :deep(.q-table tbody tr td:first-child:not(.q-table--col-auto-width)),
  .inventory-table :deep(.q-table tbody tr .q-table--col-auto-width + td) { grid-column: 2; grid-row: 1; }
  .inventory-table :deep(.q-table tbody tr td:last-child) { position: static; grid-column: 3; grid-row: 1; }
  .inventory-table :deep(.q-table tbody tr td[data-label]:not(:first-child, .q-table--col-auto-width + td)::before) {
    content: attr(data-label) ' · '; color: var(--fuse-text-muted);
    position: static; display: inline; background: transparent;
  }
  .inventory-table :deep(.empty-value), .inventory-table :deep(td:has(> .no-value)) { display: none; }
}
</style>
