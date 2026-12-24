<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Environments</h1>
        <p class="subtitle">Model environments and attach resources to them.</p>
      </div>
      <div class="q-gutter-sm">
        <q-btn
          flat
          color="primary"
          label="Run Automation"
          icon="autorenew"
          :disable="!fuseStore.hasPermission(Permission.EnvironmentsUpdate)"
          @click="runAutomation"
          data-tour-id="run-automation"
        />
        <q-btn
          color="primary"
          label="Create Environment"
          icon="add"
          :disable="!fuseStore.hasPermission(Permission.EnvironmentsCreate)"
          @click="openCreateDialog"
          data-tour-id="create-environment"
        />
      </div>
    </div>

    <q-banner v-if="environmentError" dense class="bg-red-1 text-negative q-mb-md">
      {{ environmentError }}
    </q-banner>

    <InventoryLookupNotice v-if="fuseStore.hasPermission(Permission.EnvironmentsRead)" :queries="lookups" />
    <q-banner v-if="!fuseStore.hasPermission(Permission.EnvironmentsRead)" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to view environments. Please log in with appropriate credentials.
    </q-banner>

    <q-card v-if="fuseStore.hasPermission(Permission.EnvironmentsRead)" class="content-card">
      <q-table
        flat
        bordered
        :rows="environments"
        :columns="columns"
        row-key="id"
        :loading="listLoading"
        :pagination="pagination"
        @update:pagination="Object.assign(pagination, $event)"
        :filter-method="filterInventory" :filter="filter"
        data-tour-id="environments-table"
      >
        <template #top-right>
          <InventorySearch v-model="filter" label="Search environments" />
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
            <span v-else class="text-grey">—</span>
          </q-td>
        </template>
        <template #body-cell-actions="props">
          <q-td :props="props" class="text-right">
            <q-btn aria-label="Edit environment"
              flat 
              dense 
              round 
              icon="edit" 
              color="primary" 
              :disable="!fuseStore.hasPermission(Permission.EnvironmentsRead)"
              @click="openEditDialog(props.row)" 
            />
            <q-btn aria-label="Delete environment"
              flat
              dense
              round
              icon="delete"
              color="negative"
              class="q-ml-xs"
              :disable="!fuseStore.hasPermission(Permission.EnvironmentsDelete)"
              @click="confirmDelete(props.row)"
            />
          </q-td>
        </template>
        <template #no-data>
          <InventoryEmpty noun="environments" :query="filter" :loading="listLoading" :failed="!!environmentError"
            @clear="filter = ''">
            No environments yet.
          </InventoryEmpty>
        </template>
      </q-table>
    </q-card>

    <q-dialog v-model="isDialogOpen" persistent>
      <EnvironmentForm
        :mode="dialogMode"
        :initial-value="selectedEnvironment"
        :loading="isAnyPending"
        :disabled="dialogMode === 'edit' ? !fuseStore.hasPermission(Permission.EnvironmentsUpdate) : !fuseStore.hasPermission(Permission.EnvironmentsCreate)"
        @submit="handleSubmit"
        @cancel="closeDialog"
      />
    </q-dialog>
  </div>
</template>

<script setup lang="ts">
import InventoryLookupNotice from '../components/inventory/InventoryLookupNotice.vue'
import { filterInventory, tagNames } from '../utils/inventorySearch'
import InventorySearch from '../components/inventory/InventorySearch.vue'
import InventoryEmpty from '../components/inventory/InventoryEmpty.vue'
import { computed, reactive, ref } from 'vue'
import { useQuery, useMutation, useQueryClient } from '@tanstack/vue-query'
import { Notify, Dialog } from 'quasar'
import type { QTableColumn } from 'quasar'
import { EnvironmentInfo, CreateEnvironment, UpdateEnvironment, ApplyEnvironmentAutomation } from 'api/client'
import { Permission } from 'permissions'
import { useFuseClient } from '../composables/useFuseClient'
import { useFuseStore } from '../stores/FuseStore'
import { useTags } from '../composables/useTags'
import { usePersistedTableState } from '../composables/usePersistedTableState'
import { getErrorMessage } from '../utils/error'
import EnvironmentForm from '../components/environments/EnvironmentForm.vue'
import TagChip from '../components/tags/TagChip.vue'

interface EnvironmentFormModel {
  name: string
  description: string
  tagIds: string[]
  autoCreateInstances: boolean
  baseUriTemplate: string
  healthUriTemplate: string
  openApiUriTemplate: string
}

const client = useFuseClient()
const queryClient = useQueryClient()
const fuseStore = useFuseStore()
const tagsStore = useTags(() => fuseStore.hasPermission(Permission.TagsRead))

// sessionStorage persistence for filter and pagination state
const STORAGE_KEY_FILTER = 'EnvironmentsPage_filter'
const STORAGE_KEY_PAGE = 'EnvironmentsPage_page'

const pagination = reactive({ rowsPerPage: 10, page: 1 })
const filter = ref('')

usePersistedTableState({
  filterStorageKey: STORAGE_KEY_FILTER,
  pageStorageKey: STORAGE_KEY_PAGE,
  filter,
  pagination
})


const { data, isLoading, error } = useQuery({
  queryKey: ['environments'],
  enabled: computed(() => fuseStore.hasPermission(Permission.EnvironmentsRead)),
  queryFn: () => client.environmentAll()
})

const environments = computed(() => data.value ?? [])
const environmentError = computed(() => (error.value ? getErrorMessage(error.value) : null))
const lookups = [tagsStore]
const listLoading = computed(() => isLoading.value || lookups.some(q => q.isLoading.value))
const tagInfoLookup = tagsStore.tagInfoLookup

const columns: QTableColumn<EnvironmentInfo>[] = [
  { name: 'name', label: 'Name', field: 'name', align: 'left', sortable: true },
  { name: 'description', label: 'Description', field: 'description', align: 'left' },
  { name: 'tags', label: 'Tags', field: row => tagNames(row.tagIds, tagInfoLookup.value), align: 'left' },
  { name: 'actions', label: '', field: (row) => row.id, align: 'right' }
]

const isDialogOpen = ref(false)
const dialogMode = ref<'create' | 'edit'>('create')
const selectedEnvironment = ref<EnvironmentInfo | null>(null)

function openCreateDialog() {
  selectedEnvironment.value = null
  dialogMode.value = 'create'
  isDialogOpen.value = true
}

function openEditDialog(env: EnvironmentInfo) {
  if (!env.id) return
  selectedEnvironment.value = env
  dialogMode.value = 'edit'
  isDialogOpen.value = true
}

function closeDialog() {
  selectedEnvironment.value = null
  isDialogOpen.value = false
}

const createMutation = useMutation({
  mutationFn: (payload: CreateEnvironment) => client.environmentPOST(payload),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['environments'] })
    Notify.create({ type: 'positive', message: 'Environment created' })
    closeDialog()
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to create environment') })
  }
})

const updateMutation = useMutation({
  mutationFn: ({ id, payload }: { id: string; payload: UpdateEnvironment }) => client.environmentPUT(id, payload),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['environments'] })
    Notify.create({ type: 'positive', message: 'Environment updated' })
    closeDialog()
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to update environment') })
  }
})

const deleteMutation = useMutation({
  mutationFn: (id: string) => client.environmentDELETE(id),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['environments'] })
    Notify.create({ type: 'positive', message: 'Environment deleted' })
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to delete environment') })
  }
})

const automationMutation = useMutation({
  mutationFn: (payload: ApplyEnvironmentAutomation) => client.applyAutomation(payload),
  onSuccess: (instancesCreated) => {
    queryClient.invalidateQueries({ queryKey: ['applications'] })
    const message = instancesCreated === 0 
      ? 'No new instances created (all environments already have instances or automation is not enabled)'
      : `Successfully created ${instancesCreated} instance${instancesCreated === 1 ? '' : 's'}`
    Notify.create({ type: 'positive', message })
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to run automation') })
  }
})

const isAnyPending = computed(() => createMutation.isPending.value || updateMutation.isPending.value || automationMutation.isPending.value)

function handleSubmit(model: EnvironmentFormModel) {
  if (dialogMode.value === 'create') {
    const payload = Object.assign(new CreateEnvironment(), {
      name: model.name || undefined,
      description: model.description || undefined,
      tagIds: model.tagIds.length ? [...model.tagIds] : undefined,
      autoCreateInstances: model.autoCreateInstances,
      baseUriTemplate: model.baseUriTemplate || undefined,
      healthUriTemplate: model.healthUriTemplate || undefined,
      openApiUriTemplate: model.openApiUriTemplate || undefined
    })
    createMutation.mutate(payload)
  } else if (dialogMode.value === 'edit' && selectedEnvironment.value?.id) {
    const payload = Object.assign(new UpdateEnvironment(), {
      name: model.name || undefined,
      description: model.description || undefined,
      tagIds: model.tagIds.length ? [...model.tagIds] : undefined,
      autoCreateInstances: model.autoCreateInstances,
      baseUriTemplate: model.baseUriTemplate || undefined,
      healthUriTemplate: model.healthUriTemplate || undefined,
      openApiUriTemplate: model.openApiUriTemplate || undefined
    })
    updateMutation.mutate({ id: selectedEnvironment.value.id, payload })
  }
}

function confirmDelete(env: EnvironmentInfo) {
  if (!env.id) return
  Dialog.create({
    title: 'Delete environment',
    message: `Delete "${env.name ?? 'this environment'}"?`,
    cancel: true,
    persistent: true
  }).onOk(() => deleteMutation.mutate(env.id!))
}

function runAutomation() {
  Dialog.create({
    title: 'Run automation',
    message: 'This will create instances for all applications in environments that have auto-create enabled. Existing instances will not be modified. Continue?',
    cancel: true,
    persistent: true
  }).onOk(() => {
    const payload = new ApplyEnvironmentAutomation()
    automationMutation.mutate(payload)
  })
}
</script>

<style scoped>
@import '../styles/pages.css';
</style>
