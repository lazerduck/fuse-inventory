<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Discovery</h1>
        <p class="subtitle">Compare live observations with inventory and review changes before saving.</p>
      </div>
      <q-btn v-if="docker" flat no-caps icon="devices" label="Registered devices" :to="{ name: 'registeredDevices' }" />
      <q-btn v-else-if="canInspect" flat no-caps icon="cloud_sync" label="Manage connections" :to="{ name: 'integrations' }" />
    </div>
    <q-tabs v-if="canInspect && canSeeDocker" align="left" no-caps inline-label dense active-color="primary"
      :model-value="docker ? 'docker' : 'connections'" @update:model-value="switchTab" class="tabs">
      <q-tab name="connections" label="Connections" icon="cloud_sync" />
      <q-tab name="docker" label="Docker workloads" icon="view_in_ar" />
    </q-tabs>
    <div v-if="canInspect && openedConnections" v-show="!docker" class="connections">
      <ConnectionDiscovery :key="viewer" />
    </div>
    <DockerDiscovery v-if="docker" :key="viewer" />
    <p v-else-if="!canInspect" role="status">You do not have permission to discover connections or Docker workloads.</p>
  </div>
</template>
<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useFuseStore } from '../stores/FuseStore'
import ConnectionDiscovery from '../components/discovery/ConnectionDiscovery.vue'
import DockerDiscovery from '../components/discovery/DockerDiscovery.vue'

const store = useFuseStore()
const router = useRouter()
const route = useRoute()
const canInspect = computed(() => store.hasPermission('integrationreviews:read') && store.hasPermission('integrationreviews:import'))
const canSeeDocker = computed(() => store.hasPermission('platforms:read') && store.hasPermission('application:read'))
const docker = computed(() => canSeeDocker.value && (!canInspect.value || route.query.tab === 'docker'))
const openedConnections = ref(!docker.value)
watch(docker, v => { if (!v) openedConnections.value = true })
function switchTab(value: string) {
  void router.push({ name: 'discovery', query: value === 'docker' ? { tab: 'docker' } : {} })
}
const viewer = computed(() => JSON.stringify([store.currentUser?.id, store.isAdmin, store.userPermissions, store.posturePermissions]))
</script>
<style scoped>
@import '../styles/pages.css';
.connections { display: grid; gap: 1rem; min-width: 0; grid-template-columns: minmax(0, 1fr); }
.tabs { color: var(--fuse-text-muted); border-bottom: 1px solid var(--fuse-panel-border); }
.tabs :deep(.q-tab) { padding: .45rem .85rem; }
.tabs :deep(.q-icon) { font-size: 20px; }
@media (max-width: 440px) {
  .tabs :deep(.q-tab) { padding-inline: .35rem; }
  .tabs :deep(.q-tab__label) { font-size: .81rem; }
}
</style>
