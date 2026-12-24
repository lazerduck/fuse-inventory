<template>
  <div v-if="accounts.length">
    <div class="row items-center justify-between q-mb-sm">
      <strong>Accounts on this target</strong>
      <span class="fuse-text-muted" aria-live="polite">{{ selected.length }} of {{ accounts.length }} selected</span>
    </div>
    <q-input v-if="accounts.length > 6" v-model="search" dense outlined clearable
      class="q-mb-sm" placeholder="Find an account" aria-label="Find an account">
      <template #prepend><q-icon name="search" /></template>
    </q-input>
    <q-list bordered separator class="rounded-borders">
      <q-item v-if="visible.length > 1" tag="label" dense class="select-all">
        <q-item-section side>
          <q-checkbox :model-value="allSelected" :aria-label="search ? 'Select all shown' : 'Select all'" @update:model-value="toggleAll" />
        </q-item-section>
        <q-item-section>{{ search ? 'Select all shown' : 'Select all' }}</q-item-section>
      </q-item>
      <q-item v-for="account in visible" :key="account.id" tag="label">
        <q-item-section side>
          <q-checkbox v-model="selected" :val="account.id" :aria-label="label(account)" />
        </q-item-section>
        <q-item-section>
          <q-item-label class="text-weight-medium">{{ label(account) }}</q-item-label>
          <q-item-label caption>{{ authLabel(account.authKind) }}</q-item-label>
        </q-item-section>
        <q-item-section side>{{ countLabel(account.grants?.length ?? 0, 'grant') }}</q-item-section>
      </q-item>
      <q-item v-if="!visible.length"><q-item-section>No matches. Try a different name.</q-item-section></q-item>
    </q-list>
  </div>
</template>

<script setup lang="ts">
import { matchesSearch, searchTerms } from '../../utils/inventorySearch'
import { computed, ref } from 'vue'
import type { Account } from 'api/client'
import { accountLabel, authLabel, countLabel } from './bulkAccounts'

const props = defineProps<{ accounts: Account[] }>()
const selected = defineModel<string[]>({ required: true })
const search = ref('')
function label(account: Account) {
  return accountLabel(account) + (!account.userName ? ' · ' + account.id?.slice(0, 8) : '')
}
const visible = computed(() => {
  const terms = searchTerms(search.value)
  return props.accounts.filter(a => matchesSearch(terms, [label(a), authLabel(a.authKind)]))
})
const allSelected = computed(() => visible.value.every(a => selected.value.includes(a.id!)))
function toggleAll() {
  const ids = visible.value.map(a => a.id!)
  selected.value = allSelected.value ? selected.value.filter(id => !ids.includes(id)) : [...new Set([...selected.value, ...ids])]
}
</script>

<style scoped>
.select-all { background: var(--fuse-panel-bg); }
</style>
