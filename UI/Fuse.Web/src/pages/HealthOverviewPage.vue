<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Service Health</h1>
        <p class="subtitle">Current instance health and state changes from the last seven days.</p>
      </div>
      <div class="row items-center no-wrap">
        <q-chip v-if="provider" outline color="primary" icon="monitor_heart">{{ provider }}</q-chip>
        <q-btn v-if="overview" flat round icon="refresh" aria-label="Refresh service health"
          :loading="query.isFetching.value" @click="query.refetch()" />
      </div>
    </div>

    <q-banner v-if="store.securityPosture === null || query.isLoading.value" role="status">
      <q-spinner class="q-mr-sm" /> Loading service health…
    </q-banner>
    <q-banner v-else-if="!canRead" role="status">Service health access is not available.</q-banner>
    <q-banner v-else-if="provider === HealthCheckProvider.None" role="status">Health monitoring is off.</q-banner>
    <q-banner v-else-if="!overview" role="alert" class="unavailable" rounded>
      <template v-if="unavailableReason">
        {{ unavailableReason }}
        <router-link v-if="store.hasPermission('kumaintegrations:read')" to="/kuma-integrations">Configure Uptime Kuma</router-link>
      </template>
      <template v-else>Health data is unavailable. Check the connection and try again.</template>
      <template #action>
        <q-btn flat label="Retry" color="primary" :loading="retrying || query.isFetching.value" @click="retryOverview" />
      </template>
    </q-banner>

    <q-banner v-if="overview?.results?.some(row => row.failureCategory === 'kuma-unavailable')"
      role="alert" class="unavailable q-mb-md" rounded>
      Kuma metrics are unavailable for some services. Affected services show Unknown until the next successful check.
    </q-banner>

    <div v-if="overview" class="summary-grid q-mb-lg">
      <q-card v-for="item in summaries" :key="item.label" flat bordered class="summary-card">
        <q-card-section><div :class="`text-${item.color} text-h4`">{{ item.value }}</div><div class="fuse-text-muted">{{ item.label }}</div></q-card-section>
      </q-card>
    </div>

    <q-card v-if="overview" flat bordered>
      <q-card-section class="filters">
        <InventorySearch v-model="search" label="Search applications or instances" placeholder="Search applications or instances" />
        <q-select v-model="status" dense outlined clearable emit-value map-options :options="statusOptions" label="Status" />
        <q-select v-model="environment" dense outlined clearable emit-value map-options :options="environmentOptions" label="Environment" />
      </q-card-section>
      <q-separator />

      <div v-if="filtered.length" class="q-list q-list--separator">
        <q-expansion-item v-for="result in filtered" :key="result.instanceId"
          :label="monitorLabel(result)"
          @before-show="loadHistory(result.instanceId!)"
          @before-hide="closeHistory(result.instanceId!)"
          @vue:before-unmount="closeHistory(result.instanceId!)">
          <template #header>
            <q-item-section avatar><q-icon :name="stateIcon(result.state)" :color="stateColor(result.state)" size="28px" /></q-item-section>
            <q-item-section>
              <q-item-label>{{ result.applicationName }}</q-item-label>
              <q-item-label caption>{{ result.environmentName || 'Unknown environment' }} · {{ result.healthUrl }}</q-item-label>
            </q-item-section>
            <q-item-section side class="health-meta">
              <q-chip dense :color="stateColor(result.state)" text-color="white">{{ result.state }}</q-chip>
              <span class="text-caption fuse-text-muted">{{ observationTime(result) }}</span>
              <span v-if="result.durationMs != null" class="text-caption">{{ result.durationMs }} ms</span>
            </q-item-section>
          </template>
          <q-card flat class="details-panel">
            <q-card-section>
              <div v-if="result.failureCategory === 'pending'" class="fuse-text-muted">Waiting for the first check of this endpoint.</div>
              <div v-else-if="result.failureCategory === 'kuma-unavailable'" class="fuse-text-muted">
                Fuse could not read metrics. Check the Kuma connection for this environment.
              </div>
              <div v-else-if="result.failureCategory === 'monitor-not-found'" class="fuse-text-muted">
                Check that exactly one Kuma monitor matches this URL in this environment.
              </div>
              <div v-else class="details-grid">
                <div><b>HTTP status</b><br>{{ result.httpStatusCode ?? '—' }}</div>
                <div><b>Failure</b><br>{{ result.failureCategory ?? '—' }}</div>
                <div><b>Monitor</b><br>{{ result.monitorName ?? '—' }}</div>
              </div>
              <pre v-if="result.responseSummary" class="response">{{ result.responseSummary }}{{ result.responseTruncated ? '\n[truncated]' : '' }}</pre>
              <div class="text-subtitle2 q-mt-md q-mb-sm">State changes</div>
              <q-spinner v-if="historyLoading[result.instanceId!]" size="24px" />
              <q-banner v-else-if="historyFailed[result.instanceId!]" role="alert" rounded class="unavailable">
                State history is unavailable.
                <template #action>
                  <q-btn flat label="Retry" color="primary" @click="loadHistory(result.instanceId!)" />
                </template>
              </q-banner>
              <q-timeline v-else-if="histories[result.instanceId!]?.length" color="primary" layout="dense">
                <q-timeline-entry v-for="event in histories[result.instanceId!]" :key="event.id" :title="`${event.previousState} → ${event.state}`" :subtitle="formatDate(event.checkedAt)" :color="stateColor(event.state)">
                  <div v-if="event.failureCategory || event.httpStatusCode">{{ failureLabel(event.failureCategory) || `HTTP ${event.httpStatusCode}` }}</div>
                  <pre v-if="event.responseSummary" class="response">{{ event.responseSummary }}</pre>
                </q-timeline-entry>
              </q-timeline>
              <div v-else-if="histories[result.instanceId!]" class="fuse-text-muted">No state changes recorded.</div>
            </q-card-section>
          </q-card>
        </q-expansion-item>
      </div>
      <q-card-section v-else class="empty-state" role="status">
        <q-icon name="monitor_heart" size="40px" color="grey-5" />
        <div>{{ overview.results?.length ? 'No health results match these filters.' : 'No monitored instances.' }}</div>
        <q-btn v-if="overview.results?.length" flat no-caps color="primary" label="Clear filters"
          @click="search = ''; environment = null; status = null" />
      </q-card-section>
    </q-card>
  </div>
</template>

<script setup lang="ts">
import InventorySearch from '../components/inventory/InventorySearch.vue'
import { matchesSearch, searchTerms } from '../utils/inventorySearch'
import { computed, reactive, ref, watch } from 'vue'
import { Permission } from 'permissions'
import { useFuseStore } from '../stores/FuseStore'
import { HealthCheckProvider, InstanceHealthState, type InstanceHealthResult, type InstanceHealthTransition } from 'api/client'
import { useHealthMonitoring } from '../composables/useHealthMonitoring'
import { useFuseClient } from '../composables/useFuseClient'

const client = useFuseClient()
const query = useHealthMonitoring()
const store = useFuseStore()
const canRead = computed(() => store.hasPermission(Permission.ApplicationsRead))
const provider = computed(() => store.appSettings?.healthCheckProvider)
const overview = query.current
const retrying = ref(false)
const unavailableReason = computed(() => query.isSuccess.value && !query.data.value?.providerAvailable
  ? query.data.value?.unavailableReason : undefined)

async function retryOverview() {
  if (query.isEnabled.value) {
    await query.refetch()
    return
  }
  retrying.value = true
  try {
    await store.fetchStatus()
  } catch {
    // Keep the existing unavailable state and allow another attempt.
  } finally {
    retrying.value = false
  }
}

const search = ref('')
const status = ref<InstanceHealthState | null>(null)
const environment = ref<string | null>(null)
const histories = reactive<Record<string, InstanceHealthTransition[]>>({})
const historyLoading = reactive<Record<string, boolean>>({})
const historyFailed = reactive<Record<string, boolean>>({})

const summaries = computed(() => [
  { label: 'Healthy', value: overview.value?.healthy ?? '—', color: 'positive' },
  { label: 'Unhealthy', value: overview.value?.unhealthy ?? '—', color: 'negative' },
  { label: 'Unknown', value: overview.value?.unknown ?? '—', color: 'warning' },
  { label: 'Configured', value: overview.value?.results?.length ?? 0, color: 'primary' }
])
const statusOptions = Object.values(InstanceHealthState).map(value => ({ label: value, value }))
const environmentOptions = computed(() => [...new Map((overview.value?.results ?? []).map(x => [x.environmentId, { label: x.environmentName || 'Unknown', value: x.environmentId }])).values()])
const filtered = computed(() => {
  const terms = searchTerms(search.value)
  return (overview.value?.results ?? []).filter(x =>
    (!status.value || x.state === status.value) && (!environment.value || x.environmentId === environment.value) &&
    matchesSearch(terms, [monitorLabel(x)]))
})
function stateColor(state?: InstanceHealthState) { return state === InstanceHealthState.Healthy ? 'positive' : state === InstanceHealthState.Unhealthy ? 'negative' : 'warning' }
function stateIcon(state?: InstanceHealthState) { return state === InstanceHealthState.Healthy ? 'check_circle' : state === InstanceHealthState.Unhealthy ? 'cancel' : 'help' }
function formatDate(value?: Date) { return value ? new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'medium' }).format(value) : 'Pending' }

function failureLabel(category?: string) {
  if (category === 'kuma-unavailable') return 'Kuma metrics unavailable'
  if (category === 'monitor-not-found') return 'No matching Kuma monitor'
  return category
}

function observationTime(result: InstanceHealthResult) {
  if (result.failureCategory === 'monitor-not-found' || result.failureCategory === 'kuma-unavailable') return 'No reading'
  return formatDate(result.checkedAt)
}

// Quasar builds the accessible expand/collapse name from label, even when
// the visible header is supplied by a slot.
function monitorLabel(result: InstanceHealthResult) {
  return [
    result.applicationName, result.environmentName || 'Unknown environment', '·', result.healthUrl,
    result.state, observationTime(result), result.durationMs == null ? '' : result.durationMs + ' ms'
  ].filter(Boolean).join(' ')
}

// Refresh only expanded timelines after a successful overview refresh (manual or polled).
const openHistories = new Map<string, AbortController>()
watch(query.dataUpdatedAt, () => {
  for (const id of openHistories.keys()) void loadHistory(id)
}, { flush: 'post' })

function closeHistory(id: string) {
  openHistories.get(id)?.abort()
  openHistories.delete(id)
  delete histories[id]
  delete historyLoading[id]
  delete historyFailed[id]
}

async function loadHistory(id: string) {
  openHistories.get(id)?.abort()
  const request = new AbortController()
  openHistories.set(id, request)
  historyLoading[id] = true
  historyFailed[id] = false
  try {
    const changes = await client.healthMonitoringHistory(id, request.signal)
    if (!request.signal.aborted) histories[id] = changes
  } catch {
    if (!request.signal.aborted) historyFailed[id] = true
  } finally {
    if (!request.signal.aborted) historyLoading[id] = false
  }
}
</script>

<style scoped>
@import '../styles/pages.css';
.summary-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 1rem; }
.summary-card { text-align: center; }
.unavailable { background: var(--fuse-status-error-bg); color: var(--fuse-text); }
.unavailable a { color: inherit; }
.filters { display: grid; grid-template-columns: 2fr 1fr 1fr; gap: .75rem; }
.health-meta { flex-direction: row; align-items: center; gap: .75rem; }
.details-panel { background: var(--fuse-panel-bg); color: inherit; border-top: 1px solid var(--fuse-panel-border); }
.details-grid { display: grid; grid-template-columns: repeat(3, 1fr); gap: 1rem; }
.response { white-space: pre-wrap; overflow-wrap: anywhere; max-height: 220px; overflow: auto; padding: .75rem; border: 1px solid var(--fuse-panel-border); border-radius: 6px; background: var(--fuse-panel-bg); color: inherit; font-size: .78rem; }
.empty-state { min-height: 180px; display: grid; place-content: center; justify-items: center; gap: .5rem; color: var(--fuse-text-muted); }
@media (max-width: 700px) { .summary-grid { grid-template-columns: repeat(2, 1fr); } .filters, .details-grid { grid-template-columns: 1fr; } .health-meta { flex-direction: column; align-items: flex-end; gap: .15rem; } }
</style>
