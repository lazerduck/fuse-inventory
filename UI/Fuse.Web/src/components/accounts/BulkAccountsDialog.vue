<template>
  <q-dialog :model-value="true" persistent aria-labelledby="batch-title" @escape-key="close">
    <q-card class="batch-card">
      <header class="batch-header">
        <div class="row items-center no-wrap">
          <h2 id="batch-title" ref="heading" class="col" tabindex="-1">{{ title }}</h2>
          <q-btn flat round dense icon="close" aria-label="Close dialog" :disable="busy" @click="close" />
        </div>
        <ol v-if="!saved" class="steps" aria-label="Progress">
          <li v-for="(label, i) in steps" :key="label" :aria-current="i === step ? 'step' : undefined" :class="{ reached: i <= step }">
            <span><q-icon v-if="i < step" name="check" size="15px" /><template v-else>{{ i + 1 }}</template></span>
            {{ label }}
          </li>
        </ol>
      </header>

      <div ref="body" class="batch-body" :inert="busy || undefined">
        <div v-if="error || !canSubmit" class="alert" role="alert">{{ error || 'You no longer have permission to do this.' }}</div>

        <div v-show="step === 0" class="stack">
          <template v-if="mode === 'clone' && source">
            <div class="summary">
              <q-icon name="content_copy" color="primary" size="21px" />
              <div>
                <strong>{{ accountLabel(source) }}</strong> on {{ resolveTargetName(source) }}
                <div class="muted">{{ authLabel(source.authKind) }} · {{ countLabel(source.grants?.length ?? 0, 'grant') }}
                  <template v-if="source.tagIds?.length"> · {{ countLabel(source.tagIds.length, 'tag') }}</template>
                  <template v-if="source.parameters"> · {{ countLabel(Object.keys(source.parameters).length, 'parameter') }}</template></div>
                <div v-if="unsavedSource">Only the saved settings will be copied. Your unsaved edits stay on the original.</div>
              </div>
            </div>
            <div>
              <h3>Where should the copies go?</h3>
              <CloneTargetPicker v-model="clones" kind="account" :id="source.id!" />
            </div>
            <div v-if="source.secretBinding?.kind !== SecretBindingKind.None">
              <q-checkbox v-model="reuse" label="Reuse the original secret reference" class="reuse-secret" />
              <div class="muted">
                {{ reuse ? 'Each copy will point to the same secret.' : 'Copies start without a secret reference. You can set one for each copy in review.' }}
                <div v-if="reuse">{{ secretLabel(source.secretBinding, providers) }}</div>
              </div>
            </div>
          </template>

          <template v-else-if="grantsOnly">
            <div>
              <h3>Which accounts need grants?</h3>
              <p>Choose one target to see its accounts. Existing privileges will be kept.</p>
            </div>
            <AccountTargetPicker v-model="destinations" :targets="options" single />
            <GrantAccountPicker v-if="chosen.length" :key="chosen[0]?.id"
              v-model="selected" :accounts="accountsOnTarget" />
          </template>

          <template v-else>
            <div>
              <h3>Which accounts do you need?</h3>
              <p>Enter one username per line. Each username gets an account on every selected target.</p>
            </div>
            <q-input v-model="names" label="Usernames" type="textarea" rows="4" outlined autocomplete="off"
              placeholder="orders_reader&#10;orders_writer" spellcheck="false" />
            <div class="paste-note muted">You can paste secret references in a second column. Never paste passwords.</div>
            <AccountTargetPicker v-model="destinations" :targets="options" />
            <q-expansion-item class="settings" icon="tune" label="Authentication, tags and grants"
              :caption="settingsCaption" v-model="settingsOpen">
              <div class="stack settings-body">
                <q-select v-model="auth" outlined dense emit-value map-options label="Authentication" :options="authOptions" />
                <q-select v-model="tagIds" outlined dense multiple use-chips emit-value map-options label="Tags" :options="tagOptions" />
                <q-toggle v-model="withGrants" label="Add grants to every new account" />
                <BulkGrantFields v-if="withGrants" v-model="fields" :sql="sql" />
              </div>
            </q-expansion-item>
          </template>
          <div v-if="custom.size" class="muted">
            Individually edited accounts keep their own settings.
            <q-btn flat dense no-caps color="primary" label="Reset individual edits" @click="custom.clear()" />
          </div>
          <div v-if="issue" class="alert" role="alert">{{ issue }}</div>
          <div v-else-if="mode === 'create' && !grantReady" class="muted">
            Enter a database and choose privileges, or turn off grants under account settings.
          </div>
          <div v-else-if="count && mode === 'create'" class="summary" role="status">
            <q-icon name="group_add" color="primary" size="22px" />
            <div>
              <strong>{{ countLabel(count, 'account') }} to review</strong>
              <div class="muted">{{ countLabel(parsed.entries.length, 'username') }} × {{ countLabel(chosen.length, 'target') }}</div>
            </div>
          </div>
        </div>

        <div v-if="grantsOnly && step === 1" class="stack">
          <div>
            <h3>{{ countLabel(count, 'account') }} on {{ chosen[0]?.label }}</h3>
            <p>{{ selectedNames }}</p>
          </div>
          <BulkGrantFields v-model="fields" :sql="sql" />
          <div v-if="issue" class="alert" role="alert">{{ issue }}</div>
        </div>

        <template v-if="step === last">
          <div v-if="editing" class="stack">
            <div>
              <h3>Edit account on {{ editing.target.label }}</h3>
              <p>These settings apply only to this account.</p>
            </div>
            <BulkAccountEditor v-model="editing.account" :sql="isSql(editing.target)"
              :mongo="editing.target.storeKind?.toLowerCase() === 'mongodb'" :tags="tagOptions" :providers="providers" />
            <div v-if="editIssue" class="alert" role="alert">{{ editIssue }}</div>
            <div v-if="review.length > 1 && changes.some(r => r.id === editing?.id)">
              <q-btn flat no-caps icon="remove_circle_outline" label="Skip this account" @click="omitAccount" />
            </div>
          </div>
          <div v-else class="stack">
            <div aria-live="polite">
              <h3 class="review-heading">
                <q-icon v-if="saved" name="check_circle" color="positive" size="24px" />
                {{ summary }}
              </h3>
              <p v-if="grantsOnly">{{ review[0]?.target.label }} · Existing privileges are preserved.</p>
              <p v-else-if="!saved && !duplicates.length">Use Edit to change the settings for an individual account.</p>
              <p v-else-if="saved">Saved in Fuse. Existing accounts were left unchanged.</p>
            </div>
            <div v-if="!saved && duplicates.length" class="duplicates">
              <q-checkbox v-model="skipDuplicates" :label="'Skip ' + countLabel(duplicates.length, 'duplicate')" />
              <div class="muted">{{ skipDuplicates ? 'Skipped accounts will stay unchanged.' : 'Skip or edit the highlighted accounts. Existing accounts stay unchanged.' }}</div>
            </div>
            <div v-if="blocked" class="alert" role="alert">
              Nothing was saved. Resolve the issues below and review again.
              <q-btn v-if="grantsOnly" flat dense no-caps color="primary" label="Refresh accounts" @click="refreshSelection" />
            </div>
            <BulkAccountReview ref="reviewList" :rows="review" :saved="saved" :grants-only="grantsOnly" :cloning="mode === 'clone'" :skip-duplicates="skipDuplicates"
              :tags="tagLookup" :providers="providers" :omitted="omitted" @restore="omitted.delete($event)" @edit="edit" />
          </div>
        </template>
      </div>

      <footer class="batch-footer">
        <div v-if="reviewList && reviewList.visibleCount < review.length" class="review-scope" role="status">
          Showing {{ reviewList.visibleCount }} of {{ review.length }}.
          <template v-if="enabled && !saved && changes.length">
            {{ changes.length > 1 ? 'All ' : '' }}{{ countLabel(changes.length, 'account') }} will be {{ grantsOnly ? 'updated' : 'created' }}.
          </template>
          <q-btn flat dense no-caps color="primary" label="Show all" @click="reviewList.showAll()" />
        </div>
        <div class="inventory-note">
          <q-icon name="info_outline" size="17px" />
          <span>Only Fuse inventory is updated. Live access stays the same.</span>
        </div>
        <div class="controls">
          <q-btn v-if="!saved" flat no-caps :label="backLabel" :disable="busy" @click="back" />
          <q-btn no-caps color="primary" unelevated :label="actionLabel" :disable="!enabled" :loading="busy" @click="next" />
        </div>
      </footer>
    </q-card>
  </q-dialog>
</template>

<script setup lang="ts">
import { computed, nextTick, ref } from 'vue'
import { AuthKind, CreateAccount, SecretBindingKind, type Account } from 'api/client'
import { useTags } from '../../composables/useTags'
import { useSecretProviders } from '../../composables/useSecretProviders'
import { useBulkAccounts } from '../../composables/useBulkAccounts'
import CloneTargetPicker from '../CloneTargetPicker.vue'
import AccountTargetPicker from './AccountTargetPicker.vue'
import GrantAccountPicker from './GrantAccountPicker.vue'
import BulkGrantFields from './BulkGrantFields.vue'
import BulkAccountEditor from './BulkAccountEditor.vue'
import BulkAccountReview from './BulkAccountReview.vue'
import { useAccountBatchDraft } from './useAccountBatchDraft'
import {
  accountLabel, authLabel, authOptions, countLabel, secretLabel, type DraftRow, type Mode, type ReviewRow
} from './bulkAccounts'

const props = defineProps<{
  mode: Mode
  source?: Account
  unsavedSource?: boolean
  accounts?: Account[]
  initialAccounts?: Account[]
  canSubmit: boolean
}>()
const emit = defineEmits<{ close: []; saved: [] }>()
const grantsOnly = props.mode === 'grants'
const title = { create: 'Create multiple accounts', clone: 'Clone account', grants: 'Add grants' }[props.mode]
const steps = grantsOnly ? ['Accounts', 'Grants', 'Review'] : [props.source ? 'Environments' : 'Accounts', 'Review']
const step = ref(0)
const last = steps.length - 1
const heading = ref<HTMLElement>()
const body = ref<HTMLElement>()
const settingsOpen = ref(false)
const editing = ref<DraftRow>()
const { options: tagOptions, lookup: tagLookup } = useTags()
const providerQuery = useSecretProviders()
const providers = computed(() => providerQuery.data.value ?? [])
const {
  names, parsed, auth, tagIds, reuse, destinations, clones, selected, fields, draft, custom,
  chosen, options, accountsOnTarget, isSql, sql, count, grants, issue, grantReady, canContinue,
  buildRows, resolveTargetName, withGrants
} = useAccountBatchDraft(props)
const {
  busy, error, saved, review, duplicates, skipDuplicates, blocked, changes, ready, preview, confirm, omitted, refreshAccounts
} = useBulkAccounts(() => props.canSubmit, props.source)

if (selected.value.length) step.value = 1
const reviewList = ref<InstanceType<typeof BulkAccountReview>>()
const selectedNames = computed(() => {
  const accounts = accountsOnTarget.value.filter(a => selected.value.includes(a.id!))
  return accounts.slice(0, 4).map(accountLabel).join(', ') + (accounts.length > 4 ? ' and ' + (accounts.length - 4) + ' more' : '')
})
const settingsCaption = computed(() => [
  authLabel(auth.value), tagIds.value.length ? countLabel(tagIds.value.length, 'tag') : '',
  grants.value.length ? countLabel(grants.value.length, 'grant') : ''
].filter(Boolean).join(' · '))
const editIssue = computed(() => {
  const a = editing.value?.account
  if (!a) return ''
  if (a.authKind === AuthKind.UserPassword && !a.userName?.trim()) return 'Enter a username.'
  const binding = a.secretBinding
  if (binding?.kind === SecretBindingKind.PlainReference && !binding.plainReference?.trim()) return 'Enter a secret reference.'
  if (binding?.kind === SecretBindingKind.AzureKeyVault && (!binding.azureKeyVault?.providerId || !binding.azureKeyVault.secretName?.trim()))
    return 'Choose a provider and enter the secret name.'
  if (a.grants?.some(g => !g.privileges?.length)) return 'Choose privileges for each grant.'
  return ''
})
const nothingToSave = computed(() => step.value === last && !editing.value && !changes.value.length &&
  !blocked.value && (!duplicates.value.length || skipDuplicates.value))
const summary = computed(() => {
  const n = changes.value.length
  if (saved.value) {
    const skipped = review.value.length - n
    if (!n) return 'All accounts are up to date'
    return countLabel(n, 'account') + (grantsOnly ? ' updated' : ' created') +
      (skipped ? ' · ' + skipped + (grantsOnly ? ' unchanged' : ' skipped') : '')
  }
  if (!n && !blocked.value && !duplicates.value.length) return omitted.size ? 'All accounts skipped' : 'No changes needed'
  if (!n) return skipDuplicates.value ? 'All duplicates skipped' : 'No accounts ready to save'
  if (!grantsOnly) return countLabel(n, 'account') + ' to create'
  const affected = n === review.value.length ? countLabel(n, 'account') : n + ' of ' + countLabel(review.value.length, 'account')
  return affected + ' will gain privileges'
})
const backLabel = computed(() => editing.value ? 'Cancel edit' : step.value ? 'Back' : 'Cancel')
const actionLabel = computed(() => {
  if (saved.value || nothingToSave.value) return 'Done'
  if (editing.value) return 'Update review'
  if (step.value === last) {
    if (!changes.value.length) return grantsOnly ? 'Add grants' : 'Create accounts'
    return (grantsOnly ? 'Add grants to ' : 'Create ') + countLabel(changes.value.length, 'account')
  }
  if (step.value === 0 && grantsOnly) return 'Choose grants'
  if (props.source) return count.value ? 'Review ' + (count.value === 1 ? '1 copy' : count.value + ' copies') : 'Review copies'
  return grantsOnly ? 'Review grants' : 'Review accounts'
})
const enabled = computed(() => {
  if (busy.value) return false
  if (saved.value) return true
  if (!props.canSubmit) return false
  if (editing.value) return !editIssue.value
  if (step.value === last) return ready.value || nothingToSave.value
  return canContinue.value && ((grantsOnly && step.value === 0) || grantReady.value)
})

async function focusStep() {
  await nextTick()
  if (body.value) body.value.scrollTop = 0
  heading.value?.focus({ preventScroll: true })
}
function close() {
  if (!busy.value) void draft.discard(() => emit('close'))
}
function back() {
  if (busy.value) return
  error.value = ''
  if (editing.value) editing.value = undefined
  else if (step.value > 0) step.value--
  else return close()
  void focusStep()
}
async function refreshSelection() {
  if (!await refreshAccounts()) return
  step.value = 0
  error.value = ''
  await focusStep()
}
function omitAccount() {
  if (!editing.value) return
  omitted.add(editing.value.id)
  back()
}
function edit(row: ReviewRow) {
  editing.value = { ...row, account: CreateAccount.fromJS(row.account) }
  error.value = ''
  void focusStep()
}
async function next() {
  if (!enabled.value) return
  if (saved.value || nothingToSave.value) {
    emit('close')
    return
  }
  if (grantsOnly && step.value === 0) {
    step.value++
  } else if (step.value === last && !editing.value) {
    await confirm()
    if (saved.value) {
      draft.markClean()
      if (grantsOnly) emit('saved')
    }
  } else {
    const rows = buildRows()
    if (editing.value) {
      const row = rows.find(r => r.id === editing.value!.id)
      if (row) row.account = editing.value.account
    }
    if (await preview(rows, grantsOnly ? grants.value : undefined)) {
      if (editing.value) custom.set(editing.value.id, editing.value.account)
      editing.value = undefined
      step.value = last
    }
  }
  await focusStep()
}
</script>

<style scoped>
.batch-card {
  display: flex;
  flex-direction: column;
  width: 730px;
  max-width: calc(100vw - 32px);
  max-height: min(92dvh, 960px);
  overflow: hidden;
  overflow-wrap: anywhere;
  border-radius: 16px;
  color: var(--fuse-text);
}
.review-scope { flex-basis: 100%; font-weight: 500; }
.batch-header, .batch-footer { flex-shrink: 0; }
.batch-header { padding: 20px 26px 16px; border-bottom: 1px solid var(--fuse-panel-border); }
h2, h3 { margin: 0; font-weight: 600; line-height: 1.3; letter-spacing: -0.02em; }
h2 { font-size: 22px; outline: none; }
h3 { font-size: 17px; }
h3 + .q-list { margin-top: 12px; }
.steps, .steps li, .steps span, .summary, .batch-footer, .controls, .inventory-note, .review-heading {
  display: flex;
  align-items: center;
}
.steps { padding: 0; margin: 14px 0 0; list-style: none; }
.steps li { color: var(--fuse-text-muted); font-size: 13px; gap: 8px; font-weight: 500; }
.steps li + li::before { content: ''; width: 36px; height: 1px; background: var(--fuse-panel-border); margin: 0 4px 0 12px; }
.steps span { border-radius: 50%; background: var(--fuse-panel-bg); width: 23px; height: 23px; justify-content: center; }
.steps .reached { color: var(--q-primary); }
.reached span { background: var(--fuse-accent-soft); }
.steps [aria-current] span { background: var(--q-primary); color: var(--fuse-card-bg); }
.batch-body { min-height: 0; padding: 22px 26px; overflow-y: auto; overscroll-behavior: contain; }
.stack { display: flex; flex-direction: column; gap: 18px; }
p { margin: 5px 0 0; color: var(--fuse-text-muted); }
.muted { font-size: 13px; color: var(--fuse-text-muted); }
.paste-note { margin-top: -10px; }
.settings { border-radius: 10px; border: 1px solid var(--fuse-panel-border); }
.settings :deep(.q-item__section--avatar) { min-width: 36px; }
.settings-body { padding: 12px 16px 16px; }
.summary { gap: 14px; padding: 12px 16px; border-radius: 10px; background: var(--fuse-accent-soft); }
.alert, .duplicates { padding: 12px 16px; border-radius: 10px; }
.alert { color: var(--q-negative); background: var(--fuse-status-error-bg); }
.alert[role="alert"]:first-child { margin-bottom: 12px; }
.duplicates { background: var(--fuse-status-drift-bg); }
.reuse-secret { margin-left: -10px; }
.duplicates .q-checkbox { margin: -8px 0 0 -10px; font-weight: 500; }
.batch-footer { justify-content: space-between; flex-wrap: wrap; gap: 8px 20px; padding: 16px 26px; border-top: 1px solid var(--fuse-panel-border); }
.inventory-note { color: var(--fuse-text-muted); align-items: flex-start; gap: 8px; max-width: 320px; font-size: 12px; line-height: 1.5; }
.controls, .review-heading { gap: 8px; }
.controls { flex-shrink: 0; }
@media (max-width: 650px) {
  .batch-card { max-width: 100%; border-radius: 12px; }
  .controls .q-btn { padding-inline: 10px; }
  .batch-header, .batch-body { padding: 16px; }
  h2 { font-size: 19px; }
  .steps li { gap: 4px; font-size: 12px; }
  .steps li + li::before { width: 12px; margin: 0 2px 0 6px; }
  .steps span { width: 20px; height: 20px; }
  .batch-footer { padding: 12px 16px; flex-direction: column; gap: 10px; align-items: stretch; }
  .inventory-note { max-width: none; }
  .controls { justify-content: space-between; flex-wrap: wrap; }
  .controls .q-btn:last-child { margin-left: auto; }
  .stack { gap: 12px; }
}
</style>
