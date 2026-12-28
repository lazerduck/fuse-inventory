import { describe, it, expect } from 'vitest'
import { RelationshipMap } from '../src/api/client'
import { connectionPath, overviewGroups, overviewNames, relationshipIndex } from '../src/utils/relationships'

const graph = (hideQueue = false) => relationshipIndex(RelationshipMap.fromJS({
  resources: [
    { key: 'checkout', kind: 'Instance' }, { key: 'orders', kind: 'Instance' }, { key: 'delivery', kind: 'Instance' },
    { key: 'isolated', kind: 'Account' }, { key: 'mb-b', kind: 'MessageBroker' },
    ...hideQueue ? [] : [{ key: 'channel-b-q', kind: 'Queue', name: 'events', parentId: 'b' }]
  ],
  links: [
    { source: 'checkout', target: 'orders', type: 'DependsOn', dependency: { interaction: 'Calls' }, dependencyId: '1' },
    { source: 'orders', target: 'checkout', type: 'DependsOn' },
    { source: 'checkout', target: 'hidden', type: 'HostedOn' },
    { source: 'isolated', target: 'hidden', type: 'AccountFor' },
    ...['orders', 'delivery'].flatMap(source => [
      { source, target: 'mb-b', type: 'DependsOn', dependencyId: '2', dependency: {
        interaction: source === 'orders' ? 'Publishes' : 'Consumes', targetId: 'b', channelId: 'q' } },
      { source, target: 'channel-b-q', type: 'UsesChannel', dependencyId: '2' }
    ]),
    { source: 'channel-b-q', target: 'mb-b', type: 'ChannelOf' }
  ]
}))

describe('visible inventory paths', () => {
  it('follows specific channels, keeps direction through a cycle and supports reversing the trace', () => {
    const index = graph()
    const forward = connectionPath(index, 'checkout', 'delivery')
    expect(forward.map(s => s.resource.key)).toEqual(['orders', 'channel-b-q', 'delivery'])
    expect(forward.map(s => s.caption)).toEqual(['Calls', 'Publishes to', 'Consumes from'])
    expect(forward.map(s => s.incoming)).toEqual([false, false, true])
    const reverse = connectionPath(index, 'delivery', 'checkout')
    expect(reverse.map(s => s.resource.key)).toEqual(['channel-b-q', 'orders', 'checkout'])
    expect(reverse.map(s => s.incoming)).toEqual([false, true, true])
    expect(connectionPath(index, 'mb-b', 'orders').map(s => s.resource.key)).toEqual(['channel-b-q', 'orders'])
  })

  it('puts changed checks before matches without mutating the visible relationships', () => {
    const reviews = [
      { key: 'read', kind: 'Review', name: 'Read orders', status: 'Matched' },
      { key: 'write', kind: 'Review', name: 'Write orders', status: 'Needs review' },
      { key: 'delete', kind: 'Review', name: 'Delete orders', status: 'Drift' }
    ]
    const index = relationshipIndex(RelationshipMap.fromJS({
      resources: [{ key: 'worker', kind: 'Instance' }, ...reviews],
      links: [...reviews, { key: 'hidden' }].map(r => ({ source: r.key, target: 'worker', type: 'Checks' }))
    }))
    const bucket = overviewGroups(index.related.get('worker')!)[0]!
    expect(bucket.label).toBe('Checks')
    expect(overviewNames(bucket)).toEqual(['Needs review · Write orders', 'Drift · Delete orders', 'Matched · Read orders'])
    expect(bucket.items.map(i => i.key)).toEqual(['read', 'write', 'delete'])
  })

  it('keeps both risk roles visible when one position holds both assignments', () => {
    const index = relationshipIndex(RelationshipMap.fromJS({
      resources: [{ key: 'lead', kind: 'Position' }, { key: 'risk', kind: 'Risk' }],
      links: ['OwnsRisk', 'RiskApproverFor'].map(type => ({ source: 'lead', target: 'risk', type }))
    }))
    expect(overviewGroups(index.related.get('risk')!).map(group => group.label)).toEqual(['Risk owner', 'Risk approver'])
    expect(overviewGroups(index.related.get('lead')!).map(group => group.label)).toEqual(['Owned risks', 'Risks for approval'])
  })

  it('does not join records through a hidden endpoint or loop back to the origin', () => {
    const index = graph(true)
    for (const to of ['hidden', 'channel-b-q', 'checkout', 'isolated']) expect(connectionPath(index, 'checkout', to)).toEqual([])
  })
})
