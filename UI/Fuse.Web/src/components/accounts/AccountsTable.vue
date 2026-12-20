<template>
  <q-card class="content-card">
    <q-table
      flat
      bordered
      :rows="rows"
      :columns="columns"
      row-key="id"
      :loading="loading"
      :pagination="pagination"
      @update:pagination="Object.assign(pagination, $event)"
      :filter="filter"
    >
      <template #top-right>
        <q-input
          v-model="filter"
          dense
          outlined
          debounce="300"
          placeholder="Search..."
        >
          <template #append>
            <q-icon name="search" />
          </template>
        </q-input>
      </template>
      <template #body-cell-userName="props">
        <q-td :props="props">
          <div class="text-weight-medium">{{ props.row.userName || authLabel(props.row.authKind) }}</div>
          <div v-if="props.row.parameters?.authSource" class="text-caption auth-source">
            authSource: {{ props.row.parameters.authSource }}
          </div>
        </q-td>
      </template>
      <template #body-cell-target="props">
        <q-td :props="props" class="account-target">
          {{ targetResolver(props.row) }}
        </q-td>
      </template>
      <template #body-cell-tags="props">
        <q-td :props="props" class="account-tags">
          <div v-if="props.row.tagIds?.length" class="tag-list">
            <TagChip
              v-for="tagId in props.row.tagIds"
              :key="tagId"
              :label="tagInfoLookup[tagId]?.name ?? tagId"
              :color="tagInfoLookup[tagId]?.color"
            />
          </div>
          <span v-else class="text-grey">—</span>
        </q-td>
      </template>
      <template #body-cell-grants="props">
        <q-td :props="props" class="account-grants">
          <q-badge color="secondary" :label="countLabel(props.row.grants?.length ?? 0, 'grant')" />
        </q-td>
      </template>
      <template #body-cell-actions="cellProps">
        <q-td :props="cellProps" class="text-right account-actions">
          <q-btn aria-label="Edit account"
            flat 
            dense 
            round 
            icon="edit" 
            color="primary" 
            :disable="!props.canModify"
            @click="emit('edit', cellProps.row)" 
          />
          <q-btn aria-label="Delete account"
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
        <div class="q-pa-md text-grey-7">No accounts configured.</div>
      </template>
    </q-table>
  </q-card>
</template>

<script setup lang="ts">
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
  pagination: { rowsPerPage: number }
  tagInfoLookup: Record<string, TagInfo>
  targetResolver: (account: Account) => string
  canModify: boolean
  canDelete: boolean
}

const props = defineProps<Props>()
const emit = defineEmits<{ (event: 'edit', account: Account): void; (event: 'delete', account: Account): void }>()

const filter = ref('')
const pagination = reactive({ page: 1, rowsPerPage: props.pagination.rowsPerPage })
usePersistedTableState({ filter, pagination, filterStorageKey: 'AccountsTable_filter', pageStorageKey: 'AccountsTable_page' })
const rows = computed(() => props.accounts ?? [])

const columns: QTableColumn<Account>[] = [
  { name: 'userName', label: 'Username', sortable: true, field: (row) => [row.userName, row.parameters?.authSource].filter(Boolean).join(' / '), align: 'left' },
  { name: 'target', label: 'Target', field: (row) => props.targetResolver(row), align: 'left', sortable: true },
  { name: 'authKind', label: 'Authentication', field: (row) => authLabel(row.authKind), align: 'left', classes: 'account-auth' },
  { name: 'grants', label: 'Grants', field: 'grants', align: 'left' },
  { name: 'tags', label: 'Tags', field: 'tagIds', align: 'left' },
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

@media (max-width: 700px) {
  :deep(.q-table thead) { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
  :deep(.q-table), :deep(.q-table tbody) { display: block; }
  :deep(.q-table tbody tr) {
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    gap: 4px 8px;
    height: auto;
    padding: 14px 16px;
  }
  :deep(.q-table tbody tr + tr) { border-top: 1px solid var(--fuse-panel-border); }
  :deep(.q-table tbody td) {
    height: auto;
    min-width: 0;
    padding: 0;
    border: 0;
    white-space: normal;
    overflow-wrap: anywhere;
  }
  :deep(.account-actions) { grid-column: 2; grid-row: 1 / 3; align-self: center; }
  :deep(.account-target) { grid-column: 1; }
  :deep(.account-auth) { grid-column: 1; color: var(--fuse-text-muted); }
  :deep(.account-grants) { justify-self: end; }
  :deep(.account-tags) { grid-column: 1 / -1; }
  :deep(.account-tags:not(:has(.tag-list))) { display: none; }
}
</style>
