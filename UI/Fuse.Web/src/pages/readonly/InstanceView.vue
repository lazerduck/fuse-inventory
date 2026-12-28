<template>
  <ReadOnlyShell
    :relationship-key="`appi-${id}`"
    :title="pageTitle"
    :description="application?.description"
    :resource-label="environment?.name || 'Instance'"
    :parent-links="parentLinks"
    layout="stacked"
    :higher="higherContext"
    :lower="lowerContext"
  >
    <!-- Loading state -->
    <div v-if="isLoading" class="instance-loading">
      <q-spinner color="primary" size="48px" />
      <p>Loading instance...</p>
    </div>

    <div v-else-if="applicationsError" class="instance-error" role="alert">
      <q-icon name="error_outline" size="48px" color="negative" />
      <h2>Unable to load instance</h2>
      <p>{{ getErrorMessage(applicationsError, 'The application inventory could not be loaded.') }}</p>
      <q-btn flat label="Retry" icon="refresh" @click="retryApplications()" />
    </div>

    <!-- Error state: Instance not found -->
    <div v-else-if="!instance" class="instance-error">
      <q-icon name="error_outline" size="48px" color="negative" />
      <h2>Instance Not Found</h2>
      <p>The instance with ID <code>{{ id }}</code> could not be found.</p>
      <q-btn flat label="Back to Search" icon="arrow_back" @click="goBack" />
    </div>

    <!-- Instance details -->
    <div v-else class="instance-details">
      <section class="essentials" aria-labelledby="instance-essentials">
        <h2 id="instance-essentials" class="group-heading">Instance essentials</h2>
        <div class="essential-cards">
          <InstanceCredentials v-if="application?.id && hasConfiguredApiKey"
            class="essential-credentials" :application-id="application.id" :instance-id="id"
            :instance-name="instanceDisplayName" :binding="instance.apiKey" :providers="secretProvidersData" />
          <section v-else class="essential-card" aria-label="Credentials">
            <h3 class="section-subtitle"><q-icon name="vpn_key" color="primary" size="20px" />Credentials</h3>
            <p class="empty-value q-ma-none">No API key configured.</p>
          </section>
          <section class="essential-card configuration-card" aria-label="App Configuration">
            <h3 class="section-subtitle">
              <q-icon name="settings_suggest" color="primary" size="20px" />
              App Configuration
            </h3>
            <div v-if="!instance.appConfigurationProviderId" class="empty-value">
              No App Configuration association configured for this instance.
            </div>
            <div v-else class="url-list">
              <div class="url-item">
                <span class="url-label">Integration</span>
                <span class="url-value">{{ appConfigurationProviderName }}</span>
              </div>
              <div class="url-item">
                <span class="url-label">Key filter</span>
                <span class="url-value">{{ appConfigurationKeySuffixDisplay }}</span>
              </div>

              <p v-if="!canReadAppConfiguration" class="empty-value q-mb-none">App Configuration values are unavailable with your permissions.</p>
              <q-btn
                v-else
                outline
                no-caps
                dense
                color="primary"
                :icon="isAppConfigurationExpanded ? 'expand_less' : 'expand_more'"
                :label="isAppConfigurationExpanded ? 'Hide Configuration' : 'Show Configuration'"
                :aria-expanded="isAppConfigurationExpanded"
                @click="isAppConfigurationExpanded = !isAppConfigurationExpanded"
              />

              <div v-if="isAppConfigurationExpanded && canReadAppConfiguration" class="q-mt-sm">
                <div v-if="isAppConfigurationLoading" class="empty-value">Loading configuration…</div>
                <div v-else-if="appConfigurationError" class="empty-value text-negative">{{ appConfigurationError }}</div>
                <div v-else-if="filteredAppConfigurationEntries.length === 0" class="empty-value">
                  No matching App Configuration entries found.
                </div>
                <q-list v-else bordered separator class="identity-list config-entries">
                  <q-item v-for="entry in filteredAppConfigurationEntries" :key="`${entry.key}:${entry.label ?? ''}`">
                    <q-item-section>
                      <q-item-label>{{ entry.key }}</q-item-label>
                      <q-item-label caption>
                        {{ entry.label || 'No label' }}
                        <span v-if="entry.isKeyVaultReference"> · Key Vault reference</span>
                      </q-item-label>
                    </q-item-section>
                    <q-item-section side top>
                      <SecretReferenceButton v-if="entry.isKeyVaultReference && entry.key && appConfigurationProviderId && store.hasPermission('secretproviders:read')"
                        :provider="appConfigurationProviderId" :name="entry.key" :label="entry.label ?? undefined" from-config />
                      <q-item-label caption>{{ formatAppConfigurationEntryValue(entry.value) }}</q-item-label>
                      <q-item-label v-if="entry.lastModified" caption>Updated {{ formatDate(entry.lastModified) }}</q-item-label>
                    </q-item-section>
                  </q-item>
                </q-list>
              </div>
            </div>
          </section>
        </div>
        <InstanceAccess v-if="application?.id && showAccess" :access="access" :application-id="application.id" :instance-id="id" readonly />
      </section>

      <!-- URLs -->
      <section v-if="hasUrls" class="detail-section">
        <h3 class="section-subtitle">
          <q-icon name="link" size="20px" />
          URLs
        </h3>
        <div class="url-list">
          <div v-if="instance.baseUri" class="url-item">
            <span class="url-label">Base URL</span>
            <a :href="instance.baseUri" target="_blank" rel="noopener" class="url-value">
              {{ instance.baseUri }}
              <q-icon name="open_in_new" size="14px" />
            </a>
          </div>
          <div v-if="instance.healthUri" class="url-item">
            <span class="url-label">Health URL</span>
            <a :href="instance.healthUri" target="_blank" rel="noopener" class="url-value">
              {{ instance.healthUri }}
              <q-icon name="open_in_new" size="14px" />
            </a>
          </div>
          <div v-if="instance.openApiUri" class="url-item">
            <span class="url-label">OpenAPI URL</span>
            <a :href="instance.openApiUri" target="_blank" rel="noopener" class="url-value">
              {{ instance.openApiUri }}
              <q-icon name="open_in_new" size="14px" />
            </a>
          </div>
        </div>
      </section>

      <!-- Platform -->
      <section v-if="platformName" class="detail-section">
        <h3 class="section-subtitle">
          <q-icon name="computer" size="20px" />
          Platform
        </h3>
        <router-link
          v-if="instance.platformId"
          :to="`/view/platform/${instance.platformId}`"
          class="platform-link"
        >
          {{ platformName }}
          <q-icon name="chevron_right" size="16px" />
        </router-link>
        <p v-else class="section-value">{{ platformName }}</p>
      </section>

      <!-- Version -->
      <section v-if="instance.version" class="detail-section">
        <h3 class="section-subtitle">
          <q-icon name="new_releases" size="20px" />
          Version
        </h3>
        <p class="section-value">{{ instance.version }}</p>
      </section>

      <!-- Identities -->
      <section class="detail-section">
        <h3 class="section-subtitle">
          <q-icon name="badge" size="20px" />
          Identities
        </h3>
        <div v-if="!canReadIdentities || identitiesError" class="empty-value" role="status">
          Identity information is unavailable.
        </div>
        <div v-else-if="identitiesLoading" class="empty-value" role="status">Loading identities…</div>
        <div v-else-if="ownedIdentities.length === 0" class="empty-value">
          No identities configured
        </div>
        <q-list v-else separator class="identity-list">
          <q-item
            v-for="identity in ownedIdentities"
            :key="identity.id"
            clickable
            @click="identity.id && navigateToIdentity(identity.id)"
          >
            <q-item-section avatar>
              <q-icon name="badge" color="primary" />
            </q-item-section>
            <q-item-section>
              <q-item-label>{{ identity.name ?? identity.id }}</q-item-label>
              <q-item-label v-if="identity.kind" caption>{{ identity.kind }}</q-item-label>
            </q-item-section>
            <q-item-section side>
              <q-icon name="chevron_right" color="grey-6" />
            </q-item-section>
          </q-item>
        </q-list>
      </section>

      <!-- Tags -->
      <section v-if="resolvedTags.length > 0" class="detail-section">
        <h3 class="section-subtitle">
          <q-icon name="label" size="20px" />
          Tags
        </h3>
        <div class="tags-container">
          <q-badge
            v-for="tag in resolvedTags"
            :key="tag.id"
            :label="tag.name"
            :color="getTagColor(tag.color)"
            outline
            class="tag-badge"
          />
        </div>
      </section>

      <!-- Notes -->
      <section v-if="application?.notes" class="detail-section">
        <h3 class="section-subtitle">
          <q-icon name="notes" size="20px" />
          Notes
        </h3>
        <p class="section-notes">{{ application.notes }}</p>
      </section>

      <!-- Dependents (reverse dependencies) -->
      <section class="detail-section">
        <h3 class="section-subtitle">
          <q-icon name="account_tree" size="20px" />
          Depended on by
        </h3>
        <div v-if="relationships.isLoading.value" role="status">Checking incoming links…</div>
        <div v-else-if="relationships.error.value" role="status">Incoming links are unavailable.</div>
        <div v-else-if="reverseDependencies.length === 0" class="empty-value">
          No other instances depend on this instance
        </div>
        <q-list v-else separator class="identity-list">
          <q-item
            v-for="dependent in reverseDependencies"
            :key="dependent.dependencyId"
            clickable
            @click="router.push(`/view/instance/${dependent.instanceId}`)"
          >
            <q-item-section avatar>
              <q-icon name="layers" color="primary" />
            </q-item-section>
            <q-item-section>
              <q-item-label>{{ dependent.instanceDisplayName }}</q-item-label>
            </q-item-section>
            <q-item-section side>
              <q-icon name="chevron_right" color="grey-6" />
            </q-item-section>
          </q-item>
        </q-list>
      </section>
      <IntegrationFindings :instance-id="id" />
    </div>
  </ReadOnlyShell>
</template>

<script setup lang="ts">
import { useRelationships } from '../../composables/useRelationships'
import { channelLabel, interactionLabels } from '../../utils/dependencyIntent'
import IntegrationFindings from '../../components/integrations/IntegrationFindings.vue'
import InstanceCredentials from '../../components/applications/InstanceCredentials.vue'
import InstanceAccess from '../../components/applications/InstanceAccess.vue'
import { useInstanceAccess } from '../../composables/useInstanceAccess'
import SecretReferenceButton from "../../components/secretProvider/SecretReferenceButton.vue"
import { useRoute, useRouter } from 'vue-router'
import { validateDocumentationOrigin } from '../../utils/documentationNavigation'
import { computed, ref, watch } from 'vue'
import ReadOnlyShell from '../../components/readonly/ReadOnlyShell.vue'
import type { HigherItem, LowerItem } from '../../types/readonly'
import { useApplications } from '../../composables/useApplications'
import { useEnvironments } from '../../composables/useEnvironments'
import { usePlatforms } from '../../composables/usePlatforms'
import { useIdentities } from '../../composables/useIdentities'
import { useAccounts } from '../../composables/useAccounts'
import { useDataStores } from '../../composables/useDataStores'
import { useExternalResources } from '../../composables/useExternalResources'
import { useMessageBrokers } from '../../composables/useMessageBrokers'
import { useSecretProviders } from '../../composables/useSecretProviders'
import { useAppConfigurationEntries } from '../../composables/useAppConfigurationEntries'
import { useTags } from '../../composables/useTags'
import { useFuseStore } from '../../stores/FuseStore'
import { DependencyAuthKind, DependencySeverity, SecretBindingKind, TargetKind, type TagColor } from 'api/client'
import { getErrorMessage } from '../../utils/error'
import { resolveReadonlyDependencyTarget } from '../../utils/readonlyDependencyTarget'

const route = useRoute()
const router = useRouter()
const store = useFuseStore()
const id = computed(() => route.params.id as string)
const canReadIdentities = computed(() => store.hasPermission('identities:read'))
const canReadAccounts = computed(() => store.hasPermission('accounts:read'))
const canReadAppConfiguration = computed(() => store.hasPermission('secretproviders:appconfig:read'))

// Data queries
const { data: applicationsData, isLoading, error: applicationsError, refetch: retryApplications } = useApplications()
const { data: environmentsData, lookup: environmentLookup } = useEnvironments()
const { lookup: platformLookup } = usePlatforms()
const { data: identitiesData, isLoading: identitiesLoading, error: identitiesError } = useIdentities()
const { data: accountsData } = useAccounts()
const { data: dataStoresData } = useDataStores()
const { data: externalResourcesData } = useExternalResources()
const { data: messageBrokersData } = useMessageBrokers()
const { data: secretProvidersData } = useSecretProviders()
const { tagInfoLookup } = useTags()
const isAppConfigurationExpanded = ref(false)
watch(id, () => { isAppConfigurationExpanded.value = false }, { flush: 'sync' })

// Find the application and instance by instance ID
const applicationAndInstance = computed(() => {
  if (!applicationsData.value) return null
  
  for (const app of applicationsData.value) {
    const inst = app.instances?.find((i) => i.id === id.value)
    if (inst) {
      return { application: app, instance: inst }
    }
  }
  return null
})

const application = computed(() => applicationAndInstance.value?.application)
const instance = computed(() => applicationAndInstance.value?.instance)
const hasConfiguredApiKey = computed(() => instance.value?.apiKey?.kind === SecretBindingKind.AzureKeyVault ||
  instance.value?.apiKey?.kind === SecretBindingKind.PlainReference)
const access = useInstanceAccess(() => application.value?.id, () => instance.value?.id, () => !!instance.value?.dependencies?.length)
const { visible: showAccess } = access
const appConfigurationProviderId = computed(() => instance.value?.appConfigurationProviderId ?? null)
const appConfigurationKeySuffix = computed(() => (instance.value?.appConfigurationKeySuffix ?? '').trim())
const appConfigurationProvider = computed(() =>
  (secretProvidersData.value ?? []).find((provider) => provider.id === appConfigurationProviderId.value) ?? null
)
const appConfigurationProviderName = computed(() =>
  appConfigurationProvider.value?.name ?? appConfigurationProvider.value?.id ?? 'Unknown integration'
)
const appConfigurationKeySuffixDisplay = computed(() => appConfigurationKeySuffix.value || 'None')
const requestedAppConfigurationProviderId = computed(() =>
  isAppConfigurationExpanded.value && canReadAppConfiguration.value ? appConfigurationProviderId.value : null
)

const appConfigurationFilters = {
  keySearch: ref(''),
  keyPrefix: ref(''),
  label: ref('')
}

const {
  data: appConfigurationEntries,
  isLoading: isAppConfigurationLoading,
  error: appConfigurationErrorRef
} = useAppConfigurationEntries(requestedAppConfigurationProviderId, appConfigurationFilters)

const filteredAppConfigurationEntries = computed(() => {
  const entries = appConfigurationEntries.value ?? []
  const suffix = appConfigurationKeySuffix.value
  if (!suffix) return entries
  const filter = suffix.toLowerCase()
  return entries.filter(entry => filter.startsWith(':') ? entry.key?.toLowerCase().endsWith(filter) : entry.key?.toLowerCase().includes(filter))
})

const appConfigurationError = computed(() =>
  appConfigurationErrorRef.value ? getErrorMessage(appConfigurationErrorRef.value) : null
)

// Environment info
const environment = computed(() => {
  const envId = instance.value?.environmentId
  if (!envId || !environmentsData.value) return null
  return environmentsData.value.find((env) => env.id === envId) ?? null
})

// Platform name
const platformName = computed(() => {
  const platformId = instance.value?.platformId
  if (!platformId) return null
  return platformLookup.value[platformId] ?? null
})

// Instance display name (app name + environment name)
const instanceDisplayName = computed(() => {
  const appName = application.value?.name ?? 'Instance'
  const envName = environment.value?.name ?? 'Unknown Environment'
  return `${appName} — ${envName}`
})

// Page title
const pageTitle = computed(() => instance.value ? instanceDisplayName.value : 'Instance')
const parentLinks = computed(() => application.value?.id
  ? [{ path: `/view/app/${application.value.id}`, label: application.value.name ?? 'Application' }]
  : [])

// Check if any URLs are present
const hasUrls = computed(() => 
  !!(instance.value?.baseUri || instance.value?.healthUri || instance.value?.openApiUri)
)

// Identities owned by this instance
const ownedIdentities = computed(() => {
  if (!identitiesData.value || !id.value) return []
  return identitiesData.value.filter((identity) => 
    identity.id && identity.ownerInstanceId === id.value
  )
})

// Resolved tags with name and color
const resolvedTags = computed(() => {
  const tagIds = instance.value?.tagIds ?? []
  return tagIds
    .map((tagId) => {
      const info = tagInfoLookup.value[tagId]
      return info ? { id: tagId, name: info.name, color: info.color } : null
    })
    .filter((tag): tag is { id: string; name: string; color: TagColor | undefined } => tag !== null)
})

// Map TagColor enum to Quasar color
function getTagColor(color: TagColor | undefined): string {
  if (!color) return 'grey'
  const colorMap: Record<string, string> = {
    Red: 'red',
    Green: 'green',
    Blue: 'blue',
    Yellow: 'yellow-8',
    Purple: 'purple',
    Orange: 'orange',
    Teal: 'teal',
    Gray: 'grey'
  }
  return colorMap[color] ?? 'grey'
}

// Use the same resolved instance IDs as Graph and Blast Radius.
const relationships = useRelationships()
const reverseDependencies = computed(() => {
  const map = relationships.data.value
  const nodes = new Map(map?.resources?.map(n => [n.key, n]))
  return (map?.links ?? []).flatMap(link => {
    if (link.type !== 'DependsOn' || link.target !== 'appi-' + id.value || link.source === link.target) return []
    const node = nodes.get(link.source)
    if (!node?.id) return []
    return [{ instanceId: node.id, dependencyId: link.dependencyId,
      instanceDisplayName: [node.name, node.environmentName].filter(Boolean).join(' — ') }]
  })
})

// Higher context: App + Environment
const higherContext = computed<HigherItem[]>(() => {
  const items: HigherItem[] = []
  
  // App
  if (application.value?.id) {
    items.push({
      id: application.value.id,
      type: 'app',
      name: application.value.name ?? 'Application',
      route: `/view/app/${application.value.id}`,
      subtitle: application.value.repositoryUri ?? application.value.description ?? undefined
    })
  }
  
  // Environment (non-clickable for now)
  if (environment.value?.id) {
    items.push({
      id: environment.value.id,
      type: 'environment',
      name: environment.value.name ?? 'Environment',
      // No route - environments are not clickable yet
      subtitle: environment.value.description ?? undefined
    })
  }
  
  return items
})

// Lower context: Dependencies
const lowerContext = computed<LowerItem[]>(() => {
  const deps = instance.value?.dependencies ?? []
  
  return deps.map((dep) => {
    const targetName = resolveTargetName(dep.targetKind, dep.targetId)
    const authInfo = resolveAuthInfo(dep.authKind, dep.accountId, dep.identityId)
    const severityInfo = dep.severity === DependencySeverity.Partial ? 'partial' : 'full'

    return {
      id: dep.id ?? '',
      type: 'dependency',
      name: targetName,
      route: `/view/dependency/${dep.id}`,
      subtitle: [dep.interaction && dep.interaction !== 'DependsOn' ? interactionLabels[dep.interaction] : null,
        channelLabel(dep, messageBrokersData.value?.find(b => b.id === dep.targetId)), severityInfo, authInfo].filter(Boolean).join(' · ')
    } as LowerItem
  })
})

// Resolve target name from targetKind and targetId
function resolveTargetName(targetKind: TargetKind | undefined, targetId: string | undefined): string {
  return resolveReadonlyDependencyTarget(targetKind, targetId, {
    applications: applicationsData.value ?? [], dataStores: dataStoresData.value ?? [],
    externalResources: externalResourcesData.value ?? [], messageBrokers: messageBrokersData.value ?? [],
    environmentNames: environmentLookup.value, sourceEnvironmentId: instance.value?.environmentId
  }).name
}

// Resolve auth info string
function resolveAuthInfo(
  authKind: DependencyAuthKind | undefined, 
  accountId: string | undefined, 
  identityId: string | undefined
): string {
  switch (authKind) {
    case DependencyAuthKind.None:
      return 'auth: none'
    case DependencyAuthKind.Account:
      if (accountId) {
        if (!canReadAccounts.value) return 'auth: account (details unavailable)'
        const accountName = accountsData.value?.find(account => account.id === accountId)?.userName || accountId
        return `account: ${accountName}`
      }
      return 'auth: account'
    case DependencyAuthKind.Identity:
      if (identityId) {
        if (!canReadIdentities.value || identitiesError.value) return 'auth: identity (details unavailable)'
        const identity = identitiesData.value?.find((i) => i.id === identityId)
        const identityName = identity?.name ?? identityId
        return `identity: ${identityName}`
      }
      return 'auth: identity'
    case DependencyAuthKind.ApiKey:
      return 'auth: target API key'
    default:
      return ''
  }
}

function goBack() {
  router.push(validateDocumentationOrigin(route.query.from) ?? '/view')
}

function navigateToIdentity(identityId: string) {
  router.push(`/view/identity/${identityId}`)
}

function formatAppConfigurationEntryValue(value?: string | null): string {
  if (!value) return '—'
  return value.length > 60 ? `${value.slice(0, 60)}...` : value
}

function formatDate(value?: string | null): string {
  if (!value) return '—'
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString()
}
</script>

<style scoped>
.instance-loading,
.instance-error {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  text-align: center;
  padding: 3rem 1rem;
  gap: 1rem;
}

.instance-error h2 {
  margin: 0;
  font-size: 1.5rem;
  font-weight: 600;
}

.instance-error p {
  margin: 0;
  color: var(--fuse-text-muted);
}

.instance-error code {
  background: var(--fuse-panel-bg);
  padding: 0.125rem 0.5rem;
  border-radius: 4px;
  font-family: monospace;
}

.instance-details {
  display: flex;
  flex-direction: column;
  gap: 1.5rem;
}

.detail-section {
  padding-bottom: 1rem;
  border-bottom: 1px solid var(--fuse-panel-border);
}

.detail-section:last-child {
  border-bottom: none;
}

.essentials {
  display: grid;
  gap: 0.85rem;
  padding-bottom: 1.25rem;
  border-bottom: 1px solid var(--fuse-panel-border);
}

.group-heading {
  margin: 0;
  font-size: 1.05rem;
  line-height: 1.4;
  font-weight: 650;
}

.essential-cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 22rem), 1fr));
  gap: 0.85rem;
  align-items: start;
}

.essential-card {
  min-width: 0;
  padding: 14px 16px;
  border: 1px solid var(--fuse-panel-border);
  border-radius: 8px;
}

.essential-card .section-subtitle {
  color: var(--fuse-text);
  line-height: 1.5;
}

.essential-credentials { margin: 0; }
.configuration-card .q-btn { align-self: flex-start; }
.configuration-card .url-label { min-width: 5rem; }
.configuration-card .url-value {
  display: block;
  min-width: 0;
  color: var(--fuse-text);
  word-break: normal;
  overflow-wrap: anywhere;
}

.config-entries :deep(.q-item) { flex-wrap: wrap; gap: 0.5rem; }
.config-entries :deep(.q-item__section) { min-width: 0; }
.config-entries :deep(.q-item__section--side) {
  max-width: 100%;
  white-space: normal;
  padding-left: 0;
}

.section-subtitle {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  margin: 0 0 0.75rem 0;
  font-size: 1rem;
  font-weight: 600;
  color: var(--fuse-text-muted);
}

.section-value {
  margin: 0;
  font-size: 1rem;
}

.section-notes {
  margin: 0;
  white-space: pre-wrap;
  color: var(--fuse-text-secondary);
}

.url-list {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.url-item {
  display: flex;
  align-items: baseline;
  gap: 0.75rem;
}

.url-label {
  font-weight: 500;
  color: var(--fuse-text-muted);
  min-width: 100px;
  flex-shrink: 0;
}

.url-value {
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  color: var(--q-primary);
  text-decoration: none;
  word-break: break-all;
}

.url-value:hover {
  text-decoration: underline;
}

.empty-value {
  color: var(--fuse-text-muted);
  font-style: italic;
}

.identity-list {
  border: 1px solid var(--fuse-panel-border);
  border-radius: 8px;
  overflow: hidden;
}

.tags-container {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}

.tag-badge {
  font-size: 0.8rem;
}

.platform-link {
  display: inline-flex;
  align-items: center;
  gap: 0.25rem;
  color: var(--q-primary);
  text-decoration: none;
  font-size: 1rem;
}

.platform-link:hover {
  text-decoration: underline;
}
</style>
