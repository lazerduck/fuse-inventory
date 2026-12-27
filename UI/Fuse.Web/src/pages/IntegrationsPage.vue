<template>
  <div class="page-container integrations-page">
    <div class="page-header">
      <h1>Integrations</h1>
      <div class="header-actions">
        <q-btn v-if="canReadReviews && store.hasPermission('integrationreviews:import')" flat no-caps icon="radar"
          label="Discovery" :to="{ name: 'discovery' }" />
        <q-btn-dropdown v-if="canViewAzure" flat no-caps label="Tools">
          <q-list>
            <q-item v-if="canReadReviews" clickable v-close-popup :to="{ name: 'integrationReviews' }">
              <q-item-section avatar><q-icon name="fact_check" /></q-item-section>
              <q-item-section>Integration reviews</q-item-section>
            </q-item>
            <q-item clickable v-close-popup :to="{ name: 'secretProviders' }">
              <q-item-section avatar><q-icon name="settings" /></q-item-section>
              <q-item-section>Azure settings</q-item-section>
            </q-item>
          </q-list>
        </q-btn-dropdown>
        <q-btn v-else-if="canReadReviews" flat no-caps icon="fact_check" label="Integration reviews"
          :to="{ name: 'integrationReviews' }" />
        <q-btn v-if="available.length" color="primary" no-caps icon="add" label="Add integration" @click="adding = true" />
      </div>
    </div>
    <q-linear-progress v-if="loading" indeterminate aria-label="Loading configured connections" />
    <div v-else-if="error" class="state-panel" role="alert">
      <p>Configured connections could not be loaded.</p>
      <q-btn no-caps outline color="primary" label="Retry" @click="attempt++" />
    </div>
    <section v-else aria-labelledby="connections-heading">
      <h2 id="connections-heading">Configured connections</h2>
      <div v-if="connections.length" class="connection-list">
        <router-link v-for="{ entry, kind } in connections" :key="kind.key + entry.id"
          :to="{ name: kind.route, query: { connection: entry.id, kind: kind.key } }" class="connection">
          <span class="service-icon"><q-icon :name="kind.icon" size="22px" /></span>
          <span class="connection-name">{{ entry.name }}</span>
          <span class="connection-type">{{ kind.name }}</span>
          <q-icon name="chevron_right" size="20px" aria-hidden="true" />
        </router-link>
      </div>
      <div v-else class="state-panel">
        <p>{{ readable.length ? 'No configured connections are visible to you.' : 'You do not have permission to view connections.' }}</p>
        <span v-if="available.length">Choose Add integration to connect a service.</span>
      </div>
    </section>

    <q-dialog v-model="adding">
      <q-card class="picker">
        <q-card-section class="picker-header">
          <h2>Choose an integration</h2>
          <q-btn flat round dense icon="close" aria-label="Close provider picker" v-close-popup />
        </q-card-section>
        <q-card-section class="picker-grid">
          <q-item v-for="kind in available" :key="kind.key" clickable
            :to="{ name: kind.route, query: { setup: kind.key } }" @click="adding = false">
            <q-item-section avatar><q-icon :name="kind.icon" /></q-item-section>
            <q-item-section>{{ kind.name }}</q-item-section>
          </q-item>
        </q-card-section>
      </q-card>
    </q-dialog>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { ConfiguredIntegration } from '../api/client'
import { useFuseStore } from '../stores/FuseStore'
import { useFuseClient } from '../composables/useFuseClient'
import { integrationProviders } from '../components/integrations/integrationProviders'

const store = useFuseStore()
const client = useFuseClient()
const readable = computed(() => integrationProviders.filter(p => store.hasPermission(p.permission + ':read')))
const available = computed(() => readable.value.filter(p => store.hasPermission(p.permission + ':create')))
const canReadReviews = computed(() => store.hasPermission('integrationreviews:read'))
const canViewAzure = computed(() => store.hasPermission('secretproviders:read'))
const adding = ref(false)
const entries = ref<ConfiguredIntegration[]>([])
const loading = ref(false)
const error = ref(false)
const attempt = ref(0)
const connections = computed(() => entries.value.flatMap(entry => {
  const kind = readable.value.find(p => p.key === entry.provider)
  return kind && entry.id ? [{ entry, kind }] : []
}))

watch([readable, () => store.currentUser?.id, attempt], async (_, __, onCleanup) => {
  const controller = new AbortController()
  onCleanup(() => controller.abort())
  entries.value = []
  error.value = false
  adding.value = false
  loading.value = readable.value.length > 0
  if (!loading.value) return
  try {
    const result = await client.integrationsList(controller.signal)
    if (!controller.signal.aborted) entries.value = result
  } catch {
    if (!controller.signal.aborted) error.value = true
  } finally {
    if (!controller.signal.aborted) loading.value = false
  }
}, { immediate: true })
</script>

<style scoped>
@import '../styles/pages.css';

.header-actions, .picker-header { display: flex; align-items: center; flex-wrap: wrap; gap: .5rem; }
.integrations-page h2, .picker h2 { margin: 0; font-weight: 600; font-size: 1.2rem; line-height: 1.5; }
.integrations-page section h2 { margin: 0 0 1rem; }
.connection-list, .state-panel, .picker .q-item { border: 1px solid var(--fuse-panel-border); border-radius: 8px; }
.connection-list, .state-panel { background: var(--fuse-card-bg); }
.connection { display: grid; grid-template-columns: auto minmax(0, 1fr) minmax(8rem, .4fr) auto; gap: 1rem; align-items: center;
  padding: 1rem 1.25rem; color: var(--fuse-text); text-decoration: none; }
.connection + .connection { border-top: 1px solid var(--fuse-panel-border); }
.connection:hover, .connection:focus-visible { background: var(--fuse-hover-bg); }
.service-icon { color: var(--q-primary); background: var(--fuse-hover-bg); border-radius: 8px; display: grid; place-items: center; width: 40px; height: 40px; }
.connection-name { font-size: 1rem; font-weight: 600; overflow-wrap: anywhere; }
.connection-type, .connection > .q-icon, .state-panel span { color: var(--fuse-text-muted); }
.state-panel { padding: 1.5rem; }
.state-panel p { margin: 0; }
.state-panel .q-btn { margin-top: .75rem; }
.picker { width: min(36rem, 94vw); background: var(--fuse-card-bg); color: var(--fuse-text); }
.picker-header { justify-content: space-between; }
.picker-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: .5rem; padding-top: 0; }
.picker-grid .q-item__section--avatar { min-width: 34px; color: var(--q-primary); }
@media (max-width: 600px) {
  .integrations-page .page-header { align-items: flex-start; flex-direction: column; gap: .75rem; }
  .connection { grid-template-columns: auto minmax(0, 1fr) auto; column-gap: .75rem; row-gap: .15rem; }
  .service-icon, .connection > .q-icon { grid-row: span 2; }
  .connection-type { grid-column: 2; grid-row: 2; }
}
@media (max-width: 400px) { .picker-grid { grid-template-columns: 1fr; } }
</style>
