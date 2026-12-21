<template>
  <q-card class="content-card">
    <InventoryTable
      noun="identities" :selectable="false" :row-label="row => row.name ?? ''"
      v-model:filter="filter" :page-size="pagination.rowsPerPage"
      :rows="rows" :columns="columns" :loading="loading"
      :pagination="pagination" @update:pagination="Object.assign(pagination, $event)"
    >
      <template #body-cell-kind="props">
        <q-td :props="props">
          <q-badge :label="formatIdentityKind(props.row.kind)" outline color="primary" />
        </q-td>
      </template>
      <template #body-cell-ownerInstance="props">
        <q-td :props="props" data-label="Owner">
          {{ props.value }}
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
      <template #body-cell-assignments="props">
        <q-td :props="props">
          <q-badge color="secondary" :label="`${props.row.assignments?.length ?? 0} assignments`" />
        </q-td>
      </template>
      <template #body-cell-actions="cellProps">
        <q-td :props="cellProps" class="text-right">
          <q-btn :aria-label="(canEdit ? 'Edit identity ' : 'View identity ') + cellProps.row.name"
            flat dense no-caps :label="canEdit ? 'Edit' : 'View'" color="primary"
            @click="emit('edit', cellProps.row)" 
          />
          <q-btn :aria-label="'Delete identity ' + cellProps.row.name"
            flat
            dense
            round
            icon="delete"
            color="negative"
            class="q-ml-xs"
            :disable="!props.canDelete"
            @click="emit('delete', cellProps.row)"
          />
        </q-td>
      </template>
      <template #no-data>
        <InventoryEmpty noun="identities" :query="filter" :loading="loading" :failed="!!failed"
          @clear="filter = ''">
          No identities configured.
        </InventoryEmpty>
      </template>
    </InventoryTable>
  </q-card>
</template>

<script setup lang="ts">
import { tagNames } from '../../utils/inventorySearch'
import InventoryTable from '../inventory/InventoryTable.vue'
import InventoryEmpty from '../inventory/InventoryEmpty.vue'
import { usePersistedTableState } from '../../composables/usePersistedTableState'
import { computed, reactive, ref } from 'vue'
import type { QTableColumn } from 'quasar'
import type { Identity, IdentityKind } from 'api/client'
import type { TagInfo } from '../../composables/useTags'
import TagChip from '../tags/TagChip.vue'

interface Props {
  identities: Identity[]
  loading: boolean
  failed?: boolean
  pagination: { rowsPerPage: number }
  tagInfoLookup: Record<string, TagInfo>
  ownerInstanceResolver: (identity: Identity) => string
  canEdit: boolean
  canDelete: boolean
}

const props = defineProps<Props>()
const emit = defineEmits<{ (event: 'edit', identity: Identity): void; (event: 'delete', identity: Identity): void }>()

const filter = ref('')
const pagination = reactive({ page: 1, rowsPerPage: props.pagination.rowsPerPage })
usePersistedTableState({ filter, pagination, filterStorageKey: 'IdentitiesTable_filter', pageStorageKey: 'IdentitiesTable_page' })
const rows = computed(() => props.identities ?? [])

const columns: QTableColumn<Identity>[] = [
  { name: 'name', label: 'Name', field: 'name', align: 'left', sortable: true },
  { name: 'kind', label: 'Kind', field: row => formatIdentityKind(row.kind), align: 'left' },
  { name: 'ownerInstance', label: 'Owner Instance', field: row => props.ownerInstanceResolver(row), align: 'left' },
  { name: 'assignments', label: 'Assignments', field: row => (row.assignments?.length ?? 0) + ' assignments', align: 'left' },
  { name: 'tags', label: 'Tags', field: row => tagNames(row.tagIds, props.tagInfoLookup), align: 'left' },
  { name: 'actions', label: '', field: (row) => row.id, align: 'right' }
]

function formatIdentityKind(kind: IdentityKind | undefined): string {
  switch (kind) {
    case 'AzureManagedIdentity':
      return 'Azure Managed Identity'
    case 'KubernetesServiceAccount':
      return 'K8s Service Account'
    case 'AwsIamRole':
      return 'AWS IAM Role'
    case 'Custom':
      return 'Custom'
    default:
      return '—'
  }
}
</script>

<style scoped>
.content-card {
  flex: 1;
}

.tag-list {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem;
}
</style>
