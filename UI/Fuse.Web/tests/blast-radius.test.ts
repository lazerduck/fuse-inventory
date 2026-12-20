import { describe, expect, it } from 'vitest'
import { Application, DataStore } from '../src/api/client'
import { calculateBlastRadius } from '../src/utils/blastRadius'

const host = { kind: 'Platform', id: 'cluster', name: 'Cluster' } as const
const ledger = new DataStore({ id: 'ledger', name: 'Ledger', platformId: host.id })
const other = new DataStore({ id: 'other', name: 'Other', platformId: 'isolated' })
const app = (name: string, targets: string[], platformId?: string) => Application.fromJS({
  id: 'app-' + name, name,
  instances: [{
    id: name, platformId, environmentId: 'live',
    dependencies: targets.map(targetId => ({
      targetId, targetKind: ['ledger', 'other'].includes(targetId) ? 'DataStore' : 'Application'
    }))
  }]
})

describe('blast radius', () => {
  it('follows a hosted store to its consumers and stops at unrelated resources', () => {
    const result = calculateBlastRadius(host, [
      app('Orders', ['ledger']), app('Gateway', ['Orders']), app('Portal', ['Gateway']), app('Search', ['other'])
    ], [ledger, other], { live: 'Live' })
    expect(result.total).toBe(3)
    expect(result.directlyAffected).toEqual([])
    expect(result.indirectlyAffected.map(item => item.appName)).toEqual(['Gateway', 'Orders', 'Portal'])
    expect(result.indirectlyAffected[1]?.reasons).toEqual(['Relies on Ledger, hosted on Cluster'])
    expect(result.indirectlyAffected[2]?.reasons[0]).toContain('Gateway — Live')
  })

  it('keeps all direct explanations without counting overlapping paths twice', () => {
    const result = calculateBlastRadius(host, [
      app('Orders', ['ledger', 'ledger'], host.id), app('Gateway', ['ledger', 'Orders']),
      app('Portal', ['Orders', 'Gateway'])
    ], [ledger], {})
    expect(result.total).toBe(3)
    expect(result.directlyAffected).toHaveLength(1)
    expect(result.directlyAffected[0]?.reasons).toHaveLength(2)
    expect(result.indirectlyAffected).toHaveLength(2)
  })

  it('excludes the origin from return edges, self references and cycles', () => {
    const failed = { kind: 'Application', id: 'Orders', name: 'Orders' } as const
    const result = calculateBlastRadius(failed, [
      app('Orders', ['Orders', 'Portal']), app('Gateway', ['Orders']), app('Portal', ['Gateway'])
    ], [], {})
    expect(result.directlyAffected.map(item => item.instanceId)).toEqual(['Gateway'])
    expect(result.indirectlyAffected.map(item => item.instanceId)).toEqual(['Portal'])
    expect(result.total).toBe(2)
  })
})
