<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Discovery</h1>
        <p class="subtitle">{{ subtitle }}</p>
      </div>
      <q-btn v-if="tab === 'docker'" flat no-caps icon="devices" label="Registered devices" :to="{ name: 'registeredDevices' }" />
      <q-btn v-else-if="canInspect" class="manage" aria-label="Manage connections" flat no-caps :to="{ name: 'integrations' }">
        <q-icon name="cloud_sync" /><span class="manage-text q-ml-sm">Manage connections</span>
      </q-btn>
    </div>
    <q-tabs v-if="canInspect" align="left" no-caps inline-label dense active-color="primary"
      :model-value="tab" @update:model-value="switchTab" class="tabs">
      <q-tab name="connections" label="Connections" icon="cloud_sync" />
      <q-tab name="queue" label="Review queue" icon="fact_check">
        <q-badge v-if="count" class="q-ml-sm" rounded color="primary" :label="count" />
      </q-tab>
      <q-tab name="schedules" label="Schedules" icon="event_repeat" />
      <q-tab v-if="canSeeDocker" name="docker" label="Docker workloads" icon="view_in_ar" />
    </q-tabs>
    <div v-if="canInspect && openedConnections" v-show="tab === 'connections'" class="connections">
      <ConnectionDiscovery :key="viewer" :schedules="connections" />
    </div>
    <DockerDiscovery v-if="tab === 'docker'" :key="viewer" />
    <p v-else-if="!canInspect" role="status">You do not have permission to discover connections or Docker workloads.</p>
    <template v-else-if="tab === 'queue' || tab === 'schedules'">
      <q-linear-progress v-if="loading" indeterminate aria-label="Loading discovery" />
      <div v-else-if="failed" class="panel empty" role="alert">
        <h2>Discovery could not be loaded</h2>
        <q-btn flat color="primary" no-caps label="Try again" @click="refresh()" />
      </div>
      <div v-else-if="!connections.length" class="panel empty">
        <q-icon name="cloud_queue" size="35px" color="primary" />
        <h2>No connections available</h2>
        <p>Connect a supported service and check your permission to read its inventory.</p>
        <q-btn no-caps color="primary" unelevated label="Open integrations" :to="{ name: 'integrations' }" />
      </div>
      <ReviewQueue v-else-if="tab === 'queue'" :key="viewer" :connections="connections"
        :refreshing="refreshing" @refresh="refresh()" />
      <DiscoverySchedules v-else :key="viewer" :connections="connections"
        :refreshing="refreshing" @refresh="refresh()" />
    </template>
  </div>
</template>
<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useQuery } from '@tanstack/vue-query'
import { useFuseStore } from '../stores/FuseStore'
import { useFuseClient } from '../composables/useFuseClient'
import { pending } from '../utils/discoveryQueue'
import ConnectionDiscovery from '../components/discovery/ConnectionDiscovery.vue'
import DockerDiscovery from '../components/discovery/DockerDiscovery.vue'
import DiscoverySchedules from '../components/discovery/DiscoverySchedules.vue'
import ReviewQueue from '../components/discovery/ReviewQueue.vue'

const store = useFuseStore()
const client = useFuseClient()
const router = useRouter()
const route = useRoute()
const canInspect = computed(() => store.hasPermission('integrationreviews:read') && store.hasPermission('integrationreviews:import'))
const canSeeDocker = computed(() => store.hasPermission('platforms:read') && store.hasPermission('application:read'))
const tab = computed(() => {
  if (canSeeDocker.value && (!canInspect.value || route.query.tab === 'docker')) return 'docker'
  if (route.query.tab === 'queue' || route.query.tab === 'schedules') return route.query.tab
  return 'connections'
})
const subtitle = computed(() => ({
  connections: 'Compare live observations with inventory and review changes before saving.',
  docker: 'Compare reported workloads with application instances.',
  queue: 'Review discoveries across connections and see which links Fuse has saved.',
  schedules: 'Choose what Fuse checks, how often it runs and which links it can accept.'
})[tab.value])
const openedConnections = ref(false)
watch(tab, v => { if (v === 'connections') openedConnections.value = true }, { immediate: true })
function switchTab(value: string) {
  void router.push({ name: 'discovery', query: value === 'connections' ? {} : { tab: value } })
}
const viewer = computed(() => JSON.stringify([store.currentUser?.id, store.isAdmin, store.userPermissions, store.posturePermissions]))
const { data, refetch: refresh, isPending: loading, isError: failed, isFetching: refreshing } = useQuery({
  queryKey: computed(() => ['discoveryBoard', viewer.value]),
  enabled: computed(() => canInspect.value && tab.value !== 'docker'),
  queryFn: ({ signal }) => client.discoveryBoard(signal),
  refetchInterval: computed(() => tab.value === 'queue' || tab.value === 'schedules' ? 20000 : false),
  gcTime: 0, retry: 1
})
const connections = computed(() => data.value ?? [])
const count = computed(() => failed.value ? 0 : connections.value.reduce((sum, c) => sum + pending(c), 0))
</script>
<style scoped>
@import '../styles/pages.css';
@import '../components/discovery/discovery.css';
.connections { display: grid; gap: 1rem; min-width: 0; grid-template-columns: minmax(0, 1fr); }
.tabs { color: var(--fuse-text-muted); border-bottom: 1px solid var(--fuse-panel-border); }
.tabs :deep(.q-tab) { padding: .45rem .85rem; }
.tabs :deep(.q-icon) { font-size: 20px; }
@media (max-width: 740px) {
  .tabs :deep(.q-tabs__content) { flex-wrap: wrap; }
  .tabs :deep(.q-tab) { flex: 1 0 48%; padding-inline: .25rem; }
  .tabs :deep(.q-tab__label) { font-size: .82rem; }
  .tabs :deep(.q-icon) { font-size: 17px; }
  .tabs :deep(.q-tab__content) { min-width: 0; }
  .page-header { flex-wrap: wrap; gap: .5rem; }
  .page-header .q-btn { padding-left: 0; }
  .page-header:has(.manage) { flex-wrap: nowrap; }
  .page-header:has(.manage) .subtitle, .manage-text { display: none; }
  .page-header .manage { min-width: 40px; padding: .4rem; }
  .page-container { gap: .65rem; padding-top: 1rem; }
}
</style>
