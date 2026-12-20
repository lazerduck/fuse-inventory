import { flushPromises, mount } from '@vue/test-utils'
import { reactive } from 'vue'
import { beforeEach, expect, it, vi } from 'vitest'
import * as components from 'quasar'
import { Quasar } from 'quasar'
import { createMemoryHistory, createRouter } from 'vue-router'
import IntegrationFindings from '../src/components/integrations/IntegrationFindings.vue'

const client = vi.hoisted(() => ({ reviewsList: vi.fn(), healthMonitoringHistory: vi.fn() }))
vi.mock('../src/composables/useFuseClient', () => ({ useFuseClient: () => client }))
const permissions = reactive({ allowed: true })
vi.mock('../src/stores/FuseStore', () => ({
  useFuseStore: () => ({ hasPermission: () => permissions.allowed, appSettings: { healthCheckProvider: 'Kuma' } })
}))

beforeEach(() => {
  permissions.allowed = true
  vi.clearAllMocks()
})

it('links each review once, using the status and timestamp from its latest attempt', async () => {
  const verified = { checkedAt: new Date('2026-01-01T09:00:00Z'), evidence: { status: 'Matched', summary: 'Read matched' } }
  const retried = { checkedAt: new Date('2026-01-01T09:15:00Z'), evidence: { status: 'Unknown', summary: 'Scope unavailable' } }
  client.reviewsList.mockResolvedValue([
    { review: { id: 'r', name: 'Read orders', lastVerified: verified, lastAttempt: retried, history: [retried, verified] } },
    { review: { id: 'new', name: 'Read orders', history: [] } }
  ])
  const router = createRouter({history:createMemoryHistory(),routes:[
    {path:'/',component:{template:'<div />'}},{path:'/reviews',name:'integrationReviews',component:{template:'<div />'}}]})
  await router.push('/')
  const wrapper = mount(IntegrationFindings, {props:{instanceId:'orders'},global:{plugins:[router,[Quasar,{components}]]}})
  await flushPromises()
  const findings = wrapper.findAll('a')
  expect(findings.map(finding => finding.attributes('href'))).toEqual(['/reviews?review=r', '/reviews?review=new'])
  expect(findings[0]!.text()).toContain('Unknown coverage')
  expect(findings[0]!.text()).toContain('Last checked')
  expect(findings[0]!.get('time').attributes('datetime')).toBe(retried.checkedAt.toISOString())
  expect(findings[1]!.text()).toContain('Awaiting first check')
  expect(findings[1]!.find('time').exists()).toBe(false)
  expect(wrapper.text()).not.toContain('Read matched')
  expect(client.healthMonitoringHistory).not.toHaveBeenCalled()
  permissions.allowed=false
  await flushPromises()
  expect(wrapper.text()).not.toContain('Read orders')
  wrapper.unmount()
})
