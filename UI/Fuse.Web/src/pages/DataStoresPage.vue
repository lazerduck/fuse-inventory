<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Data Stores</h1>
        <p class="subtitle">Capture connection details for databases and messaging backends.</p>
      </div>
      <q-btn
        color="primary"
        label="Create Data Store"
        icon="add"
        :disable="!fuseStore.hasPermission(Permission.DataStoresCreate)"
        @click="openCreateDialog"
        data-tour-id="create-data-store"
      />
    </div>

    <q-banner v-if="dataStoreError" dense class="bg-red-1 text-negative q-mb-md">
      {{ dataStoreError }}
    </q-banner>

    <InventoryLookupNotice v-if="fuseStore.hasPermission(Permission.DataStoresRead)" :queries="lookups" />
    <q-banner v-if="!fuseStore.hasPermission(Permission.DataStoresRead)" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to view data stores. Please log in with appropriate credentials.
    </q-banner>

    <q-card v-if="fuseStore.hasPermission(Permission.DataStoresRead)" class="content-card">
      <InventoryTable
        :target="InventoryEditTarget.DataStore"
        :selectable="canEdit && fuseStore.hasPermission(Permission.TagsRead)"
        v-model:filter="filter" :page-size="pagination.rowsPerPage"
        noun="data stores"
        :row-label="row => [row.name, environmentLookup[row.environmentId ?? '']].filter(Boolean).join(' — ')"
        :rows="dataStores"
        :columns="columns"
        :loading="listLoading"
        :pagination="pagination"
        @update:pagination="Object.assign(pagination, $event)"
        data-tour-id="data-stores-table"
      >
        <template #body-cell-environment="props">
          <q-td :props="props" data-label="Environment">
            {{ environmentLookup[props.row.environmentId ?? ''] ?? '—' }}
          </q-td>
        </template>
        <template #body-cell-platform="props">
          <q-td :props="props" data-label="Platform">
            {{ platformLookup[props.row.platformId ?? ''] ?? '—' }}
          </q-td>
        </template>
        <template #body-cell-tags="props">
          <q-td :props="props">
            <div v-if="props.row.tagIds?.length" class="tag-list">
              <TagChip
                v-for="tagId in props.row.tagIds"
                :key="tagId"
                :label="tagInfoLookup[tagId]?.name ?? 'Unavailable tag'"
                :color="tagInfoLookup[tagId]?.color"
              />
            </div>
            <span v-else class="no-value fuse-text-muted">—</span>
          </q-td>
        </template>
        <template #body-cell-actions="props">
          <q-td :props="props" class="text-right">
            <q-btn :aria-label="(canEdit ? 'Edit data store ' : 'View data store ') + props.row.name"
              flat dense no-caps :label="canEdit ? 'Edit' : 'View'" color="primary"
              :disable="!fuseStore.hasPermission(Permission.DataStoresRead)"
              @click="openEditDialog(props.row)" 
            />
            <q-btn
              flat
              dense
              round
              icon="history" :aria-label="'View data store history for ' + props.row.name"
              color="info"
              class="q-ml-xs"
              :disable="!props.row.id"
              @click="openHistoryDialog(props.row)"
            />
            <q-btn :aria-label="'Delete data store ' + props.row.name"
              flat
              dense
              round
              icon="delete"
              color="negative"
              class="q-ml-xs"
              :disable="!fuseStore.hasPermission(Permission.DataStoresDelete)"
              @click="confirmDelete(props.row)"
            />
          </q-td>
        </template>
        <template #no-data>
          <InventoryEmpty noun="data stores" :query="filter" :loading="listLoading" :failed="!!dataStoreError"
            @clear="filter = ''">
            No data stores documented.
          </InventoryEmpty>
        </template>
      </InventoryTable>
    </q-card>

    <q-dialog v-model="isFormDialogOpen" persistent>
      <DataStoreForm
        :mode="selectedDataStore ? 'edit' : 'create'"
        :initial-value="selectedDataStore"
        :loading="formLoading"
        :disabled="selectedDataStore ? !fuseStore.hasPermission(Permission.DataStoresUpdate) : !fuseStore.hasPermission(Permission.DataStoresCreate)"
        @submit="handleFormSubmit"
        @cancel="closeFormDialog"
      />
    </q-dialog>

    <q-dialog v-model="isHistoryDialogOpen">
      <q-card style="min-width: 900px; max-width: 95vw">
        <q-card-section class="dialog-header">
          <div>
            <div class="text-h6">Data Store History</div>
            <div class="text-caption text-grey-7">Recent changes for {{ historyDataStoreName }}</div>
          </div>
          <q-btn aria-label="Close dialog" flat round dense icon="close" @click="closeHistoryDialog" />
        </q-card-section>
        <q-separator />
        <q-card-section>
          <EntityHistoryTab
            v-if="historyDataStoreId"
            :entity-type="EntityType.DataStore"
            :entity-id="historyDataStoreId"
            @removed="closeHistoryDialog"
          />
        </q-card-section>
      </q-card>
    </q-dialog>
  </div>
</template>

<script setup lang="ts">
import InventoryLookupNotice from '../components/inventory/InventoryLookupNotice.vue'
import { tagNames } from '../utils/inventorySearch'
import InventoryTable from '../components/inventory/InventoryTable.vue'
import InventoryEmpty from '../components/inventory/InventoryEmpty.vue'
import { computed, reactive, ref } from 'vue'
import { useMutation, useQueryClient } from '@tanstack/vue-query'
import { Notify, Dialog } from 'quasar'
import type { QTableColumn } from 'quasar'
import { InventoryEditTarget, DataStore, CreateDataStore, UpdateDataStore, EntityType } from 'api/client'
import { Permission } from 'permissions'
import { useFuseClient } from '../composables/useFuseClient'
import { useFuseStore } from '../stores/FuseStore'
import { useEnvironments } from '../composables/useEnvironments'
import { usePlatforms } from '../composables/usePlatforms'
import { useTags } from '../composables/useTags'
import { getErrorMessage } from '../utils/error'
import DataStoreForm from '../components/dataStore/DataStoreForm.vue'
import { useDataStores } from '../composables/useDataStores'
import { usePersistedTableState } from '../composables/usePersistedTableState'
import EntityHistoryTab from '../components/activity/EntityHistoryTab.vue'
import TagChip from '../components/tags/TagChip.vue'

interface DataStoreFormModel {
  name: string
  kind: string
  environmentId: string | null
  platformId: string | null
  connectionUri: string
  tagIds: string[]
}

const client = useFuseClient()
const queryClient = useQueryClient()
const fuseStore = useFuseStore()
const canEdit = computed(() => fuseStore.hasPermission(Permission.DataStoresUpdate))
const environmentsStore = useEnvironments(() => fuseStore.hasPermission(Permission.EnvironmentsRead))
const platformsStore = usePlatforms(() => fuseStore.hasPermission(Permission.PlatformsRead))
const tagsStore = useTags(() => fuseStore.hasPermission(Permission.TagsRead))

// sessionStorage persistence for filter and pagination state
const STORAGE_KEY_FILTER = 'DataStoresPage_filter'
const STORAGE_KEY_PAGE = 'DataStoresPage_page'

const pagination = reactive({ rowsPerPage: 10, page: 1 })
const filter = ref('')

usePersistedTableState({
  filterStorageKey: STORAGE_KEY_FILTER,
  pageStorageKey: STORAGE_KEY_PAGE,
  filter,
  pagination
})


const { data, isLoading, error } = useDataStores(() => fuseStore.hasPermission(Permission.DataStoresRead))

const dataStores = computed(() => data.value ?? [])
const dataStoreError = computed(() => (error.value ? getErrorMessage(error.value) : null))

const environmentLookup = environmentsStore.lookup
const platformLookup = platformsStore.lookup
const lookups = [tagsStore, environmentsStore, platformsStore]
const listLoading = computed(() => isLoading.value || lookups.some(q => q.isLoading.value))
const tagInfoLookup = tagsStore.tagInfoLookup

const columns: QTableColumn<DataStore>[] = [
  { name: 'name', label: 'Name', field: 'name', align: 'left', sortable: true },
  { name: 'kind', label: 'Kind', field: 'kind', align: 'left' },
  { name: 'connectionUri', label: 'Connection URI', field: 'connectionUri', align: 'left' },
  { name: 'environment', label: 'Environment', field: row => environmentLookup.value[row.environmentId ?? ''], align: 'left' },
  { name: 'platform', label: 'Platform', field: row => platformLookup.value[row.platformId ?? ''], align: 'left' },
  { name: 'tags', label: 'Tags', field: row => tagNames(row.tagIds, tagInfoLookup.value), align: 'left' },
  { name: 'actions', label: '', field: (row) => row.id, align: 'right' }
]

const isFormDialogOpen = ref(false)
const selectedDataStore = ref<DataStore | null>(null)
const isHistoryDialogOpen = ref(false)
const historyDataStoreId = ref<string | null>(null)
const historyDataStoreName = computed(() =>
  dataStores.value.find(store => store.id === historyDataStoreId.value)?.name ?? 'this data store'
)

function openCreateDialog() {
  selectedDataStore.value = null
  isFormDialogOpen.value = true
}

function openEditDialog(store: DataStore) {
  if (!store.id) return
  selectedDataStore.value = store
  isFormDialogOpen.value = true
}

function closeFormDialog() {
  selectedDataStore.value = null
  isFormDialogOpen.value = false
}

function openHistoryDialog(store: DataStore) {
  if (!store.id) return
  historyDataStoreId.value = store.id
  isHistoryDialogOpen.value = true
}

function closeHistoryDialog() {
  isHistoryDialogOpen.value = false
  historyDataStoreId.value = null
}

const createMutation = useMutation({
  mutationFn: (payload: CreateDataStore) => client.dataStorePOST(payload),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['dataStores'] })
    Notify.create({ type: 'positive', message: 'Data store created' })
  closeFormDialog()
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to create data store') })
  }
})

const updateMutation = useMutation({
  mutationFn: ({ id, payload }: { id: string; payload: UpdateDataStore }) => client.dataStorePUT(id, payload),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['dataStores'] })
    Notify.create({ type: 'positive', message: 'Data store updated' })
  closeFormDialog()
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to update data store') })
  }
})

const deleteMutation = useMutation({
  mutationFn: (id: string) => client.dataStoreDELETE(id),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['dataStores'] })
    Notify.create({ type: 'positive', message: 'Data store deleted' })
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to delete data store') })
  }
})

const formLoading = computed(() =>
  selectedDataStore.value ? updateMutation.isPending.value : createMutation.isPending.value
)

function handleFormSubmit(values: DataStoreFormModel) {
  if (selectedDataStore.value?.id) {
    const payload = Object.assign(new UpdateDataStore(), {
      name: values.name || undefined,
      kind: values.kind || undefined,
      environmentId: values.environmentId || undefined,
      platformId: values.platformId || undefined,
      connectionUri: values.connectionUri || undefined,
      tagIds: values.tagIds.length ? [...values.tagIds] : undefined
    })
    updateMutation.mutate({ id: selectedDataStore.value.id, payload })
  } else {
    const payload = Object.assign(new CreateDataStore(), {
      name: values.name || undefined,
      kind: values.kind || undefined,
      environmentId: values.environmentId || undefined,
      platformId: values.platformId || undefined,
      connectionUri: values.connectionUri || undefined,
      tagIds: values.tagIds.length ? [...values.tagIds] : undefined
    })
    createMutation.mutate(payload)
  }
}

function confirmDelete(store: DataStore) {
  if (!store.id) return
  Dialog.create({
    title: 'Delete data store',
    message: `Delete "${store.name ?? 'this data store'}"?`,
    cancel: true,
    persistent: true
  }).onOk(() => deleteMutation.mutate(store.id!))
}
</script>

<style scoped>
@import '../styles/pages.css';

.form-dialog {
  min-width: 520px;
}
</style>
