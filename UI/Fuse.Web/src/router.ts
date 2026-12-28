import { createRouter, createWebHistory, type RouteLocationNormalized } from 'vue-router'
import { confirmNavigation } from './composables/useUnsavedChanges'
import { useFuseStore } from './stores/FuseStore'
import { validateDocumentationOrigin } from './utils/documentationNavigation'

import { integrationProviders } from './components/integrations/integrationProviders'

function integrationPageProps(route: RouteLocationNormalized) {
  const provider = integrationProviders.find(p => p.route === route.name && p.key === route.query.setup)
  return {
    setupProvider: provider?.key,
    connectionId: typeof route.query.connection === 'string' ? route.query.connection : undefined,
    connectionKind: typeof route.query.kind === 'string' ? route.query.kind : undefined,
    initialBrokerId: typeof route.query.broker === 'string' ? route.query.broker : undefined
  }
}

const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/scrum-poker',
      name: 'scrumPoker',
      component: () => import('./pages/ScrumPokerPage.vue')
    },
    {
      path: '/scrum-poker/:roomCode',
      name: 'scrumPokerRoom',
      component: () => import('./pages/ScrumPokerPage.vue')
    },
    {
      path: '/',
      name: 'home',
      component: () => import('./pages/HomePage.vue')
    },
    {
      path: '/applications',
      name: 'applications',
      component: () => import('./pages/ApplicationsPage.vue')
    },
    {
      path: '/applications/:id',
      name: 'applicationEdit',
      component: () => import('./pages/ApplicationEditPage.vue')
    },
    {
      path: '/applications/:applicationId/instances/:instanceId',
      name: 'instanceEdit',
      component: () => import('./pages/InstanceEditPage.vue')
    },
    {
      path: '/accounts',
      name: 'accounts',
      component: () => import('./pages/AccountsPage.vue')
    },
    {
      path: '/accounts/create',
      name: 'accountCreate',
      component: () => import('./pages/AccountEditPage.vue')
    },
    {
      path: '/accounts/:id/edit',
      name: 'accountEdit',
      component: () => import('./pages/AccountEditPage.vue')
    },
    {
      path: '/identities',
      name: 'identities',
      component: () => import('./pages/IdentitiesPage.vue')
    },
    {
      path: '/identities/create',
      name: 'identityCreate',
      component: () => import('./pages/IdentityEditPage.vue')
    },
    {
      path: '/identities/:id/edit',
      name: 'identityEdit',
      component: () => import('./pages/IdentityEditPage.vue')
    },
    {
      path: '/data-stores',
      name: 'dataStores',
      component: () => import('./pages/DataStoresPage.vue')
    },
    {
      path: '/platforms',
      name: 'platforms',
      component: () => import('./pages/PlatformsPage.vue')
    },
    {
      path: '/devices',
      name: 'registeredDevices',
      component: () => import('./pages/RegisteredDevicesPage.vue')
    },
    {
      path: '/environments',
      name: 'environments',
      component: () => import('./pages/EnvironmentsPage.vue')
    },
    {
      path: '/external-resources',
      name: 'externalResources',
      component: () => import('./pages/ExternalResourcesPage.vue')
    },
    {
      path: '/message-brokers',
      name: 'messageBrokers',
      component: () => import('./pages/MessageBrokersPage.vue')
    },
    {
      path: '/tags',
      name: 'tags',
      component: () => import('./pages/TagsPage.vue')
    },
    {
      path: '/positions',
      name: 'positions',
      component: () => import('./pages/PositionsPage.vue')
    },
    {
      path: '/responsibility-types',
      name: 'responsibilityTypes',
      component: () => import('./pages/ResponsibilityTypesPage.vue')
    },
    {
      path: '/security',
      name: 'security',
      component: () => import('./pages/Security.vue')
    },
    {
      path: '/roles',
      name: 'roles',
      component: () => import('./pages/RolesPage.vue')
    },
    { path: '/relationships', name: 'relationships', component: () => import('./pages/RelationshipsPage.vue') },
    {
      path: '/graph',
      name: 'graph',
      component: () => import('./pages/Graph.vue')
    },
    {
      path: '/config',
      name: 'config',
      component: () => import('./pages/ConfigPage.vue')
    },
    {
      path: '/kuma-dashboard',
      name: 'kumaDashboard',
      component: () => import('./pages/KumaDashboardPage.vue')
    },
    { path: '/integrations', name: 'integrations', component: () => import('./pages/IntegrationsPage.vue') },
    {
      path: '/kuma-integrations',
      name: 'kumaIntegrations', props: integrationPageProps,
      component: () => import('./pages/KumaIntegrationsPage.vue')
    },
    {
      path: '/secret-providers',
      name: 'secretProviders', props: integrationPageProps,
      component: () => import('./pages/SecretProvidersPage.vue')
    },
    {
      path: '/secret-providers/:id/explorer',
      name: 'keyVaultExplorer',
      component: () => import('./pages/KeyVaultExplorerPage.vue')
    },
    {
      path: '/secret-providers/:id/app-configuration',
      name: 'appConfigExplorer',
      component: () => import('./pages/AppConfigurationExplorerPage.vue')
    },
    {
      path: '/sql-integrations',
      name: 'sqlIntegrations', props: integrationPageProps,
      component: () => import('./pages/SqlIntegrationsPage.vue')
    },
    {
      path: '/sql-integrations/:id/permissions',
      name: 'sqlPermissionsOverview',
      component: () => import('./pages/SqlPermissionsOverviewPage.vue')
    },
    { path: '/rabbitmq-integrations', name: 'rabbitMqIntegrations', props: integrationPageProps, component: () => import('./pages/RabbitMqIntegrationsPage.vue') },
    { path: '/discovery', name: 'discovery', component: () => import('./pages/DiscoveryPage.vue') },
    { path: '/integration-reviews', name: 'integrationReviews', component: () => import('./pages/IntegrationReviewsPage.vue') },
    { path: '/postgresql-integrations', name: 'postgreSqlIntegrations', props: integrationPageProps, component: () => import('./pages/PostgreSqlIntegrationsPage.vue') },
    { path: '/mongodb-integrations', name: 'mongoDbIntegrations', props: integrationPageProps, component: () => import('./pages/MongoDbIntegrationsPage.vue') },
    { path: '/keycloak-integrations', name: 'keycloakIntegrations', props: integrationPageProps, component: () => import('./pages/KeycloakIntegrationsPage.vue') },
    { path: '/servicebus-integrations', name: 'serviceBusIntegrations', props: integrationPageProps, component: () => import('./pages/ServiceBusIntegrationsPage.vue') },
    { path: '/cosmosdb-integrations', name: 'cosmosDbIntegrations', props: integrationPageProps, component: () => import('./pages/CosmosDbIntegrationsPage.vue') },
    {
      path: '/redis-integrations',
      name: 'redisIntegrations', props: integrationPageProps,
      component: () => import('./pages/RedisIntegrationsPage.vue')
    },
    {
      path: '/redis-integrations/:id/access',
      name: 'redisIntegrationAccess',
      component: () => import('./pages/RedisIntegrationAccessPage.vue')
    },
    {
      path: '/password-generator',
      name: 'passwordGenerator',
      component: () => import('./pages/PasswordGeneratorPage.vue')
    },
    {
      path: '/audit-logs',
      name: 'auditLogs',
      component: () => import('./pages/AuditLogsPage.vue')
    },
    {
      path: '/logs',
      name: 'systemLogs',
      component: () => import('./pages/SystemLogsPage.vue')
    },
    {
      path: '/activities',
      name: 'activities',
      component: () => import('./pages/ActivitiesPage.vue')
    },
    {
      path: '/health',
      name: 'healthOverview',
      component: () => import('./pages/HealthOverviewPage.vue')
    },
    {
      path: '/insights/documentation-completeness',
      name: 'documentationCompleteness',
      component: () => import('./pages/DocumentationCompletenessPage.vue')
    },
    {
      path: '/blast-radius',
      name: 'blastRadius',
      component: () => import('./pages/BlastRadiusPage.vue')
    },
    {
      path: '/risks',
      name: 'risks',
      component: () => import('./pages/RisksPage.vue')
    },
    {
      path: '/risks/create',
      name: 'riskCreate',
      component: () => import('./pages/RiskEditPage.vue')
    },
    {
      path: '/risks/:id/edit',
      name: 'riskEdit',
      component: () => import('./pages/RiskEditPage.vue')
    },
    // Read-only documentation mode routes
    {
      path: '/view',
      name: 'viewHome',
      component: () => import('./pages/readonly/ViewHome.vue')
    },
    {
      path: '/view/app/:id',
      name: 'viewApp',
      component: () => import('./pages/readonly/AppView.vue')
    },
    {
      path: '/view/instance/:id',
      name: 'viewInstance',
      component: () => import('./pages/readonly/InstanceView.vue')
    },
    {
      path: '/view/datastore/:id',
      name: 'viewDatastore',
      component: () => import('./pages/readonly/DatastoreView.vue')
    },
    {
      path: '/view/dependency/:id',
      name: 'viewDependency',
      component: () => import('./pages/readonly/DependencyView.vue')
    },
    {
      path: '/view/account/:id',
      name: 'viewAccount',
      component: () => import('./pages/readonly/AccountView.vue')
    },
    {
      path: '/view/identity/:id',
      name: 'viewIdentity',
      component: () => import('./pages/readonly/IdentityView.vue')
    },
    {
      path: '/view/external/:id',
      name: 'viewExternal',
      component: () => import('./pages/readonly/ExternalView.vue')
    },
    {
      path: '/view/message-broker/:id',
      name: 'viewMessageBroker',
      component: () => import('./pages/readonly/MessageBrokerView.vue')
    },
    {
      path: '/view/platform/:id',
      name: 'viewPlatform',
      component: () => import('./pages/readonly/PlatformView.vue')
    },
    {
      path: '/view/risk/:id',
      name: 'viewRisk',
      component: () => import('./pages/readonly/RiskView.vue')
    },
    {
      path: '/view/position/:id',
      name: 'viewPosition',
      component: () => import('./pages/readonly/PositionView.vue')
    },
    {
      path: '/view/tag/:id',
      name: 'viewTag',
      component: () => import('./pages/readonly/TagView.vue')
    },
    {
      path: '/appsettings',
      name: 'appSettings',
      component: () => import('./pages/AppSettingsPage.vue')
    },
    {
      path: '/:pathMatch(.*)*',
      name: 'pageNotFound',
      component: () => import('./pages/PageNotFound.vue')
    }
  ]
})

// Preserve catalogue filters through links inside documentation records.
router.beforeEach((to, from) => {
  if (!to.path.startsWith('/view/') || !from.path.startsWith('/view/') || to.query.from !== undefined) return
  const origin = validateDocumentationOrigin(from.query.from)
  if (origin) return { path: to.path, query: { ...to.query, from: origin }, hash: to.hash }
})

router.beforeEach((to, from) =>
  to.fullPath === from.fullPath || (to.name === 'instanceEdit' && to.path === from.path) || confirmNavigation())

router.beforeEach((to) => {
  const fuseStore = useFuseStore()

  if (to.name === 'healthOverview' && fuseStore.appSettings?.healthCheckProvider === 'None') {
    return { name: 'home' }
  }
  if (fuseStore.requireSetup && to.name !== 'security') {
    return { name: 'security' }
  }
})

export default router
