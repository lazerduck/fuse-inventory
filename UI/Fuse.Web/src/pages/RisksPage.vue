<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1 class="page-title">Risks</h1>
        <p class="subtitle">Manage risks across all inventory targets.</p>
      </div>
      <q-btn
        color="primary"
        label="Create Risk"
        icon="add"
        :disable="!fuseStore.hasPermission(Permission.RisksCreate)"
        @click="navigateToCreate"
      />
    </div>

    <q-banner v-if="risksError" dense class="bg-red-1 text-negative q-mb-md">
      {{ risksError }}
    </q-banner>

    <q-banner v-if="!fuseStore.hasPermission(Permission.RisksRead)" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to view risks. Please log in with appropriate credentials.
    </q-banner>

    <InventoryLookupNotice v-if="fuseStore.hasPermission(Permission.RisksRead)" :queries="lookups" />
    <q-card v-if="fuseStore.hasPermission(Permission.RisksRead)" class="content-card">
      <q-table
        flat
        bordered
        :rows="filteredRisks"
        :columns="columns"
        row-key="id"
        :loading="listLoading"
        :pagination="pagination"
        @update:pagination="Object.assign(pagination, $event)"
        :filter-method="filterInventory" :filter="filter"
      >
        <template #top-left>
          <q-select
            v-model="targetTypeFilter"
            label="Filter by Target Type"
            dense
            outlined
            clearable
            emit-value
            map-options
            :options="targetTypeOptions"
            class="q-mr-md"
            style="min-width: 200px"
          />
        </template>
        <template #top-right>
          <InventorySearch v-model="filter" label="Search risks" />
        </template>
        <template #body-cell-targetType="props">
          <q-td :props="props">
            <q-badge :label="props.value" color="grey-7" />
          </q-td>
        </template>
        <template #body-cell-targetName="props">
          <q-td :props="props">
            {{ getTargetName(props.row.targetType, props.row.targetId) }}
          </q-td>
        </template>
        <template #body-cell-impact="props">
          <q-td :props="props">
            <q-badge
              :color="getImpactColor(props.row.impact)"
              :label="props.row.impact"
            />
          </q-td>
        </template>
        <template #body-cell-likelihood="props">
          <q-td :props="props">
            <q-badge
              :color="getLikelihoodColor(props.row.likelihood)"
              :label="props.row.likelihood"
            />
          </q-td>
        </template>
        <template #body-cell-status="props">
          <q-td :props="props">
            <q-badge
              :color="getStatusColor(props.row.status)"
              :label="props.row.status"
            />
          </q-td>
        </template>
        <template #body-cell-owner="props">
          <q-td :props="props">
            {{ positionLookup[props.row.ownerPositionId] ?? '—' }}
          </q-td>
        </template>
        <template #body-cell-actions="props">
          <q-td :props="props" class="text-right">
            <q-btn aria-label="Edit risk"
              flat
              dense
              round
              icon="edit"
              color="primary"
              :disable="!fuseStore.hasPermission(Permission.RisksRead)"
              @click="navigateToEdit(props.row)"
            />
            <q-btn aria-label="Delete risk"
              flat
              dense
              round
              icon="delete"
              color="negative"
              class="q-ml-xs"
              :disable="!fuseStore.hasPermission(Permission.RisksDelete)"
              @click="confirmDelete(props.row)"
            />
          </q-td>
        </template>
        <template #no-data>
          <InventoryEmpty noun="risks" :query="filter" :loading="listLoading" :failed="!!risksError" :filtered="!!targetTypeFilter"
            @clear="filter = ''; targetTypeFilter = null">
            No risks found. Create one to get started.
          </InventoryEmpty>
        </template>
      </q-table>
    </q-card>
  </div>
</template>

<script setup lang="ts">
import InventoryLookupNotice from '../components/inventory/InventoryLookupNotice.vue'
import { useEnvironments } from '../composables/useEnvironments'
import { filterInventory } from '../utils/inventorySearch'
import InventorySearch from '../components/inventory/InventorySearch.vue'
import InventoryEmpty from '../components/inventory/InventoryEmpty.vue'
import { usePersistedFilter } from '../composables/usePersistedTableState'
import { computed, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { useQuasar, type QTableColumn } from 'quasar'
import { useFuseStore } from '../stores/FuseStore'
import { useFuseClient } from '../composables/useFuseClient'
import { useQuery, useMutation, useQueryClient } from '@tanstack/vue-query'
import { useApplications } from '../composables/useApplications'
import { useAccounts } from '../composables/useAccounts'
import { useIdentities } from '../composables/useIdentities'
import { useDataStores } from '../composables/useDataStores'
import { useExternalResources } from '../composables/useExternalResources'
import { usePersistedTableState } from '../composables/usePersistedTableState'
import type { Risk } from 'api/client'
import { Permission } from 'permissions'

const router = useRouter()
const $q = useQuasar()
const fuseStore = useFuseStore()
const client = useFuseClient()
const queryClient = useQueryClient()

const { data: risks, isLoading: risksLoading, error: risksError } = useQuery({
  queryKey: ['risks'],
  enabled: computed(() => fuseStore.hasPermission(Permission.RisksRead)),
  queryFn: () => client.riskAll()
})

const positions = useQuery({
  queryKey: ['positions'],
  enabled: computed(() => fuseStore.hasPermission(Permission.PositionsRead)),
  queryFn: () => client.positionAll()
})
const applications = useApplications(() => fuseStore.hasPermission(Permission.ApplicationsRead))
const accounts = useAccounts(() => fuseStore.hasPermission(Permission.AccountsRead))
const identities = useIdentities(() => fuseStore.hasPermission(Permission.IdentitiesRead))
const dataStores = useDataStores(() => fuseStore.hasPermission(Permission.DataStoresRead))
const externalResources = useExternalResources(() => fuseStore.hasPermission(Permission.ExternalResourcesRead))
const environments = useEnvironments(() => fuseStore.hasPermission(Permission.EnvironmentsRead))
const lookups = [positions, applications, accounts, identities, dataStores, externalResources, environments]
const listLoading = computed(() => risksLoading.value || lookups.some(q => q.isLoading.value))

// sessionStorage persistence for filter and pagination state
const STORAGE_KEY_FILTER = 'RisksPage_filter'
const STORAGE_KEY_PAGE = 'RisksPage_page'

const targetTypeFilter = ref<string | null>(null)
usePersistedFilter('RisksPage_targetType', targetTypeFilter)

const pagination = reactive({ rowsPerPage: 20, page: 1 })
const filter = ref('')

usePersistedTableState({
  filterStorageKey: STORAGE_KEY_FILTER,
  pageStorageKey: STORAGE_KEY_PAGE,
  filter,
  pagination
})


const targetTypeOptions = [
  { label: 'All Types', value: null },
  { label: 'Application', value: 'Application' },
  { label: 'Application Instance', value: 'ApplicationInstance' },
  { label: 'Account', value: 'Account' },
  { label: 'Identity', value: 'Identity' },
  { label: 'Data Store', value: 'DataStore' },
  { label: 'External Resource', value: 'ExternalResource' }
]

const columns: QTableColumn[] = [
  {
    name: 'title',
    label: 'Title',
    field: 'title',
    align: 'left',
    sortable: true
  },
  {
    name: 'targetType',
    label: 'Target Type',
    field: (row: Risk) => targetTypeOptions.find(option => option.value === row.targetType)?.label ?? row.targetType,
    align: 'left',
    sortable: true
  },
  {
    name: 'targetName',
    label: 'Target',
    field: (row: Risk) => getTargetName(row.targetType ?? '', row.targetId ?? ''),
    align: 'left',
    sortable: false
  },
  {
    name: 'impact',
    label: 'Impact',
    field: 'impact',
    align: 'left',
    sortable: true
  },
  {
    name: 'likelihood',
    label: 'Likelihood',
    field: 'likelihood',
    align: 'left',
    sortable: true
  },
  {
    name: 'status',
    label: 'Status',
    field: 'status',
    align: 'left',
    sortable: true
  },
  {
    name: 'owner',
    label: 'Owner',
    field: (row: Risk) => positionLookup.value[row.ownerPositionId ?? ''],
    align: 'left',
    sortable: false
  },
  {
    name: 'actions',
    label: '',
    field: 'id',
    align: 'right',
    sortable: false
  }
]

const positionLookup = computed(() => {
  const lookup: Record<string, string> = {}
  for (const p of positions.data.value ?? []) {
    if (p.id && p.name) lookup[p.id] = p.name
  }
  return lookup
})

const filteredRisks = computed(() => {
  if (!risks.value || !Array.isArray(risks.value)) return []
  
  let filtered = risks.value
  
  if (targetTypeFilter.value) {
    filtered = filtered.filter((r: Risk) => r.targetType === targetTypeFilter.value)
  }
  
  return filtered
})

const targetNames = computed(() => {
  const names = new Map<string, string>()
  for (const app of applications.data.value ?? []) {
    if (app.id && app.name) names.set('Application/' + app.id, app.name)
    for (const instance of app.instances ?? []) {
      if (!instance.id) continue
      const env = environments.lookup.value[instance.environmentId ?? ''] ?? 'Unknown environment'
      names.set('ApplicationInstance/' + instance.id, (app.name ?? 'Application') + ' — ' + env)
    }
  }
  for (const account of accounts.data.value ?? []) {
    if (account.id && account.userName) names.set('Account/' + account.id, account.userName)
  }
  for (const identity of identities.data.value ?? []) {
    if (identity.id && identity.name) names.set('Identity/' + identity.id, identity.name)
  }
  for (const store of dataStores.data.value ?? []) {
    if (store.id && store.name) names.set('DataStore/' + store.id, store.name)
  }
  for (const resource of externalResources.data.value ?? []) {
    if (resource.id && resource.name) names.set('ExternalResource/' + resource.id, resource.name)
  }
  return names
})

function getTargetName(targetType: string, targetId: string) {
  return targetNames.value.get(targetType + '/' + targetId) ?? 'Unavailable target'
}

function getImpactColor(impact: string): string {
  switch (impact) {
    case 'Critical': return 'red-10'
    case 'High': return 'red-7'
    case 'Medium': return 'orange-7'
    case 'Low': return 'blue-7'
    default: return 'grey'
  }
}

function getLikelihoodColor(likelihood: string): string {
  switch (likelihood) {
    case 'High': return 'red-7'
    case 'Medium': return 'orange-7'
    case 'Low': return 'blue-7'
    default: return 'grey'
  }
}

function getStatusColor(status: string): string {
  switch (status) {
    case 'Identified': return 'orange-7'
    case 'Mitigated': return 'blue-7'
    case 'Accepted': return 'purple-7'
    case 'Closed': return 'green-7'
    default: return 'grey'
  }
}

function navigateToCreate() {
  router.push({ name: 'riskCreate' })
}

function navigateToEdit(risk: Risk) {
  router.push({ name: 'riskEdit', params: { id: risk.id } })
}

const deleteRiskMutation = useMutation({
  mutationFn: (id: string) => client.riskDELETE(id),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['risks'] })
    $q.notify({
      type: 'positive',
      message: 'Risk deleted successfully'
    })
  },
  onError: (error: any) => {
    $q.notify({
      type: 'negative',
      message: error?.message || 'Failed to delete risk'
    })
  }
})

function confirmDelete(risk: Risk) {
  $q.dialog({
    title: 'Confirm Delete',
    message: `Are you sure you want to delete the risk "${risk.title}"?`,
    cancel: true,
    persistent: true
  }).onOk(async () => {
    await deleteRiskMutation.mutateAsync(risk.id!)
  })
}
</script>

<style scoped>
@import '../styles/pages.css';
</style>
