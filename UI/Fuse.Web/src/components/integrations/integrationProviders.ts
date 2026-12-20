import { providerNames } from './reviewDisplay'

export interface IntegrationProvider {
  key: string
  name: string
  icon: string
  route: string
  permission: string
}

const provider = (key: string, icon: string, route: string, name = providerNames[key]!, permission = key + 'integrations'): IntegrationProvider =>
  ({ key, name, icon, route, permission })

export const integrationProviders = [
  provider('appconfiguration', 'tune', 'secretProviders', 'Azure App Configuration', 'secretproviders'),
  provider('cosmosdb', 'public', 'cosmosDbIntegrations'),
  provider('keyvault', 'key', 'secretProviders', 'Azure Key Vault', 'secretproviders'),
  provider('servicebus', 'move_to_inbox', 'serviceBusIntegrations'),
  provider('keycloak', 'vpn_key', 'keycloakIntegrations'),
  provider('mongodb', 'eco', 'mongoDbIntegrations'),
  provider('postgresql', 'table_chart', 'postgreSqlIntegrations'),
  provider('rabbitmq', 'account_tree', 'rabbitMqIntegrations'),
  provider('redis', 'memory', 'redisIntegrations'),
  provider('sql', 'storage', 'sqlIntegrations'),
  provider('kuma', 'monitor_heart', 'kumaIntegrations', 'Uptime Kuma')
]

export const integrationRoutes = new Set(['integrations', 'integrationReviews', 'sqlPermissionsOverview',
  'redisIntegrationAccess', 'keyVaultExplorer', 'appConfigExplorer', ...integrationProviders.map(p => p.route)])
