import { flushPromises, mount } from '@vue/test-utils'
import { reactive } from 'vue'
import * as components from 'quasar'
import { QCheckbox, QForm, QInput, QSelect, Quasar } from 'quasar'
import { beforeEach, expect, it, vi } from 'vitest'
import { ApplicationInstanceDependency, BrokerQueue, Identity, InstanceAccessRow } from '../src/api/client'
import ServiceBusDependencyAccess from '../src/components/applications/ServiceBusDependencyAccess.vue'

const client = vi.hoisted(() => ({ serviceBusIntegrationAll: vi.fn(), checkDependencyServiceBusAccess: vi.fn(), reviewsRefresh: vi.fn() }))
vi.mock('../src/composables/useFuseClient', () => ({ useFuseClient: () => client }))
const store = reactive({ permissions: [] as string[], hasPermission(key: string) { return this.permissions.includes(key) } })
vi.mock('../src/stores/FuseStore', () => ({ useFuseStore: () => store }))

const dependency = ApplicationInstanceDependency.fromJS({ id: 'dependency', authKind: 'Identity', identityId: 'worker', targetId: 'bus' })
const identity = Identity.fromJS({ id: 'worker', name: 'Worker', kind: 'AzureManagedIdentity', azurePrincipal: { tenantId: 'tenant', objectId: 'object' } })
const row = InstanceAccessRow.fromJS({ reviewId: 'review', expected: ['Sender on queue orders'], checkedAt: '2026-10-01T12:00:00Z',
  status: 'Matched', observed: ['Azure Service Bus Data Sender on namespace billing', 'Scope: /subscriptions/example'] })
function panel(rows: InstanceAccessRow[] = [], actor = identity) {
  return mount(ServiceBusDependencyAccess, { props: { applicationId: 'app', instanceId: 'production', dependency,
    identity: actor, targetName: 'Billing bus', knownQueues: [new BrokerQueue({ name: 'invoices' })], rows,
    canEditDependency: true }, global: { plugins: [[Quasar, { components }]] } })
}
beforeEach(() => {
  vi.resetAllMocks()
  store.permissions = ['integrationreviews:manage', 'integrationreviews:refresh']
  client.serviceBusIntegrationAll.mockResolvedValue([{ messageBrokerId: 'bus', name: 'Read-only', id: 'connection' }])
})

it('uses the dependency identity and its one connection, retries the same bound request, and shows the observed scope inline', async () => {
  client.checkDependencyServiceBusAccess.mockRejectedValueOnce(new Error('Connection interrupted')).mockResolvedValue(row)
  const wrapper = panel()
  await flushPromises()
  expect(wrapper.findAllComponents(QSelect).map(c => c.props('label'))).toEqual(['Action'])
  expect(wrapper.get('datalist option').attributes('value')).toBe('invoices')
  expect(wrapper.getComponent(QInput).get('input').attributes('list')).toBe(wrapper.get('datalist').attributes('id'))
  await wrapper.getComponent(QInput).get('input').setValue(' orders ')
  await wrapper.getComponent(QForm).trigger('submit')
  await flushPromises()
  expect(wrapper.get('[role="alert"]').text()).toContain('Connection interrupted')
  await wrapper.getComponent(QForm).trigger('submit')
  await flushPromises()
  expect(client.checkDependencyServiceBusAccess).toHaveBeenCalledTimes(2)
  expect(client.checkDependencyServiceBusAccess.mock.calls[0]!.slice(0, 4)).toEqual(['app','production','dependency',
    expect.objectContaining({ identityId: 'worker', integrationId: 'connection', queue: 'orders', role: 'Sender', queueOnly: false })])
  expect(client.checkDependencyServiceBusAccess.mock.calls[0]![3]).toEqual(client.checkDependencyServiceBusAccess.mock.calls[1]![3])
  expect(wrapper.get('article').text()).toContain('Azure Service Bus Data Sender on namespace billing')
  expect(wrapper.get('details').attributes('open')).toBeUndefined()
  expect(wrapper.emitted('changed')).toHaveLength(1)
  wrapper.unmount()
})

it('asks for a connection only when the same broker has several and keeps the requested role and bound scope', async () => {
  client.serviceBusIntegrationAll.mockResolvedValue([
    { id: 'first', messageBrokerId: 'bus' }, { id: 'second', messageBrokerId: 'bus' }, { id: 'unrelated', messageBrokerId: 'other' }
  ])
  client.checkDependencyServiceBusAccess.mockResolvedValue(row)
  const wrapper = panel()
  await flushPromises()
  const [source, action] = wrapper.findAllComponents(QSelect)
  expect(source!.props('modelValue')).toBeUndefined()
  expect(source!.props('options')?.map(x => x.id)).toEqual(['first', 'second'])
  await wrapper.getComponent(QInput).get('input').setValue('invoices')
  source!.vm.$emit('update:modelValue', 'second')
  action!.vm.$emit('update:modelValue', 'Receiver')
  wrapper.getComponent(QCheckbox).vm.$emit('update:modelValue', true)
  await flushPromises()
  await wrapper.getComponent(QForm).trigger('submit')
  await flushPromises()
  expect(client.checkDependencyServiceBusAccess).toHaveBeenCalledWith('app','production','dependency',
    expect.objectContaining({ integrationId:'second', role:'Receiver', queueOnly:true }), expect.any(AbortSignal))
  wrapper.unmount()
})

it('keeps existing results accessible to readers and lets a refresh-only user recheck without creating a review', async () => {
  store.permissions = []
  const wrapper = panel([row])
  await flushPromises()
  expect(wrapper.text()).toContain('Matches expectation')
  expect(wrapper.text()).not.toContain('Check again')
  store.permissions = ['integrationreviews:refresh']
  await flushPromises()
  await wrapper.findAll('button').find(b => b.text().includes('Check again'))!.trigger('click')
  expect(client.reviewsRefresh).toHaveBeenCalledWith('review', expect.any(AbortSignal))
  expect(wrapper.text()).not.toContain('Add queue')
  expect(client.serviceBusIntegrationAll).not.toHaveBeenCalled()
  expect(client.checkDependencyServiceBusAccess).not.toHaveBeenCalled()
  wrapper.unmount()
})

it('explains an unbound identity without contacting Azure or offering a check', async () => {
  const wrapper = panel([], Identity.fromJS({ id: 'worker', name: 'Worker', kind: 'AzureManagedIdentity' }))
  await flushPromises()
  expect(wrapper.text()).toContain('Add the tenant and principal object IDs')
  expect(wrapper.find('form').exists()).toBe(false)
  expect(client.serviceBusIntegrationAll).not.toHaveBeenCalled()
  wrapper.unmount()
})
