<template>
  <q-card class="content-card q-mb-md">
    <q-card-section class="dialog-header">
      <div class="text-h6">Application Details</div>
    </q-card-section>
    <q-separator />
    <q-banner v-if="conflict" class="bg-orange-1 text-dark" role="alert">
      <strong>This application has changed since you opened it.</strong>
      <div>Review the saved changes below. Your draft is still here.</div>
      <ul class="conflict-list">
        <li v-for="change in changes" :key="change.label">
          <strong>{{ change.label }}</strong> · Saved as {{ change.saved }}
          <span v-if="change.edited"> · Your edit is {{ change.edited }}</span>
        </li>
      </ul>
      <div>Keep my edits applies your edited fields over the latest version. Review the result before saving.</div>
      <template #action>
        <q-btn flat label="Discard my edits" @click="useLatest(false)" />
        <q-btn color="primary" label="Keep my edits" @click="useLatest(true)" />
      </template>
    </q-banner>
    <q-form ref="formRef" @submit.prevent="handleSubmit(false)">
      <DocumentationFields :values="form" v-if="missingFields?.length" :fields="missingFields" />
      <q-card-section>
        <div class="form-grid">
          <q-input :readonly="disabled" v-model="form.name" label="Name" dense outlined
            aria-required="true" lazy-rules hide-bottom-space :rules="[value => !!value?.trim() || 'Enter an application name']">
            <template #append><span class="text-caption fuse-text-muted">Required</span></template>
          </q-input>
          <q-input :readonly="disabled" v-model="form.version" data-doc-field="version" label="Version" dense outlined />
          <q-input :readonly="disabled" v-model="form.owner" data-doc-field="owner" label="Owner" dense outlined
            hint="Used in documentation checks" />
          <q-input :readonly="disabled" v-model="form.framework" data-doc-field="framework" label="Framework" dense outlined />
          <q-input :readonly="disabled" v-model="form.repositoryUri" label="Repository URI" dense outlined />
          <q-select
            :readonly="disabled"
            v-model="form.icon"
            :options="iconOptions"
            label="Icon"
            dense
            outlined
            emit-value
            map-options
            clearable
          >
            <template #prepend>
              <q-icon :name="form.icon || DEFAULT_APPLICATION_ICON" />
            </template>
            <template #option="scope">
              <q-item v-bind="scope.itemProps">
                <q-item-section avatar>
                  <q-icon :name="scope.opt.value" />
                </q-item-section>
                <q-item-section>
                  <q-item-label>{{ scope.opt.label }}</q-item-label>
                </q-item-section>
              </q-item>
            </template>
          </q-select>
          <TagSelect :readonly="disabled" v-model="form.tagIds" />
          <q-input
            :readonly="disabled"
            v-model="form.description" data-doc-field="description"
            type="textarea"
            label="Description"
            dense
            outlined
            autogrow
            class="full-span"
          />
          <q-input
            :readonly="disabled"
            v-model="form.notes"
            type="textarea"
            label="Notes"
            dense
            outlined
            autogrow
            class="full-span"
          />
        </div>
      </q-card-section>
      <q-separator />
      <q-card-actions align="right">
        <q-btn flat label="Cancel" @click="cancelEdit" />
        <q-btn v-if="showDelete" flat label="Delete Application" color="negative" class="q-mr-auto" @click="emit('delete')" />
        <SaveStatus :dirty="draft.isDirty.value" :saving="loading" :saved="draft.hasSaved.value" />
        <q-btn outline color="primary" label="Save and close" :loading="loading" :disable="disabled || conflict" @click="saveAndClose()" />
        <q-btn v-if="hasNext" outline color="primary" label="Save and next" :loading="loading" :disable="disabled || conflict" @click="saveAndClose('next')" />
        <q-btn color="primary" type="submit" label="Save" :loading="loading" :disable="disabled || conflict" aria-keyshortcuts="Control+s Meta+s" title="Save (Ctrl/Cmd+S)" />
      </q-card-actions>
    </q-form>
  </q-card>
</template>

<script setup lang="ts">
import DocumentationFields from './DocumentationFields.vue'
import { useUnsavedChanges } from '../../composables/useUnsavedChanges'
import { useSaveShortcut } from '../../composables/useSaveShortcut'
import SaveStatus from '../shared/SaveStatus.vue'
import { computed, reactive, ref, shallowRef, watch } from 'vue'
import type { QForm } from 'quasar'
import type { Application } from 'api/client'
import TagSelect from '../tags/TagSelect.vue'
import { APPLICATION_ICON_OPTIONS, DEFAULT_APPLICATION_ICON } from '../../constants/applicationIcons'

interface ApplicationFormModel {
  name: string
  version: string
  description: string
  owner: string
  notes: string
  framework: string
  repositoryUri: string
  icon: string
  tagIds: string[]
}

interface Props {
  initialValue?: Partial<Application> | null
  tagNames?: Record<string, string>
  loading?: boolean
  showDelete?: boolean
  disabled?: boolean
  missingFields?: string[]
  hasNext?: boolean
}

interface Emits {
  (e: 'submit', value: ApplicationFormModel & { expectedRevision?: string }, close: boolean | 'next'): void
  (e: 'cancel'): void
  (e: 'delete'): void
}

const props = withDefaults(defineProps<Props>(), {
  initialValue: null,
  loading: false,
  showDelete: true,
  disabled: false
})
const emit = defineEmits<Emits>()

const iconOptions = APPLICATION_ICON_OPTIONS

function fields(value?: Partial<Application> | null): ApplicationFormModel {
  return {
    name: value?.name ?? '',
    version: value?.version ?? '',
    description: value?.description ?? '',
    owner: value?.owner ?? '',
    notes: value?.notes ?? '',
    framework: value?.framework ?? '',
    repositoryUri: value?.repositoryUri ?? '',
    icon: value?.icon ?? '',
    tagIds: [...(value?.tagIds ?? [])]
  }
}

// Keep the revision with the draft, even if a background fetch refreshes the page.
const baseline = shallowRef(props.initialValue)
const form = reactive(fields(baseline.value))
const formRef = ref<QForm | null>(null)
defineExpose({
  markSaved(saved: Application) {
    baseline.value = saved
    draft.markSaved()
  }
})

const loading = computed(() => props.loading)

const draft = useUnsavedChanges(form)
useSaveShortcut(formRef, async () => {
  if (await formRef.value?.validate()) handleSubmit(false)
}, () => !props.loading && !props.disabled)
function cancelEdit() {
  if (props.loading) return
  void draft.discard(() => emit('cancel'))
}

const conflict = computed(() => draft.isDirty.value && baseline.value?.revision !== props.initialValue?.revision)
const labels = {
  name: 'Name', version: 'Version', owner: 'Owner', framework: 'Framework', repositoryUri: 'Repository URI',
  icon: 'Icon', tagIds: 'Tags', description: 'Description', notes: 'Notes'
}
const keys = Object.keys(labels) as (keyof ApplicationFormModel)[]
function display(value: string | string[]) {
  return (Array.isArray(value) ? value.map(id => props.tagNames?.[id] ?? id).join(', ') : value) || '(empty)'
}
const changes = computed(() => {
  const original = fields(baseline.value)
  const latest = fields(props.initialValue)
  return keys.filter(key => JSON.stringify(original[key]) !== JSON.stringify(latest[key])).map(key => ({
    label: labels[key],
    saved: display(latest[key]),
    edited: JSON.stringify(original[key]) !== JSON.stringify(form[key]) ? display(form[key]) : null
  }))
})

function useLatest(keepEdits: boolean) {
  const original = fields(baseline.value)
  const edits = keepEdits
    ? Object.fromEntries(keys.filter(key => JSON.stringify(original[key]) !== JSON.stringify(form[key]))
      .map(key => [key, form[key]]))
    : {}
  baseline.value = props.initialValue
  Object.assign(form, fields(props.initialValue))
  draft.markClean()
  Object.assign(form, edits)
}

watch(() => props.initialValue, () => {
  if (!draft.isDirty.value) useLatest(false)
})

async function saveAndClose(close: true | 'next' = true) {
  if (await formRef.value?.validate()) handleSubmit(close)
}

function handleSubmit(close: boolean | 'next' = false) {
  if (props.loading || props.disabled || conflict.value) return
  draft.captureSave()
  emit('submit', { ...form, expectedRevision: baseline.value?.revision }, close)
}
</script>

<style scoped>
@import '../../styles/pages.css';
.conflict-list {
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}
</style>
