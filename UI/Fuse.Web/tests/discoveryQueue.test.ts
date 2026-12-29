import { describe, expect, it } from 'vitest'
import { DiscoveryConnection, DiscoveryDecision, DiscoveryFinding, DiscoveryRun, LinkDisposition } from 'api/client'
import { bucket, canAccept, linkAction, needsAttention, pending, queueEntries, reviewLabel, scheduleDraft, scheduleLabel } from '../src/utils/discoveryQueue'

function fixture(provider = 'postgresql') {
  const item = { name: 'orders_read', kind: 'account', scope: 'cluster', coverage: 'complete' }
  return DiscoveryConnection.fromJS({
    source: { provider, id: 'source', name: 'Sales database' },
    schedule: { id: 'plan', revision: 'r', intervalMinutes: 15, autoAcceptAfter: 3, trustedIds: ['account'] },
    findings: [{
      id: 'f', revision: 'v', current: true, decision: 'Pending', consecutive: 1, sightings: 8,
      candidate: { item, match: 'Linked', inventoryId: 'account' },
      link: { instanceId: 'i', application: 'Order Worker', item, destination: 'Sales', disposition: 'Suggested', observations: 2 }
    }]
  })
}

describe('shared discovery queue', () => {
  it('keeps separate decisions and excludes stale evidence from the review count', () => {
    const c = fixture()
    for (const [decision, current, category] of [
      [DiscoveryDecision.Accepted, true, 'Accepted'], [DiscoveryDecision.AutoAccepted, false, 'Accepted'],
      [DiscoveryDecision.Resolved, true, 'Accepted'], [DiscoveryDecision.Dismissed, true, 'Dismissed'],
      [DiscoveryDecision.Pending, false, 'Earlier']
    ] as const) {
      const row = DiscoveryFinding.fromJS({ ...c.findings![0]!.toJSON(), id: decision + current, current, decision })
      c.findings!.push(row)
      expect(bucket(row)).toBe(category)
    }
    expect(pending(c)).toBe(1)
    const entries = queueEntries([c])
    expect(entries.filter(e => canAccept(e, () => true))).toHaveLength(1)
    expect(entries.map(reviewLabel)).toContain('Auto-accepted')
    expect(entries[0]!.row.focus).toBe('account-account')
    expect(entries[0]!.search).toContain('order worker')
    expect(entries[0]!.evidence).toContain('2 PostgreSQL sessions')
  })

  it('shows scheduled checks separately from observations and manual scans', () => {
    const c = fixture()
    const e = queueEntries([c])[0]!
    expect(reviewLabel(e)).toBe('1 of 3 checks')
    e.finding.ruleNote = 'Incomplete scan.'
    expect(reviewLabel(e)).toBe('Manual review')
    expect(canAccept(e, () => true)).toBe(true)
    expect(canAccept(e, k => k !== 'application:instance:update')).toBe(false)
    e.inference!.link.disposition = LinkDisposition.CheckExisting
    expect(canAccept(e, () => true)).toBe(false)
    expect(reviewLabel(e)).toBe('Check mapping')
    c.schedule!.suspension = 'Connection changed.'
    expect(reviewLabel(e)).toBe('On hold')
    expect(needsAttention(c.schedule)).toBe(true)
  })

  it('distinguishes a client ID hint from recorded ownership', () => {
    const c = fixture('keycloak')
    expect(linkAction(queueEntries([c])[0]!)).toBe('May own client')
    c.findings![0]!.decision = DiscoveryDecision.Dismissed
    expect(linkAction(queueEntries([c])[0]!)).toBe('May own client')
    c.findings![0]!.decision = DiscoveryDecision.Accepted
    expect(linkAction(queueEntries([c])[0]!)).toBe('Owns client')
  })

  it('tracks partial activity, truncated results and unavailable listings', () => {
    const c = fixture()
    for (const run of [{ coverage: 'denied' }, { coverage: 'limited' }, { coverage: 'unavailable' },
      { coverage: 'complete', activityCoverage: 'limited' }, { coverage: 'complete', truncated: true }]) {
      c.schedule!.lastRun = DiscoveryRun.fromJS(run)
      expect(needsAttention(c.schedule)).toBe(true)
    }
    c.schedule!.lastRun = DiscoveryRun.fromJS({ coverage: 'complete', activityCoverage: 'visible' })
    expect(needsAttention(c.schedule)).toBe(false)
  })

  it('starts new rules off, chooses an appropriate scope and copies the saved revision', () => {
    const c = fixture()
    const draft = scheduleDraft(c)
    expect(draft.expectedRevision).toBe('r')
    draft.trustedIds!.push('new')
    expect(c.schedule!.trustedIds).toEqual(['account'])
    for (const provider of ['postgresql', 'keycloak', 'rabbitmq', 'servicebus', 'mongodb', 'redis']) {
      const connection = fixture(provider)
      connection.schedule = undefined
      expect(scheduleDraft(connection)).toMatchObject({
        intervalMinutes: 1440, trustedIds: [], autoAcceptAfter: 0,
        includeInventory: ['servicebus', 'mongodb', 'redis'].includes(provider)
      })
    }
    expect([0, 15, 60, 120, 1440, 10080].map(scheduleLabel)).toEqual([
      'Manual only', 'Every 15 minutes', 'Hourly', 'Every 2 hours', 'Daily', 'Weekly'
    ])
  })
})
