import { describe, expect, it } from 'vitest'
import { DiscoveryReport, RelationshipMap } from 'api/client'
import { linkScope } from '../src/utils/linkScope'
import { relationshipIndex } from '../src/utils/relationships'
import { applicationLinks } from '../src/utils/applicationLinks'
import { discoveryRows } from '../src/utils/discovery'

const map = RelationshipMap.fromJS({
  resources: [
    { key: 'app-a', id: 'a', name: 'Order worker', kind: 'Application' },
    { key: 'appi-e', id: 'e', name: 'Order worker', kind: 'Instance', environmentId: 'east' },
    { key: 'appi-w', id: 'w', name: 'Order worker', kind: 'Instance', environmentId: 'west' },
    { key: 'appi-x', id: 'x', name: 'Other', kind: 'Instance' },
    { key: 'ds-d', id: 'd', name: 'Orders', kind: 'DataStore', environmentId: 'east' },
    { key: 'mb-b', id: 'b', name: 'Broker', kind: 'MessageBroker', environmentId: 'west' },
    { key: 'channel-b-q', id: 'q', name: 'inbox', kind: 'Queue', parentId: 'b' },
    { key: 'account-1', id: '1', name: 'reader', kind: 'Account' },
    ...['postgresql', 'rabbitmq', 'keycloak', 'redis'].map(provider =>
      ({ key: provider, id: provider, name: provider, kind: 'Integration', provider }))
  ],
  links: [
    { source: 'appi-e', target: 'app-a', type: 'InstanceOf' },
    { source: 'appi-w', target: 'app-a', type: 'InstanceOf' },
    { source: 'account-1', target: 'ds-d', type: 'AccountFor' },
    { source: 'postgresql', target: 'ds-d', type: 'Inspects' },
    { source: 'rabbitmq', target: 'mb-b', type: 'Inspects' },
    { source: 'redis', target: 'ds-d', type: 'Inspects' }
  ]
})
const index = relationshipIndex(map)
const scope = (key: string, deny?: string) => linkScope(index.nodes.get(key), index, p => p !== deny)
const providers = (key: string, deny?: string) => scope(key, deny)?.sources.map(s => s.provider)

describe('focused application link checks', () => {
  it('selects visible sources using the exact destination and environment, excluding unrelated providers', () => {
    expect(providers('app-a')).toEqual(['keycloak', 'postgresql', 'rabbitmq'])
    expect(providers('appi-e')).toEqual(['keycloak', 'postgresql'])
    expect(providers('appi-w')).toEqual(['keycloak', 'rabbitmq'])
    expect(providers('appi-x')).toEqual(['keycloak'])
    expect(providers('ds-d')).toEqual(['postgresql'])
    expect(providers('account-1')).toEqual(['postgresql'])
    expect(providers('channel-b-q')).toEqual(['rabbitmq'])
    expect(providers('mb-b')).toEqual(['rabbitmq'])
    expect(providers('rabbitmq')).toEqual(['rabbitmq'])
    expect(providers('redis')).toBeUndefined()
    expect(providers('unavailable')).toBeUndefined()
  })
  it('requires existing permission to read applications, inspect the connection and import its items', () => {
    for (const key of ['application:read', 'integrationreviews:import', 'integrationreviews:read',
      'postgresqlintegrations:read', 'datastores:read', 'accounts:read'])
      expect(providers('ds-d', key)).toBeUndefined()
    expect(providers('appi-e', 'accounts:read')).toBeUndefined()
    expect(providers('appi-w', 'accounts:read')).toEqual(['rabbitmq'])
    expect(providers('channel-b-q', 'messagebrokers:read')).toBeUndefined()
  })
  it('excludes activity for other instances and accounts, even when returned by the same inspection', () => {
    const source = scope('ds-d')!.sources[0]!
    const candidates = ['1', '2'].map(inventoryId =>
      ({ inventoryId, match: 'Linked', item: { name: 'role' + inventoryId, kind: 'account', scope: 'cluster' } }))
    const result = [{ source, report: DiscoveryReport.fromJS({
      coverage: 'complete', candidates, applicationLinks: {
        coverage: 'visible', matches: candidates.map(({ item }, i) =>
          ({ item, disposition: 'Suggested', instanceId: i ? 'x' : 'e', application: i ? 'Other' : 'Order worker' }))
      }
    }) }]
    const links = applicationLinks(result, discoveryRows(result))
    expect(links.filter(scope('ds-d')!.includes)).toHaveLength(2)
    for (const key of ['account-1', 'appi-e', 'app-a'])
      expect(links.filter(scope(key)!.includes).map(l => l.link.instanceId)).toEqual(['e'])
  })
})
