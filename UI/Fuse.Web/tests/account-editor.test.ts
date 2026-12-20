import { afterEach, expect, it, vi } from 'vitest'
import { mount, flushPromises, type VueWrapper } from '@vue/test-utils'
import { defineComponent } from 'vue'
import { createPinia } from 'pinia'
import { createRouter, createMemoryHistory } from 'vue-router'
import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { Notify } from 'quasar'
import { useAccountEdit } from '../src/pages/account-edit/composables/useAccountEdit'
import { useFuseStore } from '../src/stores/FuseStore'
import { SecurityPosture, TargetKind } from 'api/client'
import { confirmNavigation, hasUnsavedChanges } from '../src/composables/useUnsavedChanges'
const api = vi.hoisted(() => {
  const methods: Record<string, ReturnType<typeof vi.fn>> = {}
  return new Proxy(methods, { get(target, name: string) {
    return target[name] ??= vi.fn().mockResolvedValue([])
  } })
})
vi.mock('../src/composables/useFuseClient', () => ({ useFuseClient: () => api }))
Object.assign(Notify, { create: vi.fn() })
let wrapper: VueWrapper | undefined
let client: QueryClient
afterEach(() => { wrapper?.unmount(); client?.clear(); vi.clearAllMocks() })

async function render(create = false, target = { targetKind: TargetKind.Application, targetId: 'instance' }) {
  const saved = { id: 'one', userName: 'Original', ...target, grants: [], tagIds: [] }
  api.accountGET!.mockResolvedValue(saved)
  api.accountPUT!.mockImplementation(async () => saved)
  api.accountPOST!.mockResolvedValue(saved)
  api.applicationAll!.mockResolvedValue([{ id: 'app', name: 'App', instances: [{ id: 'instance' }] }])
  const router = createRouter({ history: createMemoryHistory(), routes: [
    { path: '/accounts', name: 'accounts', component: { template: '<div />' } },
    { path: '/accounts/create', name: 'accountCreate', component: { template: '<div />' } },
    { path: '/accounts/:id/edit', name: 'accountEdit', component: { template: '<div />' } }
  ] })
  router.beforeEach(() => confirmNavigation())
  await router.push('/accounts')
  await router.push(create ? '/accounts/create' : '/accounts/one/edit')
  client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  let editor!: ReturnType<typeof useAccountEdit>
  const pinia = createPinia()
  useFuseStore(pinia).securityPosture = SecurityPosture.Unrestricted
  useFuseStore(pinia).posturePermissions = ['accounts:read', 'accounts:create', 'accounts:update']
  wrapper = mount(defineComponent({ setup() { editor = useAccountEdit(); return () => null } }), {
    global: { plugins: [pinia, router, [VueQueryPlugin, { queryClient: client }]] }
  })
  await flushPromises()
  return { editor, router }
}
it('stays after Save, retains a failed edit, and returns to the list after Save and close', async () => {
  const { editor, router } = await render()
  expect(hasUnsavedChanges()).toBe(false)
  editor.form.value.userName = 'Edited'
  api.accountGET!.mockResolvedValue({ id: 'one', userName: 'Edited', targetKind: 'Application', targetId: 'instance' })
  editor.handleSave()
  await flushPromises()
  expect(api.accountPUT).toHaveBeenCalledOnce()
  expect(router.currentRoute.value.name).toBe('accountEdit')
  expect(hasUnsavedChanges()).toBe(false)
  editor.form.value.userName = 'Retry me'
  api.accountPUT!.mockRejectedValueOnce(new Error('offline'))
  editor.handleSave(true)
  await flushPromises()
  expect(router.currentRoute.value.name).toBe('accountEdit')
  expect(editor.form.value.userName).toBe('Retry me')
  expect(hasUnsavedChanges()).toBe(true)
  editor.handleSave(true)
  await flushPromises()
  expect(router.currentRoute.value.name).toBe('accounts')
})
it('opens the created record without a false unsaved-change prompt', async () => {
  const { editor, router } = await render(true)
  expect(hasUnsavedChanges()).toBe(false)
  editor.form.value.userName = 'New'
  editor.handleSave()
  await flushPromises()
  expect(api.accountPOST).toHaveBeenCalledOnce()
  expect(router.currentRoute.value.name).toBe('accountEdit')
})
it('does not save when edit permissions are revoked', async () => {
  const { editor } = await render()
  editor.form.value.userName = 'Edited'
  editor.fuseStore.securityPosture = SecurityPosture.RestrictedEditing
  editor.fuseStore.posturePermissions = ['accounts:read']
  editor.handleSave()
  await flushPromises()
  expect(api.accountPUT).not.toHaveBeenCalled()
  expect(hasUnsavedChanges()).toBe(true)
})

it('preserves the saved target while its catalogue loads and across a later limited catalogue', async () => {
  let loadStores!: (stores: { id: string; name: string }[]) => void
  api.dataStoreAll!.mockReturnValueOnce(new Promise(resolve => { loadStores = resolve }))
  const { editor } = await render(false, { targetKind: TargetKind.DataStore, targetId: 'orders' })
  expect(editor.form.value.targetId).toBe('orders')
  expect(editor.targetOptions.value).toContainEqual({ value: 'orders', label: 'Saved target · orders' })
  expect(hasUnsavedChanges()).toBe(false)

  loadStores([{ id: 'other', name: 'Other' }, { id: 'orders', name: 'Orders' }])
  await flushPromises()
  expect(editor.targetOptions.value.find(option => option.value === 'orders')?.label).toBe('Orders')
  client.setQueryData(['dataStores'], [{ id: 'other', name: 'Other' }])
  await flushPromises()
  expect(hasUnsavedChanges()).toBe(false)
  editor.form.value.userName = 'Edited'
  editor.handleSave()
  await flushPromises()
  expect(api.accountPUT).toHaveBeenCalledWith('one', expect.objectContaining({ targetKind: TargetKind.DataStore, targetId: 'orders' }))
})

it('retains a legacy application target and only retargets on explicit selection', async () => {
  api.messageBrokerAll!.mockResolvedValueOnce([{ id: 'first' }, { id: 'second' }])
  const { editor } = await render(false, { targetKind: TargetKind.Application, targetId: 'app' })
  expect(editor.form.value.targetId).toBe('app')
  expect(editor.targetOptions.value).toContainEqual({ value: 'app', label: 'App (application)' })
  expect(hasUnsavedChanges()).toBe(false)
  editor.form.value.targetKind = TargetKind.MessageBroker
  await flushPromises()
  expect(editor.form.value.targetId).toBe('first')
  editor.form.value.targetId = 'second'
  editor.handleSave()
  await flushPromises()
  expect(api.accountPUT).toHaveBeenCalledWith('one', expect.objectContaining({ targetKind: TargetKind.MessageBroker, targetId: 'second' }))
})

it('selects an initial target for a new account when its broker options arrive, keeping other edits dirty', async () => {
  let loadBrokers!: (brokers: { id: string }[]) => void
  api.messageBrokerAll!.mockReturnValueOnce(new Promise(resolve => { loadBrokers = resolve }))
  const { editor } = await render(true)
  expect(editor.form.value.targetId).toBe('instance')
  editor.form.value.targetKind = TargetKind.MessageBroker
  editor.form.value.userName = 'New'
  await flushPromises()
  expect(editor.form.value.targetId).toBeNull()
  loadBrokers([{ id: 'orders-broker' }])
  await flushPromises()
  expect(editor.form.value.targetId).toBe('orders-broker')
  expect(hasUnsavedChanges()).toBe(true)
  editor.handleSave()
  await flushPromises()
  expect(api.accountPOST).toHaveBeenCalledWith(expect.objectContaining({ targetId: 'orders-broker', userName: 'New' }))
})
