import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mount, flushPromises, type VueWrapper } from '@vue/test-utils'
import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import * as Components from 'quasar'
import { Quasar, Dialog, QBtn, QInput, QCheckbox } from 'quasar'
import {
  AuthKind, BulkAccountStatus as Status, BulkCreateAccounts, BulkAssignGrants,
  Privilege, SecretBindingKind, TargetKind
} from 'api/client'
import BulkAccountsDialog from '../src/components/accounts/BulkAccountsDialog.vue'
import AccountTargetPicker from '../src/components/accounts/AccountTargetPicker.vue'
import GrantAccountPicker from '../src/components/accounts/GrantAccountPicker.vue'
import CloneTargetPicker from '../src/components/CloneTargetPicker.vue'
import { hasUnsavedChanges } from '../src/composables/useUnsavedChanges'

const api = vi.hoisted(() => ({
  accountBulkCreate: vi.fn(), accountBulkGrants: vi.fn(),
  accountCloneTargets: async () => [{ id: 'target', label: 'Test SQL', environmentName: 'Test' }],
  applicationAll: async () => [], dataStoreAll: async () => [{ id: 'target', kind: 'SQL Server', name: 'Test SQL' }],
  messageBrokerAll: async () => [], externalResourceAll: async () => [], sqlIntegrationAll: async () => [],
  environmentAll: async () => [], secretProviderAll: async () => [], tagAll: async () => []
}))
vi.mock('../src/stores/FuseStore', () => ({ useFuseStore: () => ({ hasPermission: () => true }) }))
vi.mock('../src/composables/useFuseClient', () => ({ useFuseClient: () => api }))
const target = { id: 'target', kind: TargetKind.DataStore, label: 'Test SQL', storeKind: 'SQL Server' }
const source = {
  id: 'source', targetId: 'original', targetKind: TargetKind.DataStore,
  userName: 'service', authKind: AuthKind.UserPassword, parameters: { example: 'value' }, tagIds: ['tag'],
  secretBinding: { kind: SecretBindingKind.PlainReference, plainReference: 'saved/reference' },
  grants: [{ id: 'old', database: 'Orders', privileges: [Privilege.Select] }]
}
let wrapper: VueWrapper
let cache: QueryClient
async function render(props = {}) {
  cache = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  wrapper = mount(BulkAccountsDialog, {
    props: { mode: 'create', canSubmit: true, ...props },
    global: {
      plugins: [[Quasar, { components: Components, plugins: { Dialog } }], [VueQueryPlugin, { queryClient: cache }]],
      stubs: { QDialog: { template: '<div><slot /></div>' } }
    }
  })
  await flushPromises()
}
function button(label: string) {
  return wrapper.findAllComponents(QBtn).find(b => b.props('label') === label)!
}
async function click(label: string) {
  await button(label).trigger('click')
  await flushPromises()
}
async function field(label: string, value: string) {
  wrapper.findAllComponents(QInput).find(x => x.props('label') === label)!.vm.$emit('update:modelValue', value)
  await flushPromises()
}
async function choose(label: string, value: boolean | string[]) {
  wrapper.findAllComponents(QCheckbox).find(x => x.props('label') === label)!.vm.$emit('update:modelValue', value)
  await flushPromises()
}
async function fill(names = 'reader\tsecret/reader\nwriter') {
  wrapper.getComponent(AccountTargetPicker).vm.$emit('update:modelValue', [target])
  await field('Usernames', names)
}
beforeEach(() => {
  api.accountBulkCreate.mockImplementation(async (body: BulkCreateAccounts) => ({
    applied: !body.preview, results: body.rows!.map(r => ({ id: r.id, status: Status.Added }))
  }))
})
afterEach(() => { wrapper?.unmount(); cache?.clear(); vi.restoreAllMocks(); vi.clearAllMocks() })

describe('account batches', () => {
  it('reviews pasted names directly, sends only active secret fields and retries the exact approved rows', async () => {
    await render()
    expect(hasUnsavedChanges()).toBe(false)
    await fill()
    expect(hasUnsavedChanges()).toBe(true)
    expect(wrapper.text()).toContain('2 accounts to review')
    await click('Review accounts')
    const preview = api.accountBulkCreate.mock.calls[0]![0] as BulkCreateAccounts
    expect(preview.preview).toBe(true)
    const rows = JSON.parse(JSON.stringify(preview)).rows
    expect(rows).toHaveLength(2)
    expect(rows[0].account.secretBinding).toEqual({ kind: 'PlainReference', plainReference: 'secret/reader' })
    expect(rows[1].account.secretBinding).toEqual({ kind: 'None' })
    expect(JSON.stringify(localStorage) + JSON.stringify(sessionStorage)).not.toContain('secret/reader')
    api.accountBulkCreate.mockRejectedValueOnce(new Error('Network error'))
    await click('Create 2 accounts')
    expect(wrapper.text()).toContain('retry these same changes')
    await click('Create 2 accounts')
    for (const [request] of api.accountBulkCreate.mock.calls.slice(1)) {
      expect(request.preview).toBe(false)
      expect(JSON.parse(JSON.stringify(request)).rows).toEqual(rows)
    }
    expect(wrapper.text()).toContain('2 accounts created')
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('requires explicit skip and never submits the skipped account even after an unrelated edit', async () => {
    await render()
    await fill()
    const duplicate = async (body: BulkCreateAccounts) => ({
      applied: false, results: body.rows!.map((r, i) => ({ id: r.id, status: i ? Status.Duplicate : Status.Added }))
    })
    api.accountBulkCreate.mockImplementationOnce(duplicate).mockImplementationOnce(duplicate)
    await click('Review accounts')
    expect(wrapper.text()).not.toContain('Saved in Fuse')
    expect(button('Create 1 account').props('disable')).toBe(true)
    await choose('Skip 1 duplicate', true)
    await click('Edit')
    await field('Username', 'reader2')
    await click('Update review')
    expect(button('Create 1 account').props('disable')).toBe(false)
    await click('Create 1 account')
    const command = api.accountBulkCreate.mock.calls[2]![0]
    expect(command.rows).toHaveLength(1)
    expect(command.rows[0].account.userName).toBe('reader2')
    expect(wrapper.text()).toContain('1 account created · 1 skipped')
  })

  it('can leave out one account and find it again in a long review without changing the other rows', async () => {
    await render()
    await fill(Array.from({ length: 100 }, (_, i) => 'user-' + i).join('\n'))
    await click('Review accounts')
    await wrapper.get('input[aria-label="Find by account or target"]').setValue('user-97')
    expect(wrapper.get('.review-scope').text().replace(/\s+/g, ' ')).toContain('Showing 1 of 100. All 100 accounts will be created.')
    expect(wrapper.findAll('article')).toHaveLength(1)
    await click('Edit')
    await click('Skip this account')
    expect(wrapper.text()).toContain('99 accounts to create')
    await click('Create 99 accounts')
    const saved = api.accountBulkCreate.mock.calls[1]![0] as BulkCreateAccounts
    expect(saved.rows).toHaveLength(99)
    expect(saved.rows!.some(r => r.account?.userName === 'user-97')).toBe(false)
  })

  it('rejects ambiguous paste, empty usernames and oversized batches before sending', async () => {
    await render()
    for (const text of ['reader\tref\toops', '\tsecret/ref', 'user\n'.repeat(101)]) {
      await fill(text)
      expect(button('Review accounts').props('disable')).toBe(true)
      expect(wrapper.find('[role="alert"]').exists()).toBe(true)
    }
    expect(api.accountBulkCreate).not.toHaveBeenCalled()
  })

  it('shows server errors without reporting success and prevents confirmation', async () => {
    await render()
    await fill('reader')
    api.accountBulkCreate.mockImplementationOnce(async (body: BulkCreateAccounts) => ({
      applied: false, results: [{ id: body.rows![0]!.id, status: Status.Blocked, error: 'Invalid tag' }]
    }))
    await click('Review accounts')
    expect(wrapper.text()).toContain('Nothing was saved')
    expect(wrapper.text()).toContain('Invalid tag')
    expect(button('Create accounts').props('disable')).toBe(true)
    await click('Back')
    expect(wrapper.find('textarea').element.value).toBe('reader')
  })

  it('clones the saved settings with fresh grant IDs and opts into shared secret references explicitly', async () => {
    await render({ mode: 'clone', source })
    wrapper.getComponent(CloneTargetPicker).vm.$emit('update:modelValue', await api.accountCloneTargets())
    await flushPromises()
    await click('Review 1 copy')
    const copy = api.accountBulkCreate.mock.calls[0]![0].rows[0].account
    expect(copy.parameters).toEqual(source.parameters)
    expect(copy.tagIds).toEqual(['tag'])
    expect(copy.grants[0].id).toBeUndefined()
    expect(copy.grants[0].privileges).toEqual([Privilege.Select])
    expect(copy.secretBinding.kind).toBe(SecretBindingKind.None)
    expect(wrapper.text()).toContain('No secret reference')
    await click('Back')
    await choose('Reuse the original secret reference', true)
    await click('Review 1 copy')
    expect(wrapper.text()).toContain('saved/reference')
    await click('Edit')
    await field('Username', 'custom')
    await click('Update review')
    await click('Back')
    await choose('Reuse the original secret reference', false)
    await click('Review 1 copy')
    expect(wrapper.text()).not.toContain('saved/reference')
    expect(wrapper.text()).toContain('custom')
    expect(source.userName).toBe('service')
  })

  it('limits grants to one target and commits only accounts that need added privileges', async () => {
    const updatedAt = new Date()
    const accounts = ['reader', 'writer', 'other'].map(id => ({
      id, updatedAt, userName: id, targetKind: target.kind, targetId: id === 'other' ? 'other' : 'target'
    }))
    await render({ mode: 'grants', accounts })
    wrapper.getComponent(AccountTargetPicker).vm.$emit('update:modelValue', [target])
    await flushPromises()
    const picker = wrapper.getComponent(GrantAccountPicker)
    expect(picker.props('accounts')).toHaveLength(2)
    picker.vm.$emit('update:modelValue', ['reader', 'writer'])
    await flushPromises()
    await click('Choose grants')
    expect(wrapper.text()).not.toContain('Schema')
    await field('Databases', 'Orders\nReporting\nOrders')
    await choose('Select', [Privilege.Select])
    api.accountBulkGrants.mockImplementation(async (body: BulkAssignGrants) => ({
      applied: !body.preview,
      results: body.accounts!.map(a => a.id === 'reader' ? { id: a.id, status: Status.Unchanged } :
        { id: a.id, status: Status.Extended, additions: [{ database: 'Reporting', privileges: [Privilege.Select] }] })
    }))
    await click('Review grants')
    const request = api.accountBulkGrants.mock.calls[0]![0] as BulkAssignGrants
    expect(request.preview).toBe(true)
    expect(request.targetId).toBe('target')
    expect(request.grants!.map(g => g.database)).toEqual(['Orders', 'Reporting'])
    expect(request.accounts![0]!.updatedAt).toEqual(updatedAt)
    expect(wrapper.text()).toContain('Add Select on Reporting')
    expect(wrapper.text()).toContain('Already has all requested privileges')
    await click('Add grants to 1 account')
    expect(api.accountBulkGrants.mock.calls[1]![0].accounts).toEqual([{ id: 'writer', updatedAt }])
    expect(api.accountBulkGrants.mock.calls[1]![0].preview).toBe(false)
    expect(api.accountBulkCreate).not.toHaveBeenCalled()
  })

  it('revoking permission disables an open review', async () => {
    await render()
    await fill()
    await click('Review accounts')
    await wrapper.setProps({ canSubmit: false })
    expect(button('Create 2 accounts').props('disable')).toBe(true)
    button('Create 2 accounts').vm.$emit('click')
    await flushPromises()
    expect(api.accountBulkCreate).toHaveBeenCalledTimes(1)
  })

  it('asks before discarding an in-memory draft', async () => {
    await render()
    await fill()
    let accept = () => {}
    const confirm = vi.spyOn(Dialog, 'create').mockImplementation(() => {
      const chain = {
        onOk(cb: () => void) { accept = cb; return chain },
        onCancel() { return chain },
        onDismiss() { return chain },
        hide() { return chain },
        update() { return chain }
      }
      return chain
    })
    await click('Cancel')
    expect(confirm).toHaveBeenCalled()
    expect(wrapper.emitted('close')).toBeUndefined()
    accept()
    await flushPromises()
    expect(wrapper.emitted('close')).toEqual([[]])
  })
})
