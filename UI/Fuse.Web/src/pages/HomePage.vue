<template>
  <div class="dashboard-page">
    <section class="page-header">
      <div>
        <div class="dashboard-eyebrow">Your inventory</div>
        <h1>Estate overview</h1>
        <p class="subtitle">Operational health, documentation gaps, risks, and recent inventory changes.</p>
      </div>
      <q-btn flat round icon="refresh" :loading="isFetching" aria-label="Refresh dashboard" @click="refreshDashboard">
        <q-tooltip>Refresh dashboard</q-tooltip>
      </q-btn>
    </section>

    <q-banner v-if="errorMessage" role="alert" rounded class="bg-red-1 text-negative">
      <template #avatar><q-icon name="error" /></template>
      {{ errorMessage }} Some dashboard information may be unavailable.
    </q-banner>

    <section v-if="showEmptyApplications" aria-labelledby="empty-applications-title">
      <q-card flat bordered class="empty-applications">
        <q-card-section class="empty-applications-content">
          <q-avatar rounded size="44px" icon="apps" text-color="primary" aria-hidden="true" />
          <div>
            <h2 id="empty-applications-title">{{ canCreateApplication ? 'No applications yet' : 'No applications to show' }}</h2>
            <p v-if="canCreateApplication">Start with an application name. Add deployments and dependencies when they’re useful to you.</p>
            <p v-else>Applications you have access to will appear here when they’re added.</p>
            <div v-if="canCreateApplication || canImportInventory" class="empty-applications-actions">
              <q-btn v-if="canCreateApplication" unelevated no-caps color="primary" icon="add"
                label="Add an application" :to="{ name: 'applications', query: { create: '1' } }" />
              <q-btn v-if="canImportInventory" flat no-caps color="primary" icon="upload"
                label="Import inventory" :to="{ name: 'config' }" />
            </div>
          </div>
        </q-card-section>
      </q-card>
    </section>

    <section class="summary-grid" aria-label="Estate summary">
      <q-card v-for="summary in summaries" :key="summary.label" flat bordered class="summary-card">
        <component :is="summary.to ? 'router-link' : 'div'" :to="summary.to" class="summary-content">
          <q-avatar :text-color="summary.color" rounded size="42px"><q-icon :name="summary.icon" /></q-avatar>
          <div class="summary-copy">
            <div class="summary-value">{{ summary.value }}</div>
            <div class="summary-label">{{ summary.label }}</div>
            <div class="summary-detail">{{ summary.detail }}</div>
          </div>
          <q-icon v-if="summary.to" name="chevron_right" color="grey-6" />
        </component>
      </q-card>
    </section>

    <section class="dashboard-grid">
      <q-card flat bordered class="attention-card">
        <q-card-section class="card-heading">
          <div>
            <h2>Attention required</h2>
            <p>Items most likely to need action, ordered by severity.</p>
          </div>
          <q-chip v-if="attentionItems.length" color="negative" text-color="white" dense>{{ attentionItems.length }}</q-chip>
        </q-card-section>
        <q-separator />
        <q-list v-if="attentionItems.length" separator>
          <q-item v-for="item in visibleAttentionItems" :key="item.key" clickable :to="item.to">
            <q-item-section avatar><q-icon :name="item.icon" :color="item.color" size="26px" /></q-item-section>
            <q-item-section>
              <q-item-label>{{ item.title }}</q-item-label>
              <q-item-label caption>{{ item.detail }}</q-item-label>
            </q-item-section>
            <q-item-section side><q-chip dense outline :color="item.color">{{ item.label }}</q-chip></q-item-section>
          </q-item>
        </q-list>
        <q-card-section v-else-if="attentionLoading" class="empty-panel" role="status">
          <q-spinner color="primary" size="28px" /><span>Loading attention items…</span>
        </q-card-section>
        <q-card-section v-else-if="attentionIncomplete" class="empty-panel">
          <q-icon name="info_outline" size="28px" /><span>No alerts in the available data. Some checks are unavailable.</span>
        </q-card-section>
        <q-card-section v-else class="empty-panel">
          <q-icon name="check_circle" color="positive" size="36px" />
          <span>No current health, risk, or required documentation alerts.</span>
        </q-card-section>
        <q-card-actions v-if="attentionItems.length > ATTENTION_LIMIT" align="right">
          <q-btn flat color="primary" :label="showAllAttention ? 'Show less' : `Show all ${attentionItems.length}`" @click="showAllAttention = !showAllAttention" />
        </q-card-actions>
      </q-card>

      <q-card flat bordered class="activity-card">
        <q-card-section class="card-heading">
          <div><h2>Recent changes</h2><p>Latest changes across the inventory.</p></div>
          <q-btn v-if="canReadActivity" flat dense no-caps color="primary" label="View all" to="/activities" />
        </q-card-section>
        <q-separator />
        <q-list v-if="canReadActivity && !activityError && recentActivity.length" separator>
          <q-item v-for="item in recentActivity" :key="item.versionId">
            <q-item-section avatar><q-icon name="history" color="primary" /></q-item-section>
            <q-item-section>
              <q-item-label>{{ activityDescription(item) }}</q-item-label>
              <q-item-label caption>{{ item.userName || 'System' }} · {{ formatRelativeDate(item.timestamp) }}</q-item-label>
            </q-item-section>
          </q-item>
        </q-list>
        <q-card-section v-else class="empty-panel">
          <q-spinner v-if="activityLoading" color="primary" size="28px" />
          <q-icon v-else-if="hasUnexpectedActivityError" name="warning" color="warning" size="36px" />
          <q-icon v-else name="history" color="grey-5" size="36px" />
          <span>{{ activityPanelMessage }}</span>
        </q-card-section>
      </q-card>
    </section>

    <section class="explore-section">
      <div class="section-header">
        <div><h2>Explore inventory</h2><p>{{ inventorySummary }}</p></div>
        <q-btn flat dense no-caps :icon="explorerExpanded ? 'expand_less' : 'expand_more'" :label="explorerExpanded ? 'Hide explorer' : 'Show explorer'" @click="explorerExpanded = !explorerExpanded" />
      </div>

      <q-slide-transition>
        <div v-show="explorerExpanded" class="explorer-content">
          <div class="filters">
            <InventorySearch v-model="searchText" class="filter-control" label="Search inventory explorer"
              placeholder="Search names, URIs, platforms, tags…" />
            <q-select v-model="selectedEnvironments" dense outlined multiple emit-value map-options clearable :options="environmentOptions" class="filter-control" label="Environments" :display-value="environmentDisplay" />
            <q-select v-model="selectedItemTypes" dense outlined multiple emit-value map-options clearable :options="itemTypeOptions" class="filter-control" label="Item types" :display-value="itemTypeDisplay" />
          </div>

          <div v-if="isInventoryLoading" class="empty-panel"><q-spinner color="primary" size="36px" /><span>Loading inventory…</span></div>
          <div v-else-if="pagedInventoryItems.length" class="inventory-grid">
            <template v-for="item in pagedInventoryItems" :key="item.key">
              <InventoryInstanceCard v-if="item.type === 'instance'" :instance="item.data.instance" :application-id="item.data.applicationId" :application-name="item.data.applicationName" :application-icon="item.data.applicationIcon" :environment-name="item.data.environmentName" :platform-name="item.data.platformName" :dependency-formatter="formatDependencyLabel" />
              <InventoryDataStoreCard v-else-if="item.type === 'datastore'" :data-store="item.data.dataStore" :environment-name="item.data.environmentName" :platform-name="item.data.platformName" :tag-info-lookup="tagInfoLookup" />
              <InventoryExternalResourceCard v-else :external-resource="item.data.externalResource" :tag-info-lookup="tagInfoLookup" />
            </template>
          </div>
          <div v-else class="empty-panel"><q-icon name="search_off" color="grey-5" size="36px" /><span>{{ inventoryIncomplete ? 'Some inventory is unavailable. No matches in the available data.' : 'No inventory items match these filters.' }}</span>
            <q-btn v-if="searchText || selectedEnvironments?.length || selectedItemTypes?.length" flat no-caps color="primary" label="Clear filters" @click="searchText = ''; selectedEnvironments = []; selectedItemTypes = []" />
          </div>

          <q-pagination v-if="pageCount > 1" v-model="inventoryPage" :max="pageCount" :max-pages="7" boundary-numbers direction-links class="pagination" />
        </div>
      </q-slide-transition>
    </section>

  </div>
</template>

<script setup lang="ts">
import InventorySearch from '../components/inventory/InventorySearch.vue'
import { matchesSearch, searchTerms, tagNames } from '../utils/inventorySearch'
import { computed, ref, watch, type Ref } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import { HealthCheckProvider, InstanceHealthState, RiskImpact, RiskStatus, SecurityPosture, TargetKind, type ActivityFeedItem } from 'api/client'
import { Permission } from 'permissions'
import { useApplications } from '../composables/useApplications'
import { usePlatforms } from '../composables/usePlatforms'
import { useEnvironments } from '../composables/useEnvironments'
import { useExternalResources } from '../composables/useExternalResources'
import { useDataStores } from '../composables/useDataStores'
import { useTags } from '../composables/useTags'
import { useHealthMonitoring } from '../composables/useHealthMonitoring'
import { useActivityFeed } from '../composables/useActivityFeed'
import { useFuseClient } from '../composables/useFuseClient'
import InventoryInstanceCard from '../components/home/InventoryInstanceCard.vue'
import InventoryDataStoreCard from '../components/home/InventoryDataStoreCard.vue'
import InventoryExternalResourceCard from '../components/home/InventoryExternalResourceCard.vue'
import { getErrorMessage, isAuthOrPermissionError } from '../utils/error'
import { useFuseStore } from '../stores/FuseStore'
import { deploymentLabels, documentationIssues, issueText } from '../utils/documentationIssues'

type InventoryType = 'instance' | 'datastore' | 'external'
interface InventoryItem { key: string; type: InventoryType; name: string; searchText: string; data: any }
interface AttentionItem { key: string; severity: number; title: string; detail: string; label: string; icon: string; color: string; to: string }

const INVENTORY_PAGE_SIZE = 12
const ATTENTION_LIMIT = 6
const ALL_ITEM_TYPES: InventoryType[] = ['instance', 'datastore', 'external']
const client = useFuseClient()
const fuseStore = useFuseStore()

const searchText = ref('')
const selectedEnvironments = ref<string[] | null>([])
const selectedItemTypes = ref<InventoryType[] | null>([])
const inventoryPage = ref(1)
const explorerExpanded = ref(true)
const showAllAttention = ref(false)

const applicationsQuery = useApplications(() => fuseStore.hasPermission(Permission.ApplicationsRead))
const platformsQuery = usePlatforms(() => fuseStore.hasPermission(Permission.PlatformsRead))
const environmentsQuery = useEnvironments(() => fuseStore.hasPermission(Permission.EnvironmentsRead))
const externalResourcesQuery = useExternalResources(() => fuseStore.hasPermission(Permission.ExternalResourcesRead))
const dataStoresQuery = useDataStores(() => fuseStore.hasPermission(Permission.DataStoresRead))
const tagsQuery = useTags(() => fuseStore.hasPermission(Permission.TagsRead))
const healthQuery = useHealthMonitoring()
const completenessQuery = useQuery({ queryKey: ['applicationCompleteness'], queryFn: () => client.applicationHealth(), enabled: computed(() => fuseStore.hasPermission(Permission.ApplicationsRead)) })
const risksQuery = useQuery({ queryKey: ['risks'], queryFn: () => client.riskAll(), enabled: computed(() => fuseStore.hasPermission(Permission.RisksRead)) })
const { items: recentActivity, loading: activityLoading, error: activityError, errorStatus: activityErrorStatus, queryActivity } = useActivityFeed()

const canReadActivity = computed(() => {
  if (fuseStore.securityPosture === SecurityPosture.Unrestricted) return true
  return fuseStore.isLoggedIn && fuseStore.hasPermission(Permission.ActivityRead)
})
const canCreateApplication = computed(() => fuseStore.hasPermission(Permission.ApplicationsCreate))
const canImportInventory = computed(() => fuseStore.hasPermission(Permission.ConfigImport))
// A disabled query can still carry cached data. Only count a successful, permitted response.
function available<T>(query: { data: Ref<T | undefined>; isEnabled: Ref<boolean>; isSuccess: Ref<boolean>; failureReason: Ref<unknown> }) {
  return computed(() => query.isEnabled.value && query.isSuccess.value && !query.failureReason.value ? query.data.value : undefined)
}

const applications = available(applicationsQuery)
const risks = available(risksQuery)
const health = healthQuery.current
const environments = available(environmentsQuery)
const platforms = available(platformsQuery)
const externalResources = available(externalResourcesQuery)
const dataStores = available(dataStoresQuery)
const showEmptyApplications = computed(() => applications.value?.length === 0)
const instanceCount = computed(() => applications.value?.reduce((total, app) => total + (app.instances?.length ?? 0), 0))
const healthEndpointCount = computed(() => applications.value?.reduce((total, app) => total + (app.instances ?? []).filter(instance => !!instance.healthUri).length, 0))
const healthMonitoringEnabled = computed(() => !!fuseStore.appSettings && fuseStore.appSettings.healthCheckProvider !== HealthCheckProvider.None)
const requiredGapCount = computed(() => documentationGaps.value?.reduce((total, gap) => total + gap.count, 0))
const openHighRisks = computed(() => risks.value?.filter(r => ![RiskStatus.Closed, RiskStatus.Mitigated].includes(r.status!) && [RiskImpact.High, RiskImpact.Critical].includes(r.impact!)))

function missingDetail(label: string, enabled: boolean, loading: boolean) {
  if (fuseStore.securityPosture === null || loading) return 'Loading ' + label + '…'
  return enabled ? 'Data unavailable' : 'No access to ' + label
}

const summaries = computed(() => {
  const apps = applications.value?.length
  const riskCount = openHighRisks.value?.length
  const canReadApps = applicationsQuery.isEnabled.value
  const canReadRisks = risksQuery.isEnabled.value
  const appDetail = missingDetail('applications', canReadApps, applicationsQuery.isLoading.value)
  const observed = health.value
  const monitoringOff = fuseStore.appSettings?.healthCheckProvider === HealthCheckProvider.None
  return [
    { label: 'Applications', value: apps ?? '—', detail: apps === undefined ? appDetail : `${instanceCount.value} deployed instances`,
      icon: 'apps', color: apps === undefined ? 'grey-7' : 'primary', to: canReadApps ? '/applications' : undefined },
    monitoringOff
      ? { label: 'Health monitoring', value: 'Off', detail: apps === undefined ? appDetail : `${healthEndpointCount.value} of ${instanceCount.value} endpoints ready · Configure`,
        icon: 'monitor_heart', color: 'grey-7', to: '/appsettings' }
      : { label: 'Service health', value: observed?.unhealthy ?? '—',
        detail: observed ? `${observed.unknown} unknown · ${observed.healthy} healthy` : missingDetail('health', canReadApps, healthQuery.isLoading.value),
        icon: 'monitor_heart', color: !observed ? 'grey-7' : observed.unhealthy ? 'negative' : observed.unknown ? 'warning' : 'positive',
        to: canReadApps && healthMonitoringEnabled.value ? '/health' : undefined },
    { label: 'Required gaps', value: requiredGapCount.value ?? '—', detail: requiredGapCount.value === undefined
      ? missingDetail('documentation', canReadApps, completenessQuery.isLoading.value || applicationsQuery.isLoading.value)
      : `Missing fields across ${documentationGaps.value?.length} ${documentationGaps.value?.length === 1 ? 'record' : 'records'}`, icon: 'fact_check', color: requiredGapCount.value === undefined ? 'grey-7' : requiredGapCount.value ? 'warning' : 'positive',
      to: canReadApps ? '/insights/documentation-completeness' : undefined },
    { label: 'High risks', value: riskCount ?? '—', detail: riskCount === undefined
      ? missingDetail('risks', canReadRisks, risksQuery.isLoading.value) : 'Open high or critical risks',
      icon: 'warning', color: riskCount === undefined ? 'grey-7' : riskCount ? 'negative' : 'positive', to: canReadRisks ? '/risks' : undefined }
  ]
})

const documentationGaps = computed(() => {
  if (!fuseStore.hasPermission(Permission.ApplicationsRead) || !applications.value || !completenessQuery.data.value ||
      completenessQuery.error.value || completenessQuery.failureReason.value) return undefined
  const byApp = new Map(completenessQuery.data.value.map(item => [item.applicationId, item]))
  const gaps: Array<{ key: string; title: string; detail: string; to: string; count: number }> = []
  for (const app of applications.value) {
    if (!app.id) continue
    const name = app.name || 'Application'
    const appUrl = `/applications/${app.id}`
    const assessment = byApp.get(app.id)
    if (!assessment?.documentationGaps) return undefined
    const { application, instances } = documentationIssues(assessment)
    const names = deploymentLabels(app.instances, environmentLookup.value, platformLookup.value)
    if (application.required.length) gaps.push({ key: `docs-${app.id}`, title: name, detail: application.required.map(issueText).join(' · '), to: appUrl, count: application.required.length })
    for (const { instanceId, required } of instances) {
      if (!required.length) continue
      const environment = instanceId && names.get(instanceId)
      gaps.push({ key: `docs-${app.id}-${instanceId}`, title: `${name} — ${environment || 'Instance'}`,
        detail: required.map(issueText).join(' · '), to: instanceId ? `${appUrl}/instances/${instanceId}` : appUrl, count: required.length })
    }
  }
  return gaps
})

const attentionItems = computed<AttentionItem[]>(() => {
  const items: AttentionItem[] = []
  for (const result of health.value?.results ?? []) {
    if (result.state === InstanceHealthState.Healthy) continue
    items.push({ key: `health-${result.instanceId}`, severity: result.state === InstanceHealthState.Unhealthy ? 100 : 70, title: result.applicationName ?? 'Application instance', detail: `${result.environmentName || 'Unknown environment'} · ${result.state ?? 'Unknown health'}`, label: result.state === InstanceHealthState.Unhealthy ? 'Down' : 'Unknown', icon: result.state === InstanceHealthState.Unhealthy ? 'cancel' : 'help', color: result.state === InstanceHealthState.Unhealthy ? 'negative' : 'warning', to: '/health' })
  }
  for (const risk of openHighRisks.value ?? []) {
    items.push({ key: `risk-${risk.id}`, severity: risk.impact === RiskImpact.Critical ? 90 : 80, title: risk.title ?? 'Untitled risk', detail: `${risk.impact} impact · ${risk.status}`, label: risk.impact ?? 'Risk', icon: 'warning', color: risk.impact === RiskImpact.Critical ? 'negative' : 'deep-orange', to: risk.id ? `/risks/${risk.id}/edit` : '/risks' })
  }
  for (const gap of documentationGaps.value ?? []) items.push({ ...gap, severity: 50, label: 'Documentation', icon: 'description', color: 'warning' })
  return items.sort((a, b) => b.severity - a.severity || a.title.localeCompare(b.title))
})
const visibleAttentionItems = computed(() => showAllAttention.value ? attentionItems.value : attentionItems.value.slice(0, ATTENTION_LIMIT))
const attentionLoading = computed(() => [applicationsQuery, completenessQuery, healthQuery, risksQuery].some(query => query.isLoading.value))
const attentionIncomplete = computed(() => requiredGapCount.value === undefined || !risks.value ||
  !fuseStore.appSettings || (healthMonitoringEnabled.value && !health.value))

function makeLookup<T>(arr: T[] | undefined, getId: (item: T) => string | undefined, getLabel: (item: T) => string | undefined, fallback: string) {
  return (arr ?? []).reduce<Record<string, string>>((map, item) => { map[getId(item) ?? ''] = getLabel(item) ?? fallback; return map }, {})
}
const environmentLookup = computed(() => makeLookup(environments.value, e => e.id, e => e.name, 'Environment'))
const platformLookup = computed(() => makeLookup(platforms.value, p => p.id, p => p.displayName, 'Platform'))
const externalResourceLookup = computed(() => makeLookup(externalResources.value, r => r.id, r => r.name, 'External resource'))
const dataStoreLookup = computed(() => makeLookup(dataStores.value, s => s.id, s => s.name, 'Data store'))
const applicationLookup = computed(() => makeLookup(applications.value, a => a.id, a => a.name, 'Application'))
const tagInfoLookup = computed(() => tagsQuery.isEnabled.value && tagsQuery.isSuccess.value ? tagsQuery.tagInfoLookup.value : {})
const environmentOptions = computed(() => (environments.value ?? []).map(e => ({ label: e.name ?? 'Environment', value: e.id ?? '' })))
const itemTypeOptions = [{ label: 'Instances', value: 'instance' }, { label: 'Data Stores', value: 'datastore' }, { label: 'External Resources', value: 'external' }]
const environmentDisplay = computed(() => selectedEnvironments.value?.length ? `${selectedEnvironments.value.length} environment${selectedEnvironments.value.length === 1 ? '' : 's'}` : 'All environments')
const itemTypeDisplay = computed(() => selectedItemTypes.value?.length ? `${selectedItemTypes.value.length} item type${selectedItemTypes.value.length === 1 ? '' : 's'}` : 'All item types')

const filteredInventoryItems = computed<InventoryItem[]>(() => {
  const items: InventoryItem[] = []
  const types = selectedItemTypes.value?.length ? selectedItemTypes.value : ALL_ITEM_TYPES
  const envs = selectedEnvironments.value ?? []
  const tags = tagInfoLookup.value
  if (types.includes('instance')) for (const app of applications.value ?? []) for (const instance of app.instances ?? []) {
    if (envs.length && !envs.includes(instance.environmentId ?? '')) continue
    const environmentName = environmentLookup.value[instance.environmentId ?? ''] ?? 'Unknown'
    const platformName = platformLookup.value[instance.platformId ?? ''] ?? 'Unknown'
    const dependencies = (instance.dependencies ?? []).map(formatDependencyLabel).join(' ')
    items.push({ key: `instance-${app.id}-${instance.id}`, type: 'instance', name: `${app.name ?? 'Unknown'} — ${environmentName}`, searchText: [app.name, environmentName, platformName, instance.baseUri, instance.healthUri, instance.openApiUri, instance.version, dependencies, tagNames(instance.tagIds, tags)].join(' '), data: { instance, applicationId: app.id ?? '', applicationName: app.name ?? 'Unknown', applicationIcon: app.icon, environmentName, platformName } })
  }
  if (types.includes('datastore')) for (const store of dataStores.value ?? []) {
    if (envs.length && !envs.includes(store.environmentId ?? '')) continue
    const environmentName = environmentLookup.value[store.environmentId ?? ''] ?? 'Unknown'
    const platformName = platformLookup.value[store.platformId ?? ''] ?? 'Unknown'
    items.push({ key: `datastore-${store.id}`, type: 'datastore', name: store.name ?? 'Unknown', searchText: [store.name, store.description, store.connectionUri, store.kind, environmentName, platformName, tagNames(store.tagIds, tags)].join(' '), data: { dataStore: store, environmentName, platformName } })
  }
  if (types.includes('external')) for (const resource of externalResources.value ?? []) {
    items.push({ key: `external-${resource.id}`, type: 'external', name: resource.name ?? 'Unknown', searchText: [resource.name, resource.description, resource.resourceUri, tagNames(resource.tagIds, tags)].join(' '), data: { externalResource: resource } })
  }
  const terms = searchTerms(searchText.value)
  return items.filter(item => matchesSearch(terms, [item.searchText])).sort((a, b) => a.name.localeCompare(b.name))
})
const pageCount = computed(() => Math.ceil(filteredInventoryItems.value.length / INVENTORY_PAGE_SIZE))
const pagedInventoryItems = computed(() => filteredInventoryItems.value.slice((inventoryPage.value - 1) * INVENTORY_PAGE_SIZE, inventoryPage.value * INVENTORY_PAGE_SIZE))
watch([searchText, selectedEnvironments, selectedItemTypes], () => { inventoryPage.value = 1 }, { deep: true })

const inventoryQueries = [applicationsQuery, platformsQuery, environmentsQuery, externalResourcesQuery, dataStoresQuery, tagsQuery]
const isInventoryLoading = computed(() => fuseStore.securityPosture === null || inventoryQueries.some(query => query.isLoading.value))
const inventoryIncomplete = computed(() => inventoryQueries.some(query => !query.isEnabled.value || !query.isSuccess.value || !!query.failureReason.value))
const inventorySummary = computed(() => {
  if (isInventoryLoading.value) return 'Loading inventory…'
  if (inventoryIncomplete.value && !filteredInventoryItems.value.length) return 'Inventory incomplete'
  return filteredInventoryItems.value.length + ' matching items' + (inventoryIncomplete.value ? ' in available data' : '')
})
const isFetching = computed(() => inventoryQueries.some(query => query.isFetching.value) || healthQuery.isFetching.value || completenessQuery.isFetching.value || risksQuery.isFetching.value || activityLoading.value)
const hasUnexpectedActivityError = computed(() => !!activityError.value && activityErrorStatus.value !== 401 && activityErrorStatus.value !== 403)
const activityPanelMessage = computed(() => {
  if (fuseStore.securityPosture === null) return 'Checking access…'
  if (!canReadActivity.value || activityErrorStatus.value === 401 || activityErrorStatus.value === 403) return 'Activity access is not available.'
  if (activityLoading.value) return 'Loading recent changes…'
  if (hasUnexpectedActivityError.value) return 'Unable to load recent changes right now.'
  return 'No recent inventory changes.'
})
const errorMessage = computed(() => {
  const error = [...inventoryQueries, healthQuery, completenessQuery, risksQuery]
    .filter(query => query.isEnabled.value)
    // Vue Query sets error only after all retries. Show the first failed read while recovery is in progress.
    .map(query => query.error.value ?? query.failureReason.value)
    .find(candidate => !!candidate && !isAuthOrPermissionError(candidate))
  return error ? getErrorMessage(error, 'Unable to load dashboard data.') : null
})

function formatDependencyLabel(dependency: { targetKind?: TargetKind | null; targetId?: string | null }) {
  if (!dependency.targetKind || !dependency.targetId) return 'Dependency'
  if (dependency.targetKind === TargetKind.Application) {
    for (const app of applications.value ?? []) {
      const instance = app.instances?.find(i => i.id === dependency.targetId)
      if (instance) return `${app.name ?? 'Application'} — ${environmentLookup.value[instance.environmentId ?? ''] ?? 'Unknown'}`
    }
    return applicationLookup.value[dependency.targetId] ?? 'Application'
  }
  if (dependency.targetKind === TargetKind.DataStore) return dataStoreLookup.value[dependency.targetId] ?? 'Data store'
  if (dependency.targetKind === TargetKind.External) return externalResourceLookup.value[dependency.targetId] ?? 'External resource'
  if (dependency.targetKind === TargetKind.MessageBroker) return `Message broker (${dependency.targetId})`
  return `Unknown (${dependency.targetKind})`
}
function activityDescription(item: ActivityFeedItem) { return item.changeDescription || `${String(item.entityType ?? 'Inventory')} ${String(item.action ?? 'changed').toLowerCase()}` }
function formatRelativeDate(value?: Date) {
  if (!value) return 'Recently'
  const seconds = Math.round((value.getTime() - Date.now()) / 1000)
  const formatter = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' })
  if (Math.abs(seconds) < 3600) return formatter.format(Math.round(seconds / 60), 'minute')
  if (Math.abs(seconds) < 86400) return formatter.format(Math.round(seconds / 3600), 'hour')
  return formatter.format(Math.round(seconds / 86400), 'day')
}
async function refreshDashboard() {
  await Promise.all([...inventoryQueries, healthQuery, completenessQuery, risksQuery].filter(query => query.isEnabled.value).map(query => query.refetch()))
  if (canReadActivity.value) await queryActivity({ page: 1, pageSize: 5 })
}
watch(canReadActivity, allowed => {
  if (allowed) void queryActivity({ page: 1, pageSize: 5 })
}, { immediate: true })
</script>

<style scoped>
.dashboard-eyebrow { font-size: .68rem; font-weight: 700; text-transform: uppercase; letter-spacing: .14em; color: var(--fuse-text-muted); margin-bottom: .6rem; }
.dashboard-page { container-type: inline-size; padding: 1.5rem clamp(1.25rem, 3vw, 2.5rem); display: flex; flex-direction: column; gap: 1.5rem; max-width: 1440px; margin: 0 auto; }
.page-header, .section-header, .card-heading { display: flex; justify-content: space-between; align-items: center; gap: 1rem; }
h1 { font-size: 2rem; line-height: 1.25; letter-spacing: -.035em; margin: 0 0 .375rem; font-weight: 600; }
h2 { font-size: 1.15rem; margin: 0; font-weight: 600; }
.subtitle, .section-header p, .card-heading p { margin: .25rem 0 0; color: var(--fuse-text-muted); }
.empty-applications { border-radius: 5px; }
.empty-applications-content { display: flex; align-items: flex-start; gap: .875rem; padding: clamp(1rem, 3vw, 1.5rem); }
.empty-applications-content > .q-avatar { flex: none; background: color-mix(in srgb, var(--q-primary) 9%, transparent); }
.empty-applications-content h2 { line-height: 1.35; }
.empty-applications-content p { margin: .35rem 0 0; color: var(--fuse-text-muted); }
.empty-applications-actions { display: flex; flex-wrap: wrap; gap: .5rem; margin-top: 1rem; }
.summary-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: .875rem; }
.summary-card { border-radius: 5px; transition: border-color .2s ease; }
.summary-card:hover { border-color: var(--q-primary); }
.summary-content { padding: 18px 14px; color: inherit; text-decoration: none; display: flex; align-items: center; gap: .75rem; }
.summary-copy { flex: 1; min-width: 0; }
.summary-value { font-size: 2rem; font-weight: 650; line-height: 1.1; }
.summary-label { font-weight: 500; }
.summary-detail { color: var(--fuse-text-muted); font-size: .75rem; line-height: 1.5; margin-top: 4px; }
.dashboard-grid { display: grid; grid-template-columns: minmax(0, 3fr) minmax(320px, 2fr); gap: 1rem; align-items: start; }
.attention-card, .activity-card, .explore-section { min-width: 0; border-radius: 5px; }
.attention-card, .activity-card { overflow-wrap: anywhere; }
.card-heading > div { min-width: 0; }
.card-heading { padding: 1rem; }
.card-heading > .q-btn, .card-heading > .q-chip { flex-shrink: 0; }
.empty-panel { min-height: 130px; display: flex; flex-direction: column; justify-content: center; align-items: center; text-align: center; gap: .6rem; color: var(--fuse-text-muted); }
.explore-section { border: 1px solid var(--fuse-panel-border); padding: 1rem; }
.explorer-content { padding-top: 1rem; }
.filters { display: grid; grid-template-columns: minmax(280px, 2fr) 1fr 1fr; gap: .625rem; margin-bottom: 1rem; }
.inventory-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 1rem; }
.pagination { justify-content: center; margin-top: 1rem; }
@container (max-width: 950px) { .summary-grid { grid-template-columns: repeat(2, 1fr); } .inventory-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
@container (max-width: 800px) { .dashboard-grid { grid-template-columns: 1fr; } .filters { grid-template-columns: 1fr; } }
@media (max-width: 600px) { .summary-grid, .inventory-grid { grid-template-columns: 1fr; } .dashboard-page { container-type: inline-size; padding: 1rem; } }
</style>
