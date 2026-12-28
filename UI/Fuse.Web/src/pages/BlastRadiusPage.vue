<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1 class="page-title">
          <q-icon name="crisis_alert" color="negative" size="2rem" class="q-mr-sm vertical-middle" />
          Blast Radius Preview
        </h1>
        <p class="subtitle">Simulate the failure of a resource and visualise the downstream impact across your inventory.</p>
      </div>
    </div>

    <!-- Resource Selector Card -->
    <q-card class="content-card">
      <q-card-section>
        <div class="text-subtitle1 text-weight-medium">Simulate a Failure</div>
        <div class="text-caption text-grey-7">Select a resource type and then the specific resource to analyse its blast radius.</div>
      </q-card-section>
      <q-separator />
      <q-card-section>
        <div class="selector-layout">
          <div>
            <div class="text-caption text-grey-7 q-mb-sm text-weight-medium">Resource Type</div>
            <div class="row q-gutter-sm flex-wrap">
              <q-btn
                v-for="kindOpt in kindOptions"
                :key="kindOpt.value"
                :label="kindOpt.label"
                :icon="kindOpt.icon"
                :color="selectedKind === kindOpt.value ? 'primary' : 'grey-6'"
                :flat="selectedKind !== kindOpt.value"
                :unelevated="selectedKind === kindOpt.value"
                dense
                size="sm"
                class="kind-btn"
                @click="selectKind(kindOpt.value)"
              />
            </div>
          </div>

          <div v-if="selectedKind" class="q-mt-md">
            <q-select
              v-model="selectedId"
              :label="selectedKindLabel + ' to simulate failure'"
              outlined
              dense
              emit-value
              map-options
              :options="filteredResourceOptions"
              :loading="isLoadingAny"
              use-input
              input-debounce="200"
              clearable
              @filter="onResourceFilter"
            >
              <template #no-option>
                <q-item>
                  <q-item-section class="text-grey">No resources found</q-item-section>
                </q-item>
              </template>
              <template #option="scope">
                <q-item v-bind="scope.itemProps">
                  <q-item-section avatar>
                    <q-icon :name="selectedKindIcon" color="grey-6" size="1.2rem" />
                  </q-item-section>
                  <q-item-section>
                    <q-item-label>{{ scope.opt.label }}</q-item-label>
                    <q-item-label v-if="scope.opt.caption" caption>{{ scope.opt.caption }}</q-item-label>
                  </q-item-section>
                </q-item>
              </template>
            </q-select>
            <div v-if="selectedResource && !unavailable" class="selection-context">
              <span>{{ selectedResource.caption }}</span>
              <q-btn dense flat no-caps icon="account_tree" color="primary" label="Explore relationships"
                :to="{ name: 'relationships', query: { focus: selectedResource.key } }" />
            </div>
          </div>
        </div>
      </q-card-section>
    </q-card>

    <q-banner v-if="invalidSelection" class="bg-orange-1 text-dark" role="alert">
      This resource link is invalid. Select a resource to check its impact.
    </q-banner>
    <q-banner v-else-if="unavailable" class="bg-orange-1 text-dark" role="alert">
      Impact unavailable. Could not load inventory relationships.
      <template #action>
        <q-btn flat label="Retry" :loading="isLoadingAny" @click="inventory.refetch()" />
      </template>
    </q-banner>
    <q-banner v-else-if="selectedId && isLoadingAny" role="status">
      <q-spinner class="q-mr-sm" /> Checking dependencies…
    </q-banner>
    <q-banner v-else-if="selectedId && !selectedResource" class="bg-orange-1 text-dark" role="alert">
      {{ selectedKindLabel }} not found. Select a different resource to check its impact.
    </q-banner>
    <q-card v-else-if="!selectedId" class="content-card">
      <q-card-section class="flex flex-center column q-pa-xl text-center">
        <q-icon name="crisis_alert" size="96px" color="grey-4" />
        <div class="text-h6 text-grey-6 q-mt-lg">Select a resource above to analyse its blast radius</div>
        <div class="text-body2 text-grey-5 q-mt-sm" style="max-width: 480px">
          Choose which resource type failed and then pick the specific resource. The system will
          show you every application instance that would be directly or indirectly affected.
        </div>
      </q-card-section>
    </q-card>

    <q-banner v-else-if="blastRadius?.total === 0 && (incomplete || inventory.data.value?.warnings?.length)" class="coverage-note" role="status">
      No affected instances found in visible relationships. Some records are inaccessible or could not be resolved.
    </q-banner>
    <!-- No impact state -->
    <q-card v-else-if="blastRadius && blastRadius.total === 0" class="content-card">
      <q-card-section class="flex flex-center column q-pa-xl text-center">
        <q-icon name="check_circle_outline" size="96px" color="positive" />
        <div class="text-h6 text-positive q-mt-lg">No Impact Detected</div>
        <div class="text-body2 text-grey-7 q-mt-sm" style="max-width: 480px">
          If <strong>{{ blastRadius.failedResourceName }}</strong> failed, no downstream application
          instances appear to be affected based on currently documented dependencies.
        </div>
      </q-card-section>
    </q-card>

    <!-- Results -->
    <template v-else-if="blastRadius && blastRadius.total > 0">
      <q-banner v-if="incomplete || inventory.data.value?.warnings?.length" dense class="coverage-note" role="status">
        Results are limited to visible, resolved relationships. Other dependencies may exist.
      </q-banner>
      <!-- Impact Summary Banner -->
      <q-card class="content-card blast-summary-card">
        <q-card-section class="blast-summary-section">
          <div class="blast-summary-headline">
            <q-icon name="crisis_alert" color="negative" size="2.5rem" class="q-mr-md" />
            <div>
              <div class="text-h5 text-weight-bold">
                If <span class="text-negative">{{ blastRadius.failedResourceName }}</span> failed&hellip;
              </div>
              <div class="text-caption text-grey-7 q-mt-xs">
                {{ blastRadius.total }} application instance{{ blastRadius.total !== 1 ? 's' : '' }} may be affected
              </div>
            </div>
          </div>
          <div class="blast-summary-stats">
            <div class="blast-stat-box blast-stat-direct">
              <div class="blast-stat-number">{{ blastRadius.directlyAffected.length }}</div>
              <div class="blast-stat-label">Directly Affected</div>
            </div>
            <q-icon name="add" color="grey-5" size="1.5rem" class="self-center" />
            <div class="blast-stat-box blast-stat-indirect">
              <div class="blast-stat-number">{{ blastRadius.indirectlyAffected.length }}</div>
              <div class="blast-stat-label">Indirectly Affected</div>
            </div>
            <q-icon name="drag_handle" color="grey-5" size="1.5rem" class="self-center" />
            <div class="blast-stat-box blast-stat-total">
              <div class="blast-stat-number">{{ blastRadius.total }}</div>
              <div class="blast-stat-label">Total</div>
            </div>
          </div>
        </q-card-section>
      </q-card>

      <!-- Directly Affected -->
      <q-card v-if="blastRadius.directlyAffected.length > 0" class="content-card">
        <q-card-section class="affected-section-header">
          <div class="row items-center no-wrap">
            <q-icon name="report_problem" color="negative" size="1.6rem" class="q-mr-sm" />
            <div>
              <div class="text-subtitle1 text-weight-medium">Directly Affected</div>
              <div class="text-caption text-grey-7">These instances directly depend on the failed resource.</div>
            </div>
          </div>
          <q-badge color="negative" rounded>
            {{ blastRadius.directlyAffected.length }}
          </q-badge>
        </q-card-section>
        <q-separator />
        <q-card-section>
          <div class="affected-grid">
            <div
              v-for="item in blastRadius.directlyAffected"
              :key="item.instanceId"
              class="affected-card affected-card--direct"
            >
              <div class="affected-card-header">
                <div class="affected-card-title">
                  <q-icon name="apps" color="negative" size="1.1rem" class="q-mr-xs" />
                  <span class="text-weight-medium">{{ item.appName }}</span>
                </div>
                <q-badge color="negative" outline label="Direct" />
              </div>
              <div class="affected-card-env text-caption text-grey-7">
                <q-icon name="cloud" size="0.9rem" class="q-mr-xs" />{{ item.envName }}
              </div>
              <div class="impact-label" :class="item.impact === 'Unavailable' ? 'text-negative' : 'text-warning'">
                <q-icon :name="item.impact === 'Unavailable' ? 'block' : 'warning_amber'" />
                <span>{{ item.impact }}</span>
              </div>
              <div class="affected-card-reasons">
                <div v-for="(reason, i) in item.reasons" :key="i" class="affected-reason">
                  <q-icon name="arrow_forward" size="0.85rem" color="negative" class="q-mr-xs flex-shrink-0" />
                  <span class="text-caption impact-path">{{ reason }}</span>
                </div>
              </div>
              <div class="affected-card-actions">
                <q-btn
                  flat
                  dense
                  size="sm"
                  icon="open_in_new"
                  label="View Instance"
                  color="primary"
                  :to="{ name: 'instanceEdit', params: { applicationId: item.appId, instanceId: item.instanceId } }"
                />
              </div>
            </div>
          </div>
        </q-card-section>
      </q-card>

      <!-- Indirectly Affected -->
      <q-card v-if="blastRadius.indirectlyAffected.length > 0" class="content-card">
        <q-card-section class="affected-section-header">
          <div class="row items-center no-wrap">
            <q-icon name="warning" color="warning" size="1.6rem" class="q-mr-sm" />
            <div>
              <div class="text-subtitle1 text-weight-medium">Indirectly Affected</div>
              <div class="text-caption text-grey-7">These instances depend on affected applications or hosted data stores.</div>
            </div>
          </div>
          <q-badge color="warning" rounded>
            {{ blastRadius.indirectlyAffected.length }}
          </q-badge>
        </q-card-section>
        <q-separator />
        <q-card-section>
          <div class="affected-grid">
            <div
              v-for="item in blastRadius.indirectlyAffected"
              :key="item.instanceId"
              class="affected-card affected-card--indirect"
            >
              <div class="affected-card-header">
                <div class="affected-card-title">
                  <q-icon name="apps" color="warning" size="1.1rem" class="q-mr-xs" />
                  <span class="text-weight-medium">{{ item.appName }}</span>
                </div>
                <q-badge color="warning" outline label="Indirect" />
              </div>
              <div class="affected-card-env text-caption text-grey-7">
                <q-icon name="cloud" size="0.9rem" class="q-mr-xs" />{{ item.envName }}
              </div>
              <div class="impact-label" :class="item.impact === 'Unavailable' ? 'text-negative' : 'text-warning'">
                <q-icon :name="item.impact === 'Unavailable' ? 'block' : 'warning_amber'" />
                <span>{{ item.impact }}</span>
              </div>
              <div class="affected-card-reasons">
                <div v-for="(reason, i) in item.reasons" :key="i" class="affected-reason">
                  <q-icon name="arrow_forward" size="0.85rem" color="warning" class="q-mr-xs flex-shrink-0" />
                  <span class="text-caption impact-path">{{ reason }}</span>
                </div>
              </div>
              <div class="affected-card-actions">
                <q-btn
                  flat
                  dense
                  size="sm"
                  icon="open_in_new"
                  label="View Instance"
                  color="primary"
                  :to="{ name: 'instanceEdit', params: { applicationId: item.appId, instanceId: item.instanceId } }"
                />
              </div>
            </div>
          </div>
        </q-card-section>
      </q-card>
    </template>
    <IntegrationFindings v-if="blastRadius && selectedId && (selectedKind==='DataStore' || selectedKind==='MessageBroker')" :target-id="selectedId" />
    <IntegrationFindings v-if="blastRadius && selectedId && selectedKind==='Application'" :instance-id="selectedId" />
  </div>
</template>

<script setup lang="ts">
import { matchesSearch, searchTerms } from '../utils/inventorySearch'
import IntegrationFindings from '../components/integrations/IntegrationFindings.vue'
import { ref, computed, watch } from 'vue'
import { useRoute } from 'vue-router'
import { ResourceType } from 'api/client'
import { useRelationships } from '../composables/useRelationships'
import { calculateBlastRadius, impactKind, type ResourceKind } from '../utils/blastRadius'

const route = useRoute()
const inventory = useRelationships()
const isLoadingAny = computed(() => inventory.isFetching.value || inventory.isPending.value)
const unavailable = computed(() => inventory.isError.value)
const readable = computed(() => inventory.data.value?.readableKinds ?? [])
const incomplete = computed(() => {
  const kinds = readable.value
  if (!kinds.includes(ResourceType.Instance)) return true
  if (selectedKind.value === 'Platform') return !kinds.includes(ResourceType.DataStore)
  if (['Account', 'Identity', 'SecretProvider'].includes(selectedKind.value ?? '')) {
    return ![ResourceType.DataStore, ResourceType.MessageBroker, ResourceType.External].every(k => kinds.includes(k)) ||
      selectedKind.value === 'SecretProvider' && !kinds.includes(ResourceType.Account)
  }
  return false
})
interface KindOption {
  label: string
  value: ResourceKind
  icon: string
}

const kinds: KindOption[] = [
  { label: 'Application Instance', value: 'Application', icon: 'apps' },
  { label: 'Data Store', value: 'DataStore', icon: 'storage' },
  { label: 'External Resource', value: 'External', icon: 'link' },
  { label: 'Platform', value: 'Platform', icon: 'dns' },
  { label: 'Message Broker', value: 'MessageBroker', icon: 'swap_horiz' },
  { label: 'Queue', value: 'Queue', icon: 'inbox' },
  { label: 'Topic', value: 'Topic', icon: 'podcasts' },
  { label: 'Subscription', value: 'Subscription', icon: 'subscriptions' },
  { label: 'Account', value: 'Account', icon: 'person' },
  { label: 'Identity', value: 'Identity', icon: 'badge' },
  { label: 'Secret Provider', value: 'SecretProvider', icon: 'key' }
]
const kindOptions = computed(() => kinds.filter(k => readable.value.some(r => impactKind(r) === k.value)))

const selectedKind = ref<ResourceKind | null>(null)
const selectedId = ref<string | null>(null)

const selectedKindLabel = computed(
  () => kinds.find((o) => o.value === selectedKind.value)?.label ?? 'Resource'
)
const selectedKindIcon = computed(
  () => kinds.find((o) => o.value === selectedKind.value)?.icon ?? 'help'
)

const invalidSelection = ref(false)
function selectKind(kind: ResourceKind) {
  invalidSelection.value = false
  if (selectedKind.value !== kind) {
    selectedKind.value = kind
    selectedId.value = null
    resourceFilterQuery.value = ''
  }
}

// ── Resource options ──────────────────────────────────────────────────────────
interface ResourceOption {
  label: string
  caption?: string
  key: string
  value: string
}

const resourceFilterQuery = ref('')

function onResourceFilter(val: string, update: (fn: () => void) => void) {
  resourceFilterQuery.value = val
  // Filtering is handled by filteredResourceOptions computed; notify q-select that filtering is done
  update(() => {})
}

const allResourceOptions = computed<ResourceOption[]>(() => {
  if (!selectedKind.value) return []

  const resources = inventory.data.value?.resources ?? []
  const labels = new Map(resources.map(r => [r.key, r.name]))
  const targets = new Map((inventory.data.value?.links ?? []).filter(l => l.type === 'AccountFor')
    .map(l => [l.source, labels.get(l.target)]))
  const topics = new Map((inventory.data.value?.links ?? []).filter(l => l.type === 'SubscriptionOf')
    .map(l => [l.source, labels.get(l.target)]))
  const options: ResourceOption[] = []
  for (const r of resources) {
    if (!r.id || !r.key || !r.kind || impactKind(r.kind) !== selectedKind.value) continue
    const channel = r.kind === 'Queue' || r.kind === 'Topic' || r.kind === 'Subscription'
    const host = channel ? labels.get('mb-' + r.parentId) : targets.get(r.key)
    const caption = [topics.get(r.key), host, r.environmentName].filter(Boolean).join(' · ')
    options.push({ label: r.name ?? r.id, caption, value: channel ? r.key : r.id, key: r.key })
  }
  return options.sort((a, b) => a.label.localeCompare(b.label))
})

const filteredResourceOptions = computed<ResourceOption[]>(() => {
  const terms = searchTerms(resourceFilterQuery.value)
  return allResourceOptions.value.filter(opt => matchesSearch(terms, [opt.label, opt.caption]))
})

// ── Pre-selection from query params ──────────────────────────────────────────
watch(
  () => [route.query.kind, route.query.id] as const,
  ([kind, id]) => {
    selectedKind.value = kinds.find(option => option.value === kind)?.value ?? null
    selectedId.value = selectedKind.value && typeof id === 'string' ? id : null
    invalidSelection.value = !!(kind || id) && !selectedKind.value
    resourceFilterQuery.value = ''
  },
  { immediate: true }
)

const selectedResource = computed(() => allResourceOptions.value.find(option => option.value === selectedId.value))
const blastRadius = computed(() => {
  const resource = selectedResource.value
  if (!resource || isLoadingAny.value || unavailable.value || !inventory.data.value) return null
  return calculateBlastRadius(resource.key, inventory.data.value)
})
</script>

<style scoped>
@import '../styles/pages.css';

.vertical-middle {
  vertical-align: middle;
}

.selector-layout {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.selection-context {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  justify-content: space-between;
  gap: .4rem;
  padding-top: .45rem;
  font-size: .84rem;
  color: var(--fuse-text-muted);
  overflow-wrap: anywhere;
}
.selection-context .q-btn { font-size: .82rem; }

.kind-btn {
  border-radius: 20px;
}

.impact-label { display: flex; gap: 5px; align-items: center; font-size: 0.82rem; font-weight: 600; }
.impact-path { overflow-wrap: anywhere; }
.coverage-note { border-radius: 10px; background: var(--fuse-status-drift-bg); color: var(--fuse-text); }
/* Summary banner */
.blast-summary-card {
  background: linear-gradient(135deg, rgba(var(--q-negative-rgb), 0.05), rgba(var(--q-warning-rgb), 0.05));
}

.blast-summary-section {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 1.5rem;
}

.blast-summary-headline {
  display: flex;
  align-items: center;
}

.blast-summary-stats {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  flex-wrap: wrap;
}

.blast-stat-box {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 0.75rem 1.25rem;
  border-radius: 10px;
  min-width: 90px;
}

.blast-stat-direct {
  background: rgba(var(--q-negative-rgb, 176, 0, 32), 0.1);
}

.blast-stat-indirect {
  background: rgba(var(--q-warning-rgb, 200, 150, 0), 0.1);
}

.blast-stat-total {
  background: rgba(var(--q-primary-rgb, 25, 118, 210), 0.1);
}

.blast-stat-number {
  font-size: 2rem;
  font-weight: 700;
  line-height: 1;
}

.blast-stat-label {
  font-size: 0.7rem;
  text-transform: uppercase;
  letter-spacing: 0.05em;
  color: var(--fuse-text-muted);
  margin-top: 0.25rem;
  text-align: center;
}

/* Section headers */
.affected-section-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

/* Affected cards grid */
.affected-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(280px, 1fr));
  gap: 1rem;
}

.affected-card {
  border-radius: 8px;
  padding: 1rem;
  border: 1px solid transparent;
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.affected-card--direct {
  background: rgba(var(--q-negative-rgb, 176, 0, 32), 0.04);
  border-color: rgba(var(--q-negative-rgb, 176, 0, 32), 0.2);
}

.affected-card--indirect {
  background: rgba(var(--q-warning-rgb, 200, 150, 0), 0.04);
  border-color: rgba(var(--q-warning-rgb, 200, 150, 0), 0.2);
}

.affected-card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
}

.affected-card-title {
  display: flex;
  align-items: center;
  font-size: 0.95rem;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.affected-card-env {
  display: flex;
  align-items: center;
}

.affected-card-reasons {
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
}

.affected-reason {
  display: flex;
  align-items: flex-start;
  gap: 0.15rem;
}

.affected-card-actions {
  margin-top: auto;
  padding-top: 0.25rem;
}

.flex-shrink-0 {
  flex-shrink: 0;
}
</style>
