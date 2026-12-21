<template>
  <q-card class="content-card">
    <InventoryTable
      v-model:selected="selected"
      :selectable="!!canAddGrants"
      v-model:filter="filter" :page-size="pagination.rowsPerPage"
      noun="accounts"
      :row-label="rowLabel"
      :rows="rows"
      :columns="columns"
      :loading="loading"
      :pagination="pagination"
      @update:pagination="Object.assign(pagination, $event)"
    >
      <template #body-cell-userName="props">
        <q-td :props="props">
          <div class="text-weight-medium">{{ props.row.userName || authLabel(props.row.authKind) }}</div>
          <div v-if="props.row.parameters?.authSource" class="text-caption auth-source">
            authSource: {{ props.row.parameters.authSource }}
          </div>
        </q-td>
      </template>
      <template #body-cell-target="props">
        <q-td :props="props" data-label="Target">
          {{ targetResolver(props.row) }}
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
      <template #body-cell-grants="props">
        <q-td :props="props">
          <q-badge color="secondary" :label="countLabel(props.row.grants?.length ?? 0, 'grant')" />
        </q-td>
      </template>
      <template #body-cell-actions="cellProps">
        <q-td :props="cellProps" class="text-right">
          <q-btn :aria-label="(canAddGrants ? 'Edit account ' : 'View account ') + rowLabel(cellProps.row)"
            flat dense no-caps :label="canAddGrants ? 'Edit' : 'View'" color="primary"
            @click="emit('edit', cellProps.row)" 
          />
          <q-btn :aria-label="'Delete account ' + rowLabel(cellProps.row)"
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
        <InventoryEmpty noun="accounts" :query="filter" :loading="loading" :failed="!!failed"
          @clear="filter = ''">
          No accounts configured.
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
import type { Account } from 'api/client'
import { authLabel, countLabel } from './bulkAccounts'
import type { TagInfo } from '../../composables/useTags'
import TagChip from '../tags/TagChip.vue'

interface Props {
  accounts: Account[]
  loading: boolean
  failed?: boolean
  pagination: { rowsPerPage: number }
  tagInfoLookup: Record<string, TagInfo>
  targetResolver: (account: Account) => string
  canAddGrants?: boolean
  canDelete: boolean
}

const props = defineProps<Props>()
const emit = defineEmits<{ (event: 'edit', account: Account): void; (event: 'delete', account: Account): void }>()

const selected = defineModel<Account[]>('selected', { default: () => [] })
function rowLabel(row: Account) {
  return [row.userName || authLabel(row.authKind), props.targetResolver(row)].join(' — ')
}
const filter = ref('')
const pagination = reactive({ page: 1, rowsPerPage: props.pagination.rowsPerPage })
usePersistedTableState({ filter, pagination, filterStorageKey: 'AccountsTable_filter', pageStorageKey: 'AccountsTable_page' })
const rows = computed(() => props.accounts ?? [])

const columns: QTableColumn<Account>[] = [
  { name: 'userName', label: 'Username', sortable: true, field: (row) => [row.userName, row.parameters?.authSource].filter(Boolean).join(' / '), align: 'left' },
  { name: 'target', label: 'Target', field: (row) => props.targetResolver(row), align: 'left', sortable: true },
  { name: 'authKind', label: 'Authentication', field: (row) => authLabel(row.authKind), align: 'left' },
  { name: 'grants', label: 'Grants', field: row => countLabel(row.grants?.length ?? 0, 'grant'), align: 'left' },
  { name: 'tags', label: 'Tags', field: row => tagNames(row.tagIds, props.tagInfoLookup), align: 'left' },
  { name: 'actions', label: '', field: (row) => row.id, align: 'right' }
]
</script>

<style scoped>
.auth-source {
  color: var(--fuse-text-muted);
}

.content-card {
  flex: 1;
}

.tag-list {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem;
}

</style>
