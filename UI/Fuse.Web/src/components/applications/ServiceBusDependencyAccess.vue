<template>
  <section class="queue-access" aria-label="Service Bus access">
    <header>
      <div>
        <h3 ref="heading" tabindex="-1">Access to {{ targetName }}</h3>
        <p v-if="managedIdentity" class="muted">Managed identity · {{ managedIdentity.name }}</p>
      </div>
      <q-btn flat round dense icon="close" aria-label="Close access check" @click="$emit('close')" />
    </header>

    <p v-if="error" role="alert" class="error">{{ error }}</p>
    <article v-for="row in checks" :key="row.reviewId" class="result">
      <div class="result-head">
        <strong>{{ row.expected?.[0] }}</strong>
        <span class="status" :class="row.status">{{ labels[row.status!] }}</span>
      </div>
      <p>{{ row.observed?.[0] || 'Awaiting first check.' }}</p>
      <details v-if="(row.observed?.length ?? 0) > 1">
        <summary>Evidence</summary>
        <ul><li v-for="(line, index) in row.observed?.slice(1)" :key="index">{{ line }}</li></ul>
      </details>
      <div class="result-foot">
        <span v-if="row.checkedAt">Last checked <time :datetime="row.checkedAt.toISOString()">{{ row.checkedAt.toLocaleString() }}</time></span>
        <q-btn v-if="canRefresh" dense flat no-caps color="primary" icon="refresh" label="Check again"
          :loading="pending === row.reviewId" :disable="!!pending" @click="refresh(row)" />
      </div>
    </article>

    <template v-if="canCreate">
      <div v-if="!managedIdentity" class="setup">
        <p>Choose an Entra managed identity on this dependency to check its queue access.</p>
        <q-btn v-if="canEditDependency" dense flat no-caps color="primary" label="Edit dependency" @click="$emit('edit-dependency')" />
      </div>
      <div v-else-if="!managedIdentity.azurePrincipal" class="setup">
        <p>Add the tenant and principal object IDs to {{ managedIdentity.name }} to check its Azure assignments.</p>
        <q-btn v-if="store.hasPermission('identities:update')" dense flat no-caps color="primary" label="Edit identity"
          :to="{ name: 'identityEdit', params: { id: managedIdentity.id } }" />
      </div>
      <q-btn v-else-if="!showForm" flat dense no-caps color="primary" icon="add" label="Add queue" @click="adding = true" />
      <template v-else>
        <q-linear-progress v-if="loadingSources" indeterminate aria-label="Loading Service Bus connections" />
        <div v-else-if="sourcesError" role="alert" class="error">{{ sourcesError }}
          <q-btn flat dense no-caps color="primary" label="Retry" @click="loadSources()" />
        </div>
        <div v-else-if="!sources.length" class="setup">
          <p>Add a Service Bus connection for {{ targetName }} to check its queues.</p>
          <q-btn v-if="store.hasPermission('servicebusintegrations:create')" dense flat no-caps color="primary" label="Set up connection"
            :to="{ name: 'serviceBusIntegrations', query: { setup: 'servicebus', broker: dependency.targetId } }" />
        </div>
        <q-form v-else class="check-form" @submit="saveAndCheck">
          <q-select v-if="sources.length > 1" v-model="sourceId" label="Service Bus connection" dense outlined emit-value map-options
            :options="sources" option-value="id" option-label="name" :disable="!!pending" />
          <div class="fields">
            <q-input v-model="queue" autofocus dense outlined label="Queue" placeholder="orders" :disable="!!pending"
              :list="knownQueues?.length ? 'queues-' + dependency.id : undefined" />
            <q-select v-model="role" dense outlined label="Action" :options="actions" emit-value map-options :disable="!!pending" />
          </div>
          <datalist v-if="knownQueues?.length" :id="'queues-' + dependency.id">
            <option v-for="item in knownQueues" :key="item.id || item.name" :value="item.name" />
          </datalist>
          <q-checkbox v-model="queueOnly" dense label="Require queue-only assignment" :disable="!!pending" />
          <div class="form-actions">
            <q-btn type="submit" unelevated no-caps color="primary" icon="fact_check" label="Save and check"
              :loading="pending === 'save'" :disable="!!pending || !queue.trim() || !sourceId" />
            <q-btn v-if="checks.length" flat no-caps label="Cancel" :disable="!!pending" @click="adding = false" />
          </div>
        </q-form>
      </template>
    </template>
  </section>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import {
  CheckServiceBusAccess, DependencyAuthKind, IdentityKind, type ApplicationInstanceDependency, type BrokerQueue, type Identity,
  type InstanceAccessRow, type ServiceBusConnection
} from '../../api/client'
import { useFuseStore } from '../../stores/FuseStore'
import { useFuseClient } from '../../composables/useFuseClient'
import { reviewError } from '../integrations/reviewDisplay'

const props = defineProps<{ applicationId: string; instanceId: string; dependency: ApplicationInstanceDependency;
  targetName: string; identity?: Identity; knownQueues?: BrokerQueue[]; rows: InstanceAccessRow[]; canEditDependency: boolean }>()
const emit = defineEmits<{ close: []; 'edit-dependency': []; changed: [] }>()
const store = useFuseStore()
const client = useFuseClient()
const heading = ref<HTMLHeadingElement>()
const managedIdentity = computed(() => props.dependency.authKind === DependencyAuthKind.Identity &&
  props.identity?.id === props.dependency.identityId && props.identity?.kind === IdentityKind.AzureManagedIdentity ? props.identity : undefined)
const canRefresh = computed(() => store.hasPermission('integrationreviews:refresh'))
const canCreate = computed(() => canRefresh.value && store.hasPermission('integrationreviews:manage'))
const labels = { Matched: 'Matches expectation', Drift: 'Access differs', Unknown: 'Unknown coverage',
  Unchecked: 'Unchecked', Undocumented: 'Undocumented' }
const actions = [{ label: 'Send', value: 'Sender' }, { label: 'Receive', value: 'Receiver' }, { label: 'Full data access (Data Owner)', value: 'Owner' }]
const checks = ref<InstanceAccessRow[]>([])
watch(() => props.rows, rows => { checks.value = rows.filter(r => r.reviewId) }, { immediate: true })
const adding = ref(false)
const showForm = computed(() => !checks.value.length || adding.value)
const sources = ref<ServiceBusConnection[]>([])
const sourceId = ref<string>()
const queue = ref('')
const role = ref('Sender')
const queueOnly = ref(false)
const pending = ref<string>()
const error = ref('')
const loadingSources = ref(false)
const sourcesError = ref('')
const controller = new AbortController()
let sourcesController: AbortController | undefined
async function loadSources() {
  sourcesController?.abort()
  sourcesController = new AbortController()
  const { signal } = sourcesController
  loadingSources.value = true
  sourcesError.value = ''
  try {
    const all = await client.serviceBusIntegrationAll(signal)
    if (signal.aborted) return
    sources.value = all.filter(s => s.id && s.messageBrokerId === props.dependency.targetId)
    sourceId.value = sources.value.length === 1 ? sources.value[0]?.id : undefined
  } catch (e) {
    if (!signal.aborted) sourcesError.value = reviewError(e)
  } finally {
    if (!signal.aborted) loadingSources.value = false
  }
}
watch(() => !!managedIdentity.value?.azurePrincipal && canCreate.value && showForm.value, active => {
  if (active) void loadSources()
  else sourcesController?.abort()
}, { immediate: true })
onMounted(() => {
  const el = heading.value
  if (!el) return
  el.focus({ preventScroll: true })
  const bounds = el.getBoundingClientRect()
  if (bounds.top < 0 || bounds.bottom > window.innerHeight) el.scrollIntoView({ block: 'nearest' })
})
onBeforeUnmount(() => { controller.abort(); sourcesController?.abort() })

async function saveAndCheck() {
  if (pending.value || !canCreate.value || !sourceId.value || !queue.value.trim() || !managedIdentity.value?.azurePrincipal) return
  pending.value = 'save'
  error.value = ''
  try {
    const row = await client.checkDependencyServiceBusAccess(props.applicationId, props.instanceId, props.dependency.id!,
      new CheckServiceBusAccess({ integrationId: sourceId.value, identityId: managedIdentity.value.id,
        queue: queue.value.trim(), role: role.value, queueOnly: queueOnly.value }), controller.signal)
    if (controller.signal.aborted) return
    checks.value = [row, ...checks.value.filter(r => r.reviewId !== row.reviewId)]
    adding.value = false
    queue.value = ''
    role.value = 'Sender'
    queueOnly.value = false
    emit('changed')
  } catch (e) {
    if (!controller.signal.aborted) error.value = reviewError(e)
  } finally { pending.value = undefined }
}

async function refresh(row: InstanceAccessRow) {
  if (pending.value || !canRefresh.value || !row.reviewId) return
  pending.value = row.reviewId
  error.value = ''
  try {
    await client.reviewsRefresh(row.reviewId, controller.signal)
    if (!controller.signal.aborted) emit('changed')
  } catch (e) {
    if (!controller.signal.aborted) error.value = reviewError(e)
  } finally { pending.value = undefined }
}
</script>

<style scoped>
.queue-access { border-top: 1px solid var(--fuse-panel-border); padding: 1.25rem; color: var(--fuse-text); }
header, .result-head, .result-foot, .form-actions { display: flex; align-items: center; justify-content: space-between; gap: .65rem; }
h3, p, ul { margin: 0; }
h3 { font-size: 1.15rem; line-height: 1.5; font-weight: 600; }
.muted, .result-foot { color: var(--fuse-text-muted); font-size: .85rem; }
.result, .check-form, .setup { margin: 1rem 0 .5rem; }
.result { padding: .85rem 1rem; border: 1px solid var(--fuse-panel-border); border-radius: 6px; overflow-wrap: anywhere; }
.result p, details { margin-top: .4rem; }
.result-head, .result-foot { flex-wrap: wrap; }
.result-foot { margin-top: .4rem; }
.status { padding: .15rem .55rem; border-radius: 1rem; font-size: .8rem; background: var(--fuse-status-na-bg); }
.status.Matched { background: var(--fuse-status-in-sync-bg); }
.status.Drift { background: var(--fuse-status-drift-bg); }
summary { cursor: pointer; color: var(--q-primary); width: fit-content; }
ul { padding-left: 1.3rem; }
.error { margin-top: .8rem; color: var(--fuse-text); }
.check-form { display: grid; gap: 1rem; max-width: 40rem; }
.fields { display: grid; gap: .75rem; grid-template-columns: 2fr 1fr; }
.form-actions { justify-content: flex-start; }
@media (max-width: 600px) { .fields { grid-template-columns: 1fr; } }
</style>
