<template>
  <q-dialog :model-value="true" no-backdrop-dismiss :no-esc-dismiss="busy" aria-labelledby="inventory-edit-title" @update:model-value="close">
    <q-card class="edit-card">
      <header>
        <div>
          <h2 id="inventory-edit-title" ref="heading" tabindex="-1">{{ title }}</h2>
          <div class="fuse-text-muted">{{ summary }}</div>
        </div>
        <q-btn flat round dense icon="close" aria-label="Close bulk edit" :disable="busy" @click="close" />
      </header>
      <div v-if="step !== 'choose'" class="operation text-weight-medium">{{ description }}</div>
      <q-separator />
      <div ref="body" class="edit-body">
        <div v-if="error" role="alert" class="error">{{ error }}</div>
        <div v-if="step === 'choose'" class="settings">
          <q-select v-model="action" label="Change" outlined dense emit-value map-options
            :options="actions" :disable="busy" />
          <q-input v-if="action === Action.FillOwner" v-model="owner" outlined dense label="Owner"
            :disable="busy" hint="Only fills empty Owner fields. Responsibility assignments stay the same." />
          <div v-else>
            <q-select v-model="tag" label="Tag" outlined dense use-input clearable
              :options="options" input-debounce="0" :loading="tags.isLoading.value" :disable="busy"
              @filter="filterTags">
              <template #no-option><q-item><q-item-section>No matching tags</q-item-section></q-item></template>
            </q-select>
            <div v-if="tags.isError.value" role="alert">Tags could not be loaded.
              <q-btn flat dense color="primary" label="Retry" @click="tags.refetch()" />
            </div>
            <p v-else-if="!tags.isLoading.value && !tags.options.value.length">Create a tag in Classification before applying it.</p>
            <p v-else>Other tags will stay on each record.</p>
          </div>
        </div>
        <div v-if="rows.length > 8" class="review-search">
          <InventorySearch v-model="search" label="Find in selection" placeholder="Find in selection" />
          <span role="status">
            Showing {{ visible.length }} of {{ rows.length }}.
            <q-btn v-if="search" flat dense no-caps color="primary" label="Show all" @click="search = ''" />
          </span>
        </div>
        <ul class="review">
          <li v-for="row in visible" :key="row.id">
            <div>
              <router-link v-if="status.get(row.id!) === Status.Updated" class="text-primary" target="_blank" rel="noopener"
                :to="{ name: view, params: { id: row.id } }">{{ rowLabel(row) }} <q-icon name="open_in_new" /></router-link>
              <strong v-else>{{ rowLabel(row) }}</strong>
              <div class="fuse-text-muted">{{ step === 'result' ? 'Before · ' : '' }}{{ currentValue(row) }}</div>
            </div>
            <span v-if="row.id && status.has(row.id)" :class="{ change: ready(row), problem: failed(row) }">
              {{ outcome(row) }}
            </span>
          </li>
        </ul>
        <p v-if="!visible.length" role="status">No matches. Clear search to see the full selection.</p>
      </div>
      <q-separator />
      <footer>
        <span aria-live="polite">{{ scope }}</span>
        <div class="buttons">
          <q-btn v-if="step === 'result' || step === 'uncertain'" flat no-caps label="Done" :disable="busy" @click="close" />
          <q-btn v-else flat no-caps :label="step === 'choose' ? 'Cancel' : 'Back'" :disable="busy" @click="back" />
          <q-btn v-if="step === 'choose'" no-caps unelevated color="primary" label="Review changes"
            :loading="busy" :disable="!valid" @click="submit(true)" />
          <q-btn v-if="step === 'review' && changes.length" no-caps unelevated color="primary"
            :label="confirmLabel" :loading="busy" @click="submit(false)" />
          <q-btn v-if="step === 'review' && !changes.length && !stale.length" no-caps color="primary" label="Done" @click="close" />
          <q-btn v-if="step === 'uncertain'" no-caps color="primary" label="Review latest values" :loading="busy" @click="retry" />
          <q-btn v-else-if="stale.length && !changes.length" no-caps color="primary"
            :label="'Review ' + stale.length + ' skipped'" :loading="busy" @click="retry" />
        </div>
      </footer>
    </q-card>
  </q-dialog>
</template>

<script lang="ts">
export interface InventoryRecord {
  id?: string
  updatedAt?: Date
  revision?: string
  tagIds?: string[]
  owner?: string
}
</script>

<script setup lang="ts" generic="T extends InventoryRecord">
import { computed, nextTick, ref, shallowRef } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import {
  BulkInventoryEdit, InventoryEditRow, InventoryEditTarget as Target,
  InventoryEditAction as Action, InventoryEditStatus as Status
} from 'api/client'
import { Permission } from 'permissions'
import { useFuseClient } from '../../composables/useFuseClient'
import { useFuseStore } from '../../stores/FuseStore'
import { useTags } from '../../composables/useTags'
import { getErrorMessage, getErrorStatus } from '../../utils/error'
import { matchesSearch, searchTerms } from '../../utils/inventorySearch'
import InventorySearch from './InventorySearch.vue'

const props = defineProps<{ target: Target; rows: T[]; noun: string; rowLabel: (row: T) => string }>()
const emit = defineEmits<{ close: [clearSelection: boolean] }>()
const client = useFuseClient()
const cache = useQueryClient()
const store = useFuseStore()
const canReadTags = computed(() => store.hasPermission(Permission.TagsRead))
const tags = useTags(canReadTags)
const key = props.target === Target.Application ? 'applications' : props.target === Target.Platform ? 'platforms' : 'dataStores'
const view = props.target === Target.Application ? 'viewApp' : props.target === Target.Platform ? 'viewPlatform' : 'viewDatastore'
const actions = computed(() => [
  ...(canReadTags.value ? [{ label: 'Add tag', value: Action.AddTag }, { label: 'Remove tag', value: Action.RemoveTag }] : []),
  ...(props.target === Target.Application ? [{ label: 'Fill missing owners', value: Action.FillOwner }] : [])
])
const action = ref(actions.value[0]!.value)
const tag = ref<{ label: string; value: string } | null>(null)
const owner = ref('')
const query = ref('')
const search = ref('')
const options = computed(() => {
  const terms = searchTerms(query.value)
  return tags.options.value.filter(t => matchesSearch(terms, [t.label]))
})
function filterTags(text: string, update: (fn: () => void) => void) {
  update(() => {
    query.value = text
    if (text && tag.value && text !== tag.value.label) tag.value = null
  })
}

const heading = ref<HTMLElement>()
const body = ref<HTMLElement>()
const step = ref<'choose' | 'review' | 'result' | 'uncertain'>('choose')
const clearOnClose = ref(false)
const busy = ref(false)
const error = ref('')
const rows = shallowRef([...props.rows])
const status = shallowRef(new Map<string, Status>())
const valid = computed(() => action.value === Action.FillOwner ? !!owner.value.trim() :
  !!tag.value && canReadTags.value && tags.lookup.value[tag.value.value] === tag.value.label)
const ready = (row: T) => status.value.get(row.id!) === Status.Ready
const failed = (row: T) => [Status.Stale, Status.Missing].includes(status.value.get(row.id!)!)
const changes = computed(() => rows.value.filter(ready))
const failures = computed(() => rows.value.filter(failed))
const stale = computed(() => rows.value.filter(row => status.value.get(row.id!) === Status.Stale))
const updated = computed(() => rows.value.filter(row => status.value.get(row.id!) === Status.Updated).length)
const title = computed(() => step.value === 'choose' ? 'Bulk edit ' + props.noun :
  step.value === 'review' ? 'Review changes' : step.value === 'uncertain' ? 'Save not confirmed' : 'Bulk edit results')
const summary = computed(() => {
  if (step.value === 'choose' || step.value === 'uncertain') return rows.value.length + ' selected'
  const n = step.value === 'review' ? changes.value.length : updated.value
  return n + (step.value === 'review' ? ' to update' : ' updated') + ' · ' +
    (rows.value.length - n - failures.value.length) + ' unchanged · ' + failures.value.length + ' skipped'
})
const scope = computed(() => {
  if (step.value === 'choose') return 'Review before saving'
  if (step.value === 'uncertain') return 'Check the latest values before retrying'
  if (step.value === 'result') return updated.value ? 'Updated in Fuse inventory only' : 'No changes saved'
  if (!changes.value.length) return 'No changes to save'
  return visible.value.length < rows.value.length
    ? 'Search only changes this view. All updates will be saved.'
    : 'Only rows marked for update will change'
})
const description = computed(() => action.value === Action.FillOwner ? 'Fill missing owners with “' + owner.value.trim() + '”'
  : (action.value === Action.AddTag ? 'Add tag “' : 'Remove tag “') + tag.value?.label + '”')
const confirmLabel = computed(() => {
  const verb = action.value === Action.FillOwner ? 'Set owner for' : action.value === Action.AddTag ? 'Add tag to' : 'Remove tag from'
  const count = changes.value.length
  return [verb, count, count === 1 ? props.noun.slice(0, -1) : props.noun].join(' ')
})

function currentValue(row: T) {
  if (action.value === Action.FillOwner) return row.owner?.trim() ? 'Owner · ' + row.owner : 'No owner'
  return row.tagIds?.length ? 'Tags · ' + row.tagIds.map(id => tags.lookup.value[id] ?? 'Unavailable tag').join(', ') : 'No tags'
}
const visible = computed(() => {
  const terms = searchTerms(search.value)
  return rows.value.filter(row => matchesSearch(terms, [props.rowLabel(row), currentValue(row), outcome(row)]))
})
function outcome(row: T) {
  switch (status.value.get(row.id!)) {
    case Status.Ready: return 'Will update'
    case Status.Updated: return 'Updated'
    case Status.Stale: return 'Skipped · record changed'
    case Status.Missing: return 'Skipped · unavailable'
    case Status.Unchanged: return action.value === Action.FillOwner ? 'Already has an owner' :
      action.value === Action.AddTag ? 'Already tagged' : 'Tag absent'
    default: return ''
  }
}
function close() { if (!busy.value) emit('close', clearOnClose.value) }
function back() {
  if (step.value === 'choose') return close()
  backToSettings('')
  void focusStep()
}
function backToSettings(message: string) {
  step.value = 'choose'
  status.value = new Map()
  error.value = message
}
async function focusStep() {
  search.value = ''
  await nextTick()
  if (body.value) body.value.scrollTop = 0
  heading.value?.focus({ preventScroll: true })
}
async function refresh() {
  await cache.invalidateQueries({ queryKey: [key] }, { throwOnError: true })
  if (props.target === Target.Application) void cache.invalidateQueries({ queryKey: ['applicationCompleteness'] })
}

// Refresh the affected records before previewing again. A retry never performs a write.
async function retry() {
  busy.value = true
  error.value = ''
  try {
    await refresh()
    const current = new Map(cache.getQueryData<T[]>([key])?.map(row => [row.id, row]))
    const retryRows = step.value === 'uncertain' ? rows.value : stale.value
    rows.value = retryRows.map(row => current.get(row.id) ?? row)
    status.value = new Map()
  } catch {
    error.value = 'Could not refresh the records. Try again.'
    return
  } finally { busy.value = false }
  step.value = 'choose'
  if (!valid.value) {
    error.value = 'Choose a current tag to review the change.'
    return
  }
  await submit(true)
}
async function submit(preview: boolean) {
  if (busy.value || (preview ? !valid.value : !changes.value.length)) return
  const batch = preview ? rows.value : changes.value
  busy.value = true
  error.value = ''
  try {
    const fill = action.value === Action.FillOwner
    const response = await client.inventoryBulkEdit(new BulkInventoryEdit({
      preview, target: props.target, action: action.value,
      owner: fill ? owner.value.trim() : undefined, tagId: fill ? undefined : tag.value?.value,
      tagName: fill ? undefined : tag.value?.label,
      rows: batch.map(row => new InventoryEditRow({ id: row.id, updatedAt: row.updatedAt, revision: row.revision }))
    }))
    const next = new Map(status.value)
    const results = new Map(response.results?.map(row => [row.id, row.status]))
    for (const row of batch) {
      const result = results.get(row.id)
      if (!row.id || !result || (!preview && result === Status.Ready)) throw new Error('Could not verify every result. Check the list before retrying.')
      next.set(row.id, result)
    }
    status.value = next
    step.value = preview ? 'review' : 'result'
    if (!preview) {
      clearOnClose.value = true
      try { await refresh() } catch { error.value = 'The save completed. Reload the list to see the latest values.' }
    }
    await focusStep()
  } catch (err) {
    const code = getErrorStatus(err)
    if (code === 403 || code === 401) {
      backToSettings('You no longer have permission for this change. Nothing was saved.')
    } else if (code === 409) {
      tag.value = null
      void tags.refetch()
      backToSettings('The tag changed or was removed. Choose a tag again.')
    } else if (preview || code === 400) {
      backToSettings(getErrorMessage(err, 'Could not check the selection.'))
    } else {
      // The write may have committed before the connection failed. Do not replay it.
      step.value = 'uncertain'
      rows.value = batch
      status.value = new Map()
      clearOnClose.value = true
      error.value = 'The server did not confirm the save. Some changes may already be in Fuse.'
      void refresh().catch(() => {})
    }
    await focusStep()
  } finally { busy.value = false }
}
</script>

<style scoped>
.edit-card { width: 740px; max-width: calc(100vw - 24px); max-height: 90dvh; display: flex; flex-direction: column; overflow: hidden; color: var(--fuse-text); }
header, footer, .buttons, li, .review-search { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
header, footer, .edit-body { padding: 18px 24px; }
header, footer { flex-shrink: 0; }
h2 { font-size: 21px; font-weight: 600; line-height: 1.35; margin: 0 0 4px; outline: none; }
.edit-body { min-height: 0; overflow-y: auto; overflow-wrap: anywhere; }
.settings { display: grid; grid-template-columns: 1fr 1.5fr; gap: 16px; }
.settings > * { min-width: 0; }
p, footer > span, .review-search span { color: var(--fuse-text-muted); font-size: 13px; margin: 6px 0 0; }
.operation { padding: 12px 24px; background: var(--fuse-accent-soft); overflow: auto; max-height: 20dvh; overflow-wrap: anywhere; }
.review { list-style: none; margin: 16px 0 0; padding: 0; }
li { padding: 10px 0; border-top: 1px solid var(--fuse-panel-border); }
li > span { text-align: right; }
.change { color: var(--q-primary); font-weight: 600; }
.problem, .error { color: var(--q-negative); }
.error { margin-bottom: 12px; }
.review-search { margin-top: 12px; }
.buttons { flex-shrink: 0; max-width: 100%; }
@media (max-width: 600px) {
  .settings { grid-template-columns: 1fr; }
  header, footer, .edit-body { padding: 14px; }
  footer, .review-search, .buttons { flex-wrap: wrap; }
  .buttons { width: 100%; }
}
</style>
