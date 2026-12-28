import { describe, expect, it } from 'vitest'
import { DiscoveryReport, RelationshipMap, ReviewSource } from 'api/client'
import { applicationLinks, canReviewLink, linkReason } from '../src/utils/applicationLinks'
import { discoveryRows } from '../src/utils/discovery'
import { relationshipIndex } from '../src/utils/relationships'

const allow = () => true
const except = (key: string) => (p: string) => p !== key
function sample(provider = 'postgresql', coverage = 'visible') {
  const source = new ReviewSource({ id: provider, provider, name: 'Orders' })
  const client = provider === 'keycloak'
  const item = { name: 'orders', kind: client ? 'client' : provider === 'rabbitmq' ? 'queue' : 'account',
    scope: 'east', nativeId: client ? 'client-1' : undefined }
  const link = { instanceId: 'a', application: 'Order processor', observations: 2, destination: 'Office', item, disposition: 'Suggested' }
  const report = DiscoveryReport.fromJS({
    coverage: 'complete', candidates: [{ item, match: client ? 'SelectOwner' : 'New' }],
    applicationLinks: { coverage, checkedAt: '2026-12-28T05:00:00Z', matches: [
      { ...link, instanceId: 'd', disposition: 'Documented' },
      { ...link, instanceId: 'b', disposition: 'CheckExisting' }, link,
      { ...link, item: { ...item, scope: 'west' } }, { ...link, item: { ...item, nativeId: 'replaced' } }
    ] }
  })
  return { source, report }
}

describe('application links from discovery', () => {
  it('binds matches to the exact visible source, item and scope and puts actionable matches first', () => {
    const results = [sample(), sample('keycloak'), sample('rabbitmq', 'denied')]
    const rows = discoveryRows(results)
    const links = applicationLinks(results, rows)
    expect(links.map(l => l.link.instanceId)).toEqual(['a', 'a', 'b', 'b', 'd', 'd'])
    expect(new Set(links.map(l => l.key)).size).toBe(6)
    expect(links.filter(l => canReviewLink(l, allow))).toHaveLength(2)
    expect(links[0]?.checkedAt?.toISOString()).toBe('2026-12-28T05:00:00.000Z')
    expect(applicationLinks(results, [])).toEqual([])
    expect(applicationLinks([sample('postgresql', 'unavailable')], rows)).toEqual([])
    expect(applicationLinks([sample('postgresql', 'limited')], rows)).toHaveLength(3)
  })

  it('describes observed activity separately from client ID hints and requires the right permissions', () => {
    const first = (provider: string) => {
      const results = [sample(provider)]
      return applicationLinks(results, discoveryRows(results))[0]!
    }
    const login = first('postgresql')
    expect(linkReason(login)).toContain('2 PostgreSQL sessions')
    expect(canReviewLink(login, except('accounts:create'))).toBe(false)
    expect(canReviewLink(login, except('application:instance:update'))).toBe(false)
    const queue = first('rabbitmq')
    expect(linkReason(queue)).toContain('consumer')
    expect(canReviewLink(queue, except('messagebrokers:update'))).toBe(false)
    expect(canReviewLink(queue, except('accounts:create'))).toBe(true)
    const client = first('keycloak')
    expect(linkReason(client)).toContain('cannot confirm a sign-in')
    expect(canReviewLink(client, except('application:instance:update'))).toBe(true)
    expect(canReviewLink(client, except('accounts:create'))).toBe(false)
    expect(canReviewLink(client, except('application:read'))).toBe(false)
  })

  it('shows the origin of a client registration only when the source is visible', () => {
    const raw = {
      resources: [
        { key: 'appi-1', id: '1', name: 'Worker', kind: 'Instance' },
        { key: 'account-2', id: '2', kind: 'Account', name: 'worker' },
        { key: 'realm', id: '3', kind: 'Integration', provider: 'keycloak', name: 'Example realm' }
      ],
      links: [
        { source: 'account-2', target: 'appi-1', type: 'AccountFor' },
        { source: 'account-2', target: 'realm', type: 'ImportedFrom', detail: 'Recorded 2026-12-28' }
      ]
    }
    const description = () => relationshipIndex(RelationshipMap.fromJS(raw)).related.get('appi-1')?.[0]?.description
    expect(description()).toBe('Keycloak client · Recorded 2026-12-28')
    raw.resources.pop()
    expect(description()).toBe('')
  })

  it('carries a confirmed dependency date through to the scoped queue and both ends of the link', () => {
    const map = RelationshipMap.fromJS({
      resources: [
        { key: 'appi-1', id: '1', kind: 'Instance', name: 'Processor' },
        { key: 'mb-b', id: 'b', kind: 'MessageBroker', name: 'Office' },
        { key: 'channel-b-q', id: 'q', parentId: 'b', kind: 'Queue', name: 'orders' }
      ],
      links: [
        { source: 'appi-1', target: 'mb-b', type: 'DependsOn', dependencyId: 'd',
          dependency: { targetId: 'b', channelId: 'q', interaction: 'Consumes', discoveryConfirmedAt: '2026-12-28T15:00:00Z' } },
        { source: 'appi-1', target: 'channel-b-q', type: 'UsesChannel', dependencyId: 'd' }
      ]
    })
    const { related } = relationshipIndex(map)
    for (const key of ['appi-1', 'mb-b', 'channel-b-q'])
      expect(related.get(key)?.[0]?.description).toContain('Confirmed via discovery')
  })
})
