import { describe, expect, it } from 'vitest'
import { DiscoveryMatch, DiscoveryReport, RelationshipMap, ReviewSource } from 'api/client'
import { canImport, canInspect, discoveryRows, instanceOptions } from '../src/utils/discovery'
import { overviewGroups, overviewNames, relationshipIndex } from '../src/utils/relationships'

const source = new ReviewSource({ provider: 'rabbitmq', id: 'connection', name: 'Messaging', targetId: 'broker' })
const allow = () => true
const except = (key: string) => (permission: string) => key !== permission
const report = DiscoveryReport.fromJS({ coverage: 'limited', candidates: [
  { item: { name: 'orders', kind: 'queue', scope: 'east' }, match: 'Documented', inventoryId: 'q1' },
  { item: { name: 'orders', kind: 'queue', scope: 'west' }, match: 'Conflict' },
  { item: { name: 'worker', kind: 'account', scope: 'broker' }, match: 'Linked', inventoryId: 'a' },
  { item: { name: 'absent', kind: 'account', scope: 'broker' }, match: 'Unobserved', inventoryId: 'b' },
  { item: { name: 'reader', kind: 'account', scope: 'broker' }, match: 'New' }
] })

describe('discovery and relationship navigation', () => {
  it('filters sources by provider, target and account read permissions', () => {
    expect(canInspect(source, except('accounts:read'))).toBe(true)
    expect(canInspect(source, except('rabbitmqintegrations:read'))).toBe(false)
    expect(canInspect(source, except('messagebrokers:read'))).toBe(false)
    for (const provider of ['redis', 'postgresql', 'mongodb', 'keycloak']) {
      const c = new ReviewSource({ provider, id: 'example' })
      expect(canInspect(c, allow)).toBe(true)
      expect(canInspect(c, except('accounts:read'))).toBe(false)
      expect(canInspect(c, except(provider === 'keycloak' ? 'application:read' : 'datastores:read'))).toBe(false)
    }
    expect(canInspect(new ReviewSource({ provider: 'sql', id: 'sql' }), allow)).toBe(false)
  })

  it('retains scope, includes only safe actions and avoids treating a failed read as evidence', () => {
    const rows = discoveryRows([{ source, report }, { source, error: 'failed' },
      { source, report: new DiscoveryReport({ ...report, coverage: 'denied' }) },
      { source, report: new DiscoveryReport({ ...report, coverage: 'unavailable' }) }])
    expect(rows).toHaveLength(5)
    expect(new Set(rows.map(r => r.key)).size).toBe(5)
    expect(rows[0]?.focus).toBe('channel-broker-q1')
    expect(rows[2]?.focus).toBe('account-a')
    expect(rows[1]?.search).toContain('west')
    expect(rows.filter(r => canImport(r, allow)).map(r => r.match))
      .toEqual([DiscoveryMatch.Documented, DiscoveryMatch.Linked, DiscoveryMatch.New])
    expect(canImport(rows[0]!, except('messagebrokers:update'))).toBe(false)
    expect(canImport(rows[2]!, except('application:instance:update'))).toBe(false)
    expect(canImport(rows[4]!, except('accounts:create'))).toBe(false)
  })

  it('shows each scoped dependency once, keeping broker context, direction and source provenance', () => {
    const map = RelationshipMap.fromJS({
      resources: [
        { key: 'appi-1', kind: 'Instance', name: 'Checkout', environmentName: 'Production', id: '1' },
        { key: 'mb-b', kind: 'MessageBroker', name: 'Events', id: 'b' },
        { key: 'channel-b-q', kind: 'Queue', name: 'orders', parentId: 'b', id: 'q' },
        { key: 'integration-rabbitmq-x', kind: 'Integration', name: 'Source', id: 'x' }
      ],
      links: [
        { source: 'appi-1', target: 'mb-b', type: 'DependsOn', dependencyId: 'd', dependency: {
          targetId: 'b', channelId: 'q', interaction: 'Publishes', purpose: 'Send confirmation', severity: 'Partial'
        } },
        { source: 'appi-1', target: 'channel-b-q', type: 'UsesChannel', dependencyId: 'd' },
        { source: 'channel-b-q', target: 'integration-rabbitmq-x', type: 'ImportedFrom' },
        { source: 'hidden', target: 'mb-b', type: 'DependsOn' }
      ]
    })
    expect(instanceOptions(map.resources)).toEqual([{ value: '1', label: 'Checkout · Production' }])
    const index = relationshipIndex(map)
    expect(index.related.get('appi-1')).toHaveLength(1)
    const group = overviewGroups(index.related.get('appi-1')!)[0]!
    expect(group.label).toBe('Depends on')
    expect(overviewNames(group)).toEqual(['orders'])
    expect(overviewGroups(index.related.get('mb-b')!)[0]?.label).toBe('Used by')
    expect(index.related.get('appi-1')![0]).toMatchObject({ caption: 'Publishes to', incoming: false, description: 'Send confirmation · Partial impact' })
    expect(index.related.get('mb-b')).toHaveLength(1)
    expect(index.related.get('mb-b')![0]).toMatchObject({ caption: 'Publishes to', incoming: true, description: 'orders · Send confirmation · Partial impact' })
    expect(index.related.get('channel-b-q')![1]).toMatchObject({ caption: 'Imported from' })
    expect(index.context(index.nodes.get('channel-b-q')!)).toBe('Events')
  })
})
