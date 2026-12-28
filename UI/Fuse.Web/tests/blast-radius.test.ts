import { describe, expect, it } from 'vitest'
import { RelationshipMap } from '../src/api/client'
import { calculateBlastRadius } from '../src/utils/blastRadius'
import { relationshipIndex } from '../src/utils/relationships'

function impact(origin: string, paths: string[][]) {
  const kinds: Record<string, string> = { Cluster: 'Platform', Ledger: 'DataStore', Other: 'DataStore', Vault: 'SecretProvider',
    Reader: 'Account', Events: 'Queue', Broker: 'MessageBroker', User: 'Identity' }
  const resources = Array.from(new Set(paths.flatMap(([from, to]) => [from, to]))).map(key => ({
    key, id: key, name: key, parentId: 'app-' + key, environmentName: 'Live', kind: kinds[key!] ?? 'Instance'
  }))
  const links = paths.map(([source, target, type = 'DependsOn', severity = 'Full'], index) => ({
    source, target, type, dependencyId: type === 'DependsOn' ? 'd-' + index : undefined,
    dependency: type === 'DependsOn' ? { severity } : undefined
  }))
  return calculateBlastRadius(origin, RelationshipMap.fromJS({ resources, links }))
}

describe('blast radius', () => {
  it('follows a hosted store and shows a full route back to the origin', () => {
    const result = impact('Cluster', [
      ['Ledger', 'Cluster', 'HostedOn'], ['Orders', 'Ledger'], ['Gateway', 'Orders'], ['Portal', 'Gateway'], ['Search', 'Other']
    ])
    expect(result.total).toBe(3)
    expect(result.directlyAffected).toEqual([])
    expect(result.indirectlyAffected.map(item => item.appName)).toEqual(['Gateway', 'Orders', 'Portal'])
    expect(result.indirectlyAffected[2]?.reasons[0]).toBe('Portal — Live → Gateway — Live → Orders — Live → Ledger — Live → Cluster — Live')
  })

  it('keeps direct and indirect explanations without counting overlapping paths twice', () => {
    const result = impact('Cluster', [
      ['Ledger', 'Cluster', 'HostedOn'], ['Orders', 'Ledger'], ['Orders', 'Ledger'], ['Orders', 'Cluster', 'HostedOn'],
      ['Gateway', 'Ledger'], ['Gateway', 'Orders'], ['Portal', 'Orders'], ['Portal', 'Gateway']
    ])
    expect(result.total).toBe(3)
    expect(result.directlyAffected).toHaveLength(1)
    expect(result.directlyAffected[0]?.reasons).toHaveLength(2)
    expect(result.indirectlyAffected).toHaveLength(2)
  })

  it('excludes the origin from return edges, self references and cycles', () => {
    const result = impact('Orders', [['Orders', 'Orders'], ['Orders', 'Portal'], ['Gateway', 'Orders'], ['Portal', 'Gateway']])
    expect(result.directlyAffected.map(item => item.instanceId)).toEqual(['Gateway'])
    expect(result.indirectlyAffected.map(item => item.instanceId)).toEqual(['Portal'])
    expect(result.total).toBe(2)
  })

  it('propagates partial impact and promotes a stronger alternative path even after a short one', () => {
    const result = impact('Ledger', [
      ['Search', 'Ledger', 'DependsOn', 'Partial'], ['Orders', 'Ledger'], ['Portal', 'Search'],
      ['Gateway', 'Orders'], ['Portal', 'Gateway'], ['Admin', 'Portal'], ['History', 'Search']
    ])
    expect(result.directlyAffected.find(a => a.appName === 'Search')?.impact).toBe('Degraded')
    expect(result.indirectlyAffected.find(a => a.appName === 'History')?.impact).toBe('Degraded')
    expect(result.indirectlyAffected.find(a => a.appName === 'Admin')?.impact).toBe('Unavailable')
  })

  it('keeps channel direction and severity separate when two instances reuse a dependency ID', () => {
    const map = RelationshipMap.fromJS({
      resources: [
        { key: 'queue', id: 'q', name: 'Inbox', kind: 'Queue' },
        { key: 'broker', id: 'b', name: 'Main', kind: 'MessageBroker' },
        ...['Sender', 'Reader'].map(name => ({ key: name, id: name, name, kind: 'Instance', parentId: 'app' }))
      ],
      links: ['Sender', 'Reader'].flatMap(source => [
        { source, target: 'queue', type: 'UsesChannel', dependencyId: 'reused' },
        { source, target: 'broker', type: 'DependsOn', dependencyId: 'reused',
          dependency: source === 'Reader' ? { interaction: 'Consumes', severity: 'Full' } : { interaction: 'Publishes', severity: 'Partial' } }
      ])
    })
    const result = calculateBlastRadius('queue', map)
    expect(result.directlyAffected.map(a => a.impact)).toEqual(['Unavailable', 'Degraded'])
    expect(relationshipIndex(map).related.get('queue')?.map(r => r.caption)).toEqual(['Publishes to', 'Consumes from'])
  })

  it('does not infer use from access alone or affect unrelated queues', () => {
    const paths = [['Orders', 'Events', 'UsesChannel'], ['Orders', 'Broker'], ['Other worker', 'Broker'],
      ['Reader', 'Vault', 'UsesVault'], ['Orders', 'Reader', 'AuthenticatesAs'], ['User', 'Ledger', 'AssignedTo'], ['Portal', 'User', 'AuthenticatesAs']]
    expect(impact('Events', paths).total).toBe(1)
    expect(impact('Ledger', paths).total).toBe(0)
    expect(impact('Vault', paths).indirectlyAffected[0]?.impact).toBe('At risk')
  })
})
