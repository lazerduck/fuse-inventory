<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Accounts</h1>
        <p class="subtitle">Manage credentials, authorisations, and grants for your targets.</p>
      </div>
      <div class="account-actions">
        <q-btn v-if="canAddGrants" flat color="primary" icon="key" label="Add grants"
          :disable="!accounts.length" @click="action = 'grants'" />
        <q-btn outline color="primary" icon="group_add" label="Create multiple"
          :disable="!canCreate" @click="action = 'create'" />
        <q-btn color="primary" label="Create Account" icon="add"
          :disable="!canCreate" @click="router.push('/accounts/create')" />
      </div>
    </div>

    <q-banner v-if="accountError" dense class="bg-red-1 text-negative q-mb-md">
      {{ accountError }}
    </q-banner>

    <q-banner v-if="!fuseStore.hasPermission(Permission.AccountsRead)" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to view accounts. Please log in with appropriate credentials.
    </q-banner>

    <BulkAccountsDialog
      v-if="action"
      :mode="action"
      :accounts="accounts"
      :can-submit="action === 'grants' ? canAddGrants : canCreate"
      @close="action = null"
    />
    <AccountsTable
      v-if="fuseStore.hasPermission(Permission.AccountsRead)"
      :accounts="accounts"
      :loading="isLoading"
      :pagination="pagination"
      :tag-info-lookup="tagInfoLookup"
      :target-resolver="resolveTargetName"
      :can-modify="fuseStore.hasPermission(Permission.AccountsRead)"
      :can-delete="fuseStore.hasPermission(Permission.AccountsDelete)"
      @edit="(account) => router.push(`/accounts/${account.id}/edit`)"
      @delete="confirmDelete"
    />

  </div>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { useMutation, useQuery, useQueryClient } from '@tanstack/vue-query'
import { useRouter } from 'vue-router'
import { Notify, Dialog } from 'quasar'
import { Account } from 'api/client'
import { Permission } from 'permissions'
import BulkAccountsDialog from '../components/accounts/BulkAccountsDialog.vue'
import AccountsTable from '../components/accounts/AccountsTable.vue'
import { useFuseClient } from '../composables/useFuseClient'
import { useFuseStore } from '../stores/FuseStore'
import { useTags } from '../composables/useTags'
import { useAccountTargets } from '../composables/useAccountTargets'
import { getErrorMessage } from '../utils/error'

const client = useFuseClient()
const queryClient = useQueryClient()
const router = useRouter()
const fuseStore = useFuseStore()
const tagsStore = useTags()
const { resolveTargetName } = useAccountTargets()
const canCreate = computed(() => fuseStore.hasPermission(Permission.AccountsCreate))
const canAddGrants = computed(() => fuseStore.hasPermission(Permission.AccountsRead) && fuseStore.hasPermission(Permission.AccountsUpdate))
const action = ref<'create' | 'grants' | null>(null)
const pagination = { rowsPerPage: 10 }

const { data, isLoading, error } = useQuery({
  queryKey: ['accounts'],
  queryFn: () => client.accountAll()
})

const accounts = computed(() => data.value ?? [])
const accountError = computed(() => (error.value ? getErrorMessage(error.value) : null))

const tagInfoLookup = tagsStore.tagInfoLookup

const deleteMutation = useMutation({
  mutationFn: (id: string) => client.accountDELETE(id),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['accounts'] })
    Notify.create({ type: 'positive', message: 'Account deleted' })
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to delete account') })
  }
})

function confirmDelete(account: Account) {
  if (!account.id) return
  Dialog.create({
    title: 'Delete account',
    message: `Delete account for "${resolveTargetName(account)}"?`,
    cancel: true,
    persistent: true
  }).onOk(() => deleteMutation.mutate(account.id!))
}
</script>

<style scoped>
@import '../styles/pages.css';

.page-header, .account-actions {
  flex-wrap: wrap;
  gap: 0.75rem;
}

.account-actions {
  display: flex;
  align-items: center;
}

@media (max-width: 600px) {
  .account-actions { gap: 0.5rem; }
  .account-actions :deep(.q-btn) { flex: 1 0 auto; }
}
</style>
