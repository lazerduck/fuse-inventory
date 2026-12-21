<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Platforms</h1>
        <p class="subtitle">Catalogue infrastructure and link it to applications.</p>
      </div>
      <div class="row items-center q-gutter-sm">
        <q-btn v-if="fuseStore.hasPermission(Permission.PlatformsRead)" outline color="primary" icon="devices"
          label="Registered devices" :to="{ name: 'registeredDevices' }" />
        <q-btn
          color="primary"
          label="Create Platform"
          icon="add"
          :disable="!fuseStore.hasPermission(Permission.PlatformsCreate)"
          @click="openCreateDialog"
        />
      </div>
    </div>

    <q-banner v-if="platformError" dense class="bg-red-1 text-negative q-mb-md">
      {{ platformError }}
    </q-banner>

    <InventoryLookupNotice v-if="fuseStore.hasPermission(Permission.PlatformsRead)" :queries="lookups" />
    <q-banner v-if="!fuseStore.hasPermission(Permission.PlatformsRead)" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to view platforms. Please log in with appropriate credentials.
    </q-banner>

    <q-card v-if="fuseStore.hasPermission(Permission.PlatformsRead)" class="content-card">
      <InventoryTable
        :target="InventoryEditTarget.Platform"
        :selectable="canEdit && fuseStore.hasPermission(Permission.TagsRead)"
        v-model:filter="filter" :page-size="pagination.rowsPerPage"
        noun="platforms"
        :row-label="row => row.displayName ?? 'Platform'"
        :rows="platforms"
        :columns="columns"
        :loading="listLoading"
        :pagination="pagination"
        @update:pagination="Object.assign(pagination, $event)"
      >
        <template #body-cell-name="props">
          <q-td :props="props">
            <div>{{ props.row.displayName }}</div>
            <div v-if="props.row.dnsName" class="text-weight-regular fuse-text-muted">{{ props.row.dnsName }}</div>
          </q-td>
        </template>
        <template #body-cell-kind="props">
          <q-td :props="props">
            {{ [props.row.kind, props.row.os].filter(Boolean).join(' · ') || '—' }}
          </q-td>
        </template>
        <template #body-cell-agent="props">
          <q-td :props="props">
            <q-btn v-if="hasAgentTargets(props.row)" flat dense no-caps color="primary"
              icon="sensors" :label="props.row.kind === PlatformKind.Cluster ? 'Node agents' : 'Agent'"
              :aria-label="`View agent reporting for ${props.row.displayName}`" @click="openAgent(props.row)" />
            <span v-else class="no-value">—</span>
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
            <q-btn :aria-label="(canEdit ? 'Edit platform ' : 'View platform ') + props.row.displayName"
              flat dense no-caps :label="canEdit ? 'Edit' : 'View'" color="primary"
              :disable="!fuseStore.hasPermission(Permission.PlatformsRead)"
              @click="openEditDialog(props.row)" 
            />
            <q-btn :aria-label="'Delete platform ' + props.row.displayName"
              flat
              dense
              round
              icon="delete"
              color="negative"
              class="q-ml-xs"
              :disable="!fuseStore.hasPermission(Permission.PlatformsDelete)"
              @click="confirmDelete(props.row)"
            />
          </q-td>
        </template>
        <template #no-data>
          <InventoryEmpty noun="platforms" :query="filter" :loading="listLoading" :failed="!!platformError"
            @clear="filter = ''">
            No platforms recorded.
          </InventoryEmpty>
        </template>
      </InventoryTable>
    </q-card>

    <q-dialog v-model="isDialogOpen" persistent>
      <PlatformForm
        :mode="dialogMode"
        :initial-value="selectedPlatform"
        :loading="isAnyPending"
        :disabled="dialogMode === 'edit' ? !fuseStore.hasPermission(Permission.PlatformsUpdate) : !fuseStore.hasPermission(Permission.PlatformsCreate)"
        @submit="handleSubmit"
        @cancel="closeDialog"
      />
    </q-dialog>

    <PlatformAgentDialog v-if="fuseStore.hasPermission(Permission.PlatformsRead) && agentPlatform?.id && (agentPlatform.kind !== PlatformKind.Cluster || agentNodeId)"
      v-model="agentDialogOpen" :platform-id="agentPlatform.id" :platform-name="agentPlatform.displayName"
      :node-id="agentNodeId" @hide="agentPlatform = null">
      <q-select v-if="agentPlatform.kind === PlatformKind.Cluster" v-model="agentNodeId"
        class="q-mb-md" outlined dense label="Cluster node" emit-value map-options
        :options="agentPlatform.nodes" option-value="id" option-label="displayName" />
    </PlatformAgentDialog>
  </div>
</template>

<script setup lang="ts">
import InventoryLookupNotice from '../components/inventory/InventoryLookupNotice.vue'
import { tagNames } from '../utils/inventorySearch'
import InventoryTable from '../components/inventory/InventoryTable.vue'
import InventoryEmpty from '../components/inventory/InventoryEmpty.vue'
import { computed, reactive, ref } from 'vue'
import { useQuery, useMutation, useQueryClient } from '@tanstack/vue-query'
import { Notify, Dialog } from 'quasar'
import type { QTableColumn } from 'quasar'
import { InventoryEditTarget, Platform, CreatePlatform, UpdatePlatform, PlatformNodeInput, PlatformKind } from 'api/client'
import { Permission } from 'permissions'
import { useFuseClient } from '../composables/useFuseClient'
import { useFuseStore } from '../stores/FuseStore'
import { useTags } from '../composables/useTags'
import { usePersistedTableState } from '../composables/usePersistedTableState'
import { getErrorMessage } from '../utils/error'
import PlatformForm, { type PlatformFormModel } from '../components/platforms/PlatformForm.vue'
import PlatformAgentDialog from '../components/platforms/PlatformAgentDialog.vue'
import TagChip from '../components/tags/TagChip.vue'

const client = useFuseClient()
const queryClient = useQueryClient()
const fuseStore = useFuseStore()
const canEdit = computed(() => fuseStore.hasPermission(Permission.PlatformsUpdate))
const tagsStore = useTags(() => fuseStore.hasPermission(Permission.TagsRead))

// sessionStorage persistence for filter and pagination state
const STORAGE_KEY_FILTER = 'PlatformsPage_filter'
const STORAGE_KEY_PAGE = 'PlatformsPage_page'

const pagination = reactive({ rowsPerPage: 10, page: 1 })
const filter = ref('')

usePersistedTableState({
  filterStorageKey: STORAGE_KEY_FILTER,
  pageStorageKey: STORAGE_KEY_PAGE,
  filter,
  pagination
})


const { data, isLoading, error } = useQuery({
  queryKey: ['platforms'],
  enabled: computed(() => fuseStore.hasPermission(Permission.PlatformsRead)),
  queryFn: () => client.platformAll()
})

const platforms = computed(() => data.value ?? [])
const platformError = computed(() => (error.value ? getErrorMessage(error.value) : null))

const lookups = [tagsStore]
const listLoading = computed(() => isLoading.value || lookups.some(q => q.isLoading.value))
const tagInfoLookup = tagsStore.tagInfoLookup

const columns: QTableColumn<Platform>[] = [
  { name: 'name', label: 'Name / DNS', field: row => [row.displayName, row.dnsName].join(' '), align: 'left', sortable: true },
  { name: 'kind', label: 'Kind / OS', field: row => [row.kind, row.os].join(' '), align: 'left' },
  { name: 'ipAddresses', label: 'IPs', field: row => row.ipAddresses?.join(', ') ?? '', align: 'left' },
  { name: 'nodes', label: 'Nodes', field: row => row.nodes?.length ?? 0, align: 'left', sortable: true },
  { name: 'agent', label: 'Reporting', field: row => hasAgentTargets(row) ? (row.kind === PlatformKind.Cluster ? 'Node agents' : 'Agent') : '', align: 'left' },
  { name: 'tags', label: 'Tags', field: row => tagNames(row.tagIds, tagInfoLookup.value), align: 'left' },
  { name: 'actions', label: '', field: (row) => row.id, align: 'right' }
]

const isDialogOpen = ref(false)
const dialogMode = ref<'create' | 'edit'>('create')
const selectedPlatform = ref<Platform | null>(null)
const agentPlatform = ref<Platform | null>(null)
const agentDialogOpen = ref(false)
const agentNodeId = ref<string>()

function hasAgentTargets(platform: Platform) {
  return platform.kind === PlatformKind.Server || platform.kind === PlatformKind.ContainerHost ||
    (platform.kind === PlatformKind.Cluster && !!platform.nodes?.length)
}

function openAgent(platform: Platform) {
  agentPlatform.value = platform
  agentNodeId.value = platform.kind === PlatformKind.Cluster ? platform.nodes?.[0]?.id : undefined
  agentDialogOpen.value = true
}

function openCreateDialog() {
  selectedPlatform.value = null
  dialogMode.value = 'create'
  isDialogOpen.value = true
}

function openEditDialog(platform: Platform) {
  if (!platform.id) return
  selectedPlatform.value = platform
  dialogMode.value = 'edit'
  isDialogOpen.value = true
}

function closeDialog() {
  selectedPlatform.value = null
  isDialogOpen.value = false
}

const createMutation = useMutation({
  mutationFn: (payload: CreatePlatform) => client.platformPOST(payload),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['platforms'] })
    Notify.create({ type: 'positive', message: 'Platform created' })
    closeDialog()
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to create platform') })
  }
})

const updateMutation = useMutation({
  mutationFn: ({ id, payload }: { id: string; payload: UpdatePlatform }) => client.platformPUT(id, payload),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['platforms'] })
    Notify.create({ type: 'positive', message: 'Platform updated' })
    closeDialog()
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to update platform') })
  }
})

const deleteMutation = useMutation({
  mutationFn: (id: string) => client.platformDELETE(id),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['platforms'] })
    Notify.create({ type: 'positive', message: 'Platform deleted' })
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to delete platform') })
  }
})

const isAnyPending = computed(() => createMutation.isPending.value || updateMutation.isPending.value)

function toNodeInput(node: PlatformFormModel['nodes'][number]): PlatformNodeInput {
  return new PlatformNodeInput({
    id: node.id,
    displayName: node.displayName || undefined,
    dnsName: node.dnsName || undefined,
    os: node.os || undefined,
    ipAddresses: node.ipAddresses.length ? [...node.ipAddresses] : undefined,
    notes: node.notes || undefined
  })
}

function handleSubmit(model: PlatformFormModel) {
  if (dialogMode.value === 'create') {
    const payload = Object.assign(new CreatePlatform(), {
      displayName: model.displayName || undefined,
      dnsName: model.dnsName || undefined,
      os: model.os || undefined,
      kind: model.kind || undefined,
      ipAddresses: model.ipAddresses.length ? [...model.ipAddresses] : undefined,
      notes: model.notes || undefined,
      tagIds: model.tagIds.length ? [...model.tagIds] : undefined,
      nodes: model.kind === 'Cluster' ? model.nodes.map(toNodeInput) : undefined
    })
    createMutation.mutate(payload)
  } else if (dialogMode.value === 'edit' && selectedPlatform.value?.id) {
    const payload = Object.assign(new UpdatePlatform(), {
      displayName: model.displayName || undefined,
      dnsName: model.dnsName || undefined,
      os: model.os || undefined,
      kind: model.kind || undefined,
      ipAddresses: model.ipAddresses.length ? [...model.ipAddresses] : undefined,
      notes: model.notes || undefined,
      tagIds: model.tagIds.length ? [...model.tagIds] : undefined,
      nodes: model.kind === 'Cluster' ? model.nodes.map(toNodeInput) : undefined
    })
    updateMutation.mutate({ id: selectedPlatform.value.id, payload })
  }
}

function confirmDelete(platform: Platform) {
  if (!platform.id) return
  Dialog.create({
    title: 'Delete platform',
    message: `Delete "${platform.displayName ?? platform.dnsName ?? 'this platform'}"?`,
    cancel: true,
    persistent: true
  }).onOk(() => deleteMutation.mutate(platform.id!))
}
</script>

<style scoped>
@import '../styles/pages.css';
</style>
