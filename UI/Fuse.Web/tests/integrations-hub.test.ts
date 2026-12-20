import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { reactive } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'
import { Quasar } from 'quasar'
import * as components from 'quasar'
import Hub from '../src/pages/IntegrationsPage.vue'
import { integrationProviders } from '../src/components/integrations/integrationProviders'

const client = vi.hoisted(() => ({ integrationsList: vi.fn() }))
vi.mock('../src/composables/useFuseClient', () => ({ useFuseClient: () => client }))
const access = reactive({
  keys: [] as string[],
  hasPermission(key: string) { return this.keys.includes(key) }
})
vi.mock('../src/stores/FuseStore', () => ({ useFuseStore: () => access }))
let wrapper: VueWrapper
beforeEach(() => { vi.resetAllMocks(); access.keys = ['sqlintegrations:read', 'sqlintegrations:create'] })
afterEach(() => { wrapper?.unmount(); document.body.innerHTML = '' })
async function render() {
  const blank = { template: '<div />' }
  const names = [...new Set([...integrationProviders.map(p => p.route), 'integrationReviews'])]
  const router = createRouter({ history: createMemoryHistory(), routes: [
    { path: '/', component: Hub }, ...names.map(name => ({ path: '/' + name, name, component: blank }))
  ] })
  await router.push('/')
  wrapper = mount(Hub, { attachTo: document.body, global: { plugins: [router, [Quasar, { components }]] } })
  await flushPromises()
}

it('shows configured connections first and limits the add picker to providers the viewer may create', async () => {
  access.keys.push('servicebusintegrations:read', 'integrationreviews:read')
  client.integrationsList.mockResolvedValue([
    { provider: 'sql', name: 'Orders data', id: 'database' },
    { provider: 'servicebus', name: 'Orders queue', id: 'bus' },
  ])
  await render()
  const rows = wrapper.findAll('.connection')
  expect(rows.map(row => row.get('.connection-name').text())).toEqual(['Orders data', 'Orders queue'])
  expect(rows.map(row => row.get('.connection-type').text())).toEqual(['SQL Server', 'Azure Service Bus'])
  expect(rows[1]!.attributes('href')).toContain('connection=bus')
  expect(wrapper.text()).not.toContain('PostgreSQL')
  await wrapper.findAll('button').find(b => b.text().includes('Add integration'))!.trigger('click')
  await flushPromises()
  const picker = document.querySelector('.picker')!
  const choices = Array.from(picker.querySelectorAll('a'))
  expect(choices).toHaveLength(1)
  expect(choices[0]!.textContent).toContain('SQL Server')
  expect(choices[0]!.getAttribute('href')).toContain('setup=sql')
})

it('reports errors separately from an empty inventory and clears results after permissions change', async () => {
  client.integrationsList.mockRejectedValueOnce(new Error('Temporarily unavailable'))
    .mockResolvedValue([{ provider: 'sql', name: 'Private lab', id: 'one' }])
  await render()
  expect(wrapper.get('[role=alert]').text()).toContain('Retry')
  expect(wrapper.text()).not.toContain('No configured connections')
  await wrapper.get('[role=alert] button').trigger('click')
  await flushPromises()
  expect(wrapper.text()).toContain('Private lab')
  access.keys = ['integrationreviews:read']
  await flushPromises()
  expect(wrapper.text()).not.toContain('Private lab')
  expect(wrapper.text()).toContain('permission to view connections')
  expect(wrapper.text()).not.toContain('Add integration')
  expect(client.integrationsList).toHaveBeenCalledTimes(2)
})

it('keeps setup hidden in an empty read-only inventory and retains the Azure settings link under Tools', async () => {
  access.keys = ['secretproviders:read']
  client.integrationsList.mockResolvedValue([])
  await render()
  expect(wrapper.text()).toContain('No configured connections are visible')
  await wrapper.get('button').trigger('click')
  await flushPromises()
  expect(document.body.querySelector('a[href="/secretProviders"]')?.textContent).toContain('Azure settings')
  expect(wrapper.text()).not.toContain('Add integration')
})
