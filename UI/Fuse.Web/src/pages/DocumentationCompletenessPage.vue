<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Documentation Completeness</h1>
        <p class="subtitle">Each row groups the missing fields for one application or deployment. Choose a field to open it.</p>
      </div>
      <q-btn aria-label="Refresh" flat round dense icon="refresh" :loading="isFetching" @click="refresh" />
    </div>

    <q-banner v-if="!canRead" dense class="bg-orange-1 text-orange-9">
      You do not have permission to view documentation completeness. Please log in with appropriate credentials.
    </q-banner>
    <template v-else>
      <q-banner v-if="errorMessage" dense class="bg-red-1 text-negative" role="alert">{{ errorMessage }}</q-banner>

      <InventoryLookupNotice :queries="[environments, platforms]" />
      <div v-if="!isLoading && !errorMessage" class="gap-counts">
        <span><strong>{{ alerts.length }}</strong> affected {{ alerts.length === 1 ? 'record' : 'records' }}</span>
        <span>{{ requiredCount + recommendedCount }} missing fields</span>
        <span><q-icon name="error_outline" color="negative" /> <span>Required: {{ requiredCount }}</span></span>
        <span><q-icon name="info_outline" color="primary" /> <span>Recommended: {{ recommendedCount }}</span></span>
      </div>

      <q-card class="content-card">
        <q-table ref="table" flat bordered :rows="alerts" :columns="columns" row-key="id" class="gaps"
          :loading="isLoading" :pagination="pagination" @update:pagination="Object.assign(pagination, $event)"
          :rows-per-page-options="[10, 20, 50, 100, 0]" :filter-method="filterInventory" :filter="filter">
          <template #top>
            <div class="gap-tools">
              <span role="status" class="fuse-text-muted">
                {{ filter.trim() ? 'Showing ' + matches.length + ' of ' + alerts.length + ' records' : 'Applications and deployments' }}
              </span>
              <InventorySearch v-model="filter" label="Search documentation gaps" placeholder="Search alerts..." />
            </div>
          </template>

          <template #body-cell-record="props">
            <q-td :props="props" class="record">
              <div class="text-weight-medium" :title="props.row.instanceId">{{ props.row.deployment || props.row.applicationName }}</div>
              <template v-if="props.row.instanceId">
                <router-link class="text-primary"
                  :to="{ name: 'applicationEdit', params: { id: props.row.applicationId } }">{{ props.row.applicationName }}</router-link>
                <span v-if="props.row.version" class="fuse-text-muted"> · {{ props.row.version }}</span>
              </template>
              <span v-else class="fuse-text-muted">Application</span>
            </q-td>
          </template>

          <template #body-cell-fields="props">
            <q-td :props="props">
              <GapFields :group="props.row" @open="open(props.row, $event)" />
            </q-td>
          </template>

          <template #body-cell-actions="props">
            <q-td :props="props" class="text-right">
              <q-btn no-caps dense outline color="primary" :data-gap-id="props.row.id"
                :label="actionLabel(props.row)" :aria-label="actionName(props.row)" @click="open(props.row)" />
            </q-td>
          </template>

          <template #no-data>
            <InventoryEmpty noun="documentation gaps" :query="filter" :loading="isLoading" :failed="!!errorMessage"
              @clear="filter = ''">No documentation gaps found.</InventoryEmpty>
          </template>
        </q-table>
      </q-card>
    </template>
  </div>
</template>

<script setup lang="ts">
import InventoryLookupNotice from '../components/inventory/InventoryLookupNotice.vue'
import { computed, nextTick, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useQuery } from '@tanstack/vue-query'
import type { QTable, QTableColumn } from 'quasar'
import { Permission } from 'permissions'
import GapFields from '../components/applications/GapFields.vue'
import InventorySearch from '../components/inventory/InventorySearch.vue'
import InventoryEmpty from '../components/inventory/InventoryEmpty.vue'
import { useFuseStore } from '../stores/FuseStore'
import { useFuseClient } from '../composables/useFuseClient'
import { useEnvironments } from '../composables/useEnvironments'
import { usePlatforms } from '../composables/usePlatforms'
import { gapEditor } from '../composables/useGapWorklist'
import { usePersistedTableState } from '../composables/usePersistedTableState'
import { getErrorMessage } from '../utils/error'
import { deploymentLabels, documentationIssues, fieldLabel, issueText, type IssueGroup } from '../utils/documentationIssues'
import { filterInventory, normalizeSearch, searchTerms } from '../utils/inventorySearch'

interface GapRow extends IssueGroup {
  id: string
  applicationId: string
  applicationName: string
  deployment?: string
  version?: string
}

const router = useRouter()
const client = useFuseClient()
const fuseStore = useFuseStore()
const canRead = computed(() => fuseStore.hasPermission(Permission.ApplicationsRead))
const table = ref<QTable>()
const matches = computed<readonly GapRow[]>(() => table.value?.filteredSortedRows ?? [])
const pagination = reactive({ rowsPerPage: 20, page: 1 })
const filter = ref('')
usePersistedTableState({
  filterStorageKey: 'DocumentationCompletenessPage_filter', pageStorageKey: 'DocumentationCompletenessPage_page',
  filter, pagination
})

const applicationsQuery = useQuery({
  queryKey: ['applications'], queryFn: () => client.applicationAll(), enabled: canRead
})
const completenessQuery = useQuery({
  queryKey: ['applicationCompleteness'], queryFn: () => client.applicationHealth(), enabled: canRead
})
const environments = useEnvironments(() => canRead.value && fuseStore.hasPermission(Permission.EnvironmentsRead))
const platforms = usePlatforms(() => canRead.value && fuseStore.hasPermission(Permission.PlatformsRead))
const queries = [applicationsQuery, completenessQuery, environments, platforms]
const isLoading = computed(() => queries.some(q => q.isLoading.value))
const isFetching = computed(() => queries.some(q => q.isFetching.value))
const assessments = computed(() => new Map(completenessQuery.data.value?.map(item => [item.applicationId, item])))
const errorMessage = computed(() => {
  const error = applicationsQuery.error.value ?? completenessQuery.error.value
  if (error) return getErrorMessage(error, 'Unable to load documentation completeness')
  if (!isFetching.value && applicationsQuery.data.value?.some(app => !assessments.value.get(app.id)?.documentationGaps))
    return 'Some applications could not be assessed. Refresh to check the missing records.'
  return null
})

const severities = ['required', 'recommended'] as const
const alerts = computed(() => {
  const rows: GapRow[] = []
  for (const app of applicationsQuery.data.value ?? []) {
    if (!app.id) continue
    const versions = new Map(app.instances?.map(instance => [instance.id, instance.version]))
    const names = deploymentLabels(app.instances, environments.lookup.value, platforms.lookup.value)
    const { application, instances } = documentationIssues(assessments.value.get(app.id))
    for (const group of [application, ...instances]) {
      if (!group.required.length && !group.recommended.length) continue
      const id = group.instanceId ?? app.id
      const deployment = group.instanceId ? names.get(id) ?? 'Instance ' + id.slice(0, 8) : undefined
      rows.push({ ...group, id, applicationId: app.id, applicationName: app.name ?? 'Application', deployment,
        version: group.instanceId ? versions.get(id) : undefined })
    }
  }
  return rows.sort((a, b) => Number(!a.required.length) - Number(!b.required.length) ||
    a.applicationName.localeCompare(b.applicationName) || (a.deployment ?? '').localeCompare(b.deployment ?? ''))
})
const requiredCount = computed(() => alerts.value.reduce((total, row) => total + row.required.length, 0))
const recommendedCount = computed(() => alerts.value.reduce((total, row) => total + row.recommended.length, 0))

const columns: QTableColumn<GapRow>[] = [
  { name: 'record', label: 'Record', align: 'left', sortable: true, field: row => row.instanceId ?
    [row.deployment, row.applicationName, row.version, 'Instance', 'Deployment'].join(' ') : row.applicationName + ' Application' },
  { name: 'fields', label: 'Missing fields', align: 'left', field: row =>
    severities.flatMap(severity => row[severity].map(field => severity + ' ' + issueText(field))).join(' ') },
  { name: 'actions', label: '', field: 'id', align: 'right' }
]

function canEdit(row: GapRow) {
  return fuseStore.hasPermission(row.instanceId ? Permission.ApplicationInstancesUpdate : Permission.ApplicationsUpdate)
}

const terms = computed(() => searchTerms(filter.value))
function orderedFields(row: GapRow) {
  const fields = [...row.required, ...row.recommended]
  const score = (field: string) => {
    const severity = row.required.includes(field) ? 'required' : 'recommended'
    return terms.value.reduce((n, term) => n + (normalizeSearch(fieldLabel(field)).includes(term) ? 2 : severity.includes(term) ? 1 : 0), 0)
  }
  return fields.sort((a, b) => score(b) - score(a))
}

function actionLabel(row: GapRow) {
  if (!canEdit(row)) return row.instanceId ? 'View deployment' : 'View application'
  const fields = orderedFields(row)
  if (fields.length === 1 || terms.value.some(term => normalizeSearch(fieldLabel(fields[0]!)).includes(term))) {
    return 'Set ' + fieldLabel(fields[0]!)
  }
  return 'Fix ' + fields.length + ' fields'
}

function actionName(row: GapRow) {
  return actionLabel(row) + ' · ' + (row.instanceId ? 'Open Instance ' + row.deployment + ' for ' : 'Open Application ') + row.applicationName
}

function open(row: GapRow, field?: string) {
  const queue = matches.value.map(item => {
    const fields = orderedFields(item)
    return { applicationId: item.applicationId, instanceId: item.instanceId,
      fields: item.id === row.id && field ? [field, ...fields.filter(key => key !== field)] : fields }
  })
  const index = matches.value.findIndex(item => item.id === row.id)
  if (index >= 0) void router.push(gapEditor(queue, index))
}

// On return, wait for the saved assessment and restore the next row even across a page boundary.
const { focusGap, gapPosition } = window.history.state ?? {}
let restored = false
watch([table, isFetching], async () => {
  if (restored || typeof focusGap !== 'string' || isFetching.value || !table.value) return
  restored = true
  const rows = matches.value
  const found = rows.findIndex(row => row.id === focusGap)
  const index = found >= 0 ? found : Math.min(typeof gapPosition === 'number' ? gapPosition : 0, rows.length - 1)
  if (index >= 0 && pagination.rowsPerPage) pagination.page = Math.floor(index / pagination.rowsPerPage) + 1
  await nextTick()
  const root = table.value?.$el as HTMLElement | undefined
  const buttons = Array.from(root?.querySelectorAll<HTMLElement>('[data-gap-id]') ?? [])
  const target = buttons.find(btn => btn.dataset.gapId === rows[index]?.id)
  const control = target ?? root?.querySelector('input')
  control?.focus()
  control?.scrollIntoView({ block: 'nearest' })
}, { flush: 'post' })

function refresh() {
  for (const query of queries) if (query.isEnabled.value) void query.refetch()
}
</script>

<style scoped>
@import '../styles/pages.css';

.gap-counts, .gap-tools { display: flex; align-items: center; flex-wrap: wrap; gap: 8px 20px; }
.gap-counts { color: var(--fuse-text-muted); }
.gap-counts > :first-child { color: var(--fuse-text); }
.gap-counts .q-icon { font-size: 18px; }
.gap-tools { width: 100%; justify-content: space-between; }
.gaps :deep(td) { white-space: normal; overflow-wrap: anywhere; padding-block: 12px; }
.gaps :deep(td:last-child) { white-space: nowrap; width: 1%; }
.record { width: 30%; }
.record a { text-decoration: none; }
.record a:hover { text-decoration: underline; }
@media (max-width: 700px) {
  .gaps :deep(.q-table), .gaps :deep(tbody) { display: block; }
  .gaps :deep(thead) { position: absolute; clip-path: inset(50%); width: 1px; height: 1px; overflow: hidden; }
  .gaps :deep(tbody tr) { height: auto; display: grid; grid-template-columns: 1fr auto; gap: 8px; padding: 14px; }
  .gaps :deep(tbody tr + tr) { border-top: 1px solid var(--fuse-panel-border); }
  .gaps :deep(tbody tr td) { width: auto; border: 0; height: auto; padding: 0; min-width: 0; }
  .gaps :deep(td:nth-child(2)) { grid-column: 1 / -1; }
  .gaps :deep(td:last-child) { grid-column: 2; grid-row: 1; }
}
</style>
