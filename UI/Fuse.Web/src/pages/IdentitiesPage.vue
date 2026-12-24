<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Identities</h1>
        <p class="subtitle">Manage app-owned identities for authentication with targets.</p>
      </div>
      <q-btn 
        color="primary" 
        label="Create Identity" 
        icon="add" 
        :disable="!fuseStore.hasPermission(Permission.IdentitiesCreate)"
        @click="router.push('/identities/create')" 
      />
    </div>

    <q-banner v-if="identityError" dense class="bg-red-1 text-negative q-mb-md">
      {{ identityError }}
    </q-banner>

    <InventoryLookupNotice v-if="fuseStore.hasPermission(Permission.IdentitiesRead)" :queries="lookups" />
    <q-banner v-if="!fuseStore.hasPermission(Permission.IdentitiesRead)" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to view identities. Please log in with appropriate credentials.
    </q-banner>

    <IdentitiesTable
      v-if="fuseStore.hasPermission(Permission.IdentitiesRead)"
      :identities="identities"
      :loading="listLoading"
      :failed="!!identityError"
      :pagination="pagination"
      :tag-info-lookup="tagInfoLookup"
      :owner-instance-resolver="resolveOwnerInstance"
      :can-edit="fuseStore.hasPermission(Permission.IdentitiesUpdate)"
      :can-delete="fuseStore.hasPermission(Permission.IdentitiesDelete)"
      @edit="(identity) => router.push(`/identities/${identity.id}/edit`)"
      @delete="confirmDelete"
    />

  </div>
</template>

<script setup lang="ts">
import InventoryLookupNotice from '../components/inventory/InventoryLookupNotice.vue'
import { computed } from 'vue'
import { useMutation, useQuery, useQueryClient } from '@tanstack/vue-query'
import { useRouter } from 'vue-router'
import { Notify, Dialog } from 'quasar'
import { Identity } from 'api/client'
import { Permission } from 'permissions'
import IdentitiesTable from '../components/identities/IdentitiesTable.vue'
import { useFuseClient } from '../composables/useFuseClient'
import { useFuseStore } from '../stores/FuseStore'
import { useTags } from '../composables/useTags'
import { useApplications } from '../composables/useApplications'
import { useEnvironments } from '../composables/useEnvironments'
import { getErrorMessage } from '../utils/error'

const client = useFuseClient()
const queryClient = useQueryClient()
const router = useRouter()
const fuseStore = useFuseStore()
const tagsStore = useTags(() => fuseStore.hasPermission(Permission.TagsRead))
const applicationsQuery = useApplications(() => fuseStore.hasPermission(Permission.ApplicationsRead))
const environmentsQuery = useEnvironments(() => fuseStore.hasPermission(Permission.EnvironmentsRead))

const pagination = { rowsPerPage: 10 }

const { data, isLoading, error } = useQuery({
  queryKey: ['identities'],
  enabled: computed(() => fuseStore.hasPermission(Permission.IdentitiesRead)),
  queryFn: () => client.identityAll()
})

const identities = computed(() => data.value ?? [])
const identityError = computed(() => (error.value ? getErrorMessage(error.value) : null))

const lookups = [tagsStore, applicationsQuery, environmentsQuery]
const listLoading = computed(() => isLoading.value || lookups.some(q => q.isLoading.value))
const tagInfoLookup = tagsStore.tagInfoLookup

const deleteMutation = useMutation({
  mutationFn: (id: string) => client.identityDELETE(id),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['identities'] })
    Notify.create({ type: 'positive', message: 'Identity deleted' })
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to delete identity') })
  }
})

function confirmDelete(identity: Identity) {
  if (!identity.id) return
  Dialog.create({
    title: 'Delete identity',
    message: `Delete identity "${identity.name ?? identity.id}"?`,
    cancel: true,
    persistent: true
  }).onOk(() => deleteMutation.mutate(identity.id!))
}

const ownerInstances = computed(() => {
  const names = new Map<string, string>()
  for (const app of applicationsQuery.data.value ?? []) {
    for (const instance of app.instances ?? []) {
      if (!instance.id) continue
      const env = environmentsQuery.lookup.value[instance.environmentId ?? ''] ?? 'Unknown environment'
      names.set(instance.id, (app.name ?? 'Application') + ' — ' + env)
    }
  }
  return names
})

function resolveOwnerInstance(identity: Identity) {
  if (!identity.ownerInstanceId) return '—'
  return ownerInstances.value.get(identity.ownerInstanceId) ?? 'Unavailable instance'
}
</script>

<style scoped>
@import '../styles/pages.css';
</style>
