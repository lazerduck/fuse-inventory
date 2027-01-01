<template>
  <q-dialog :model-value="open" :persistent="busy" @update:model-value="v => { if (!v) emit('close') }">
    <q-card class="import-dialog">
      <q-card-section class="heading">
        <div>
          <h2>{{ receipt ? 'Inventory updated' : inference ? 'Review application link' : preview ? 'Review changes' : 'Import observed inventory' }}</h2>
          <div class="muted">{{ sourceName(source) }}</div>
        </div>
        <q-btn flat dense round icon="close" aria-label="Close" :disable="busy" @click="emit('close')" />
      </q-card-section>
      <q-linear-progress v-if="busy" indeterminate />
      <q-card-section class="content">
        <div class="observed" v-if="selected && (item || preview || receipt)">
          <q-icon :name="selected.kind === 'queue' ? 'inbox' : selected.kind === 'client' ? 'badge' : 'person_outline'" size="24px" color="primary" />
          <div><strong>{{ selected.name }}</strong><div class="muted">{{ selected.kind }} · {{ selected.scope }}</div></div>
        </div>
        <div v-if="inference && !receipt" class="basis">
          <q-icon name="fact_check" color="primary" size="21px" />
          <div><strong>Why Fuse suggested this</strong><p>{{ linkReason(inference) }}</p></div>
        </div>
        <p v-if="error" role="alert" class="text-negative">{{ error }}</p>
        <template v-if="receipt">
          <p role="status"><q-icon color="positive" name="check_circle" size="20px" />
            {{ receipt.created ? 'Inventory record created.' : 'Existing inventory record reused.' }}
            {{ receipt.linked ? 'Application dependency added.' : '' }}</p>
        </template>
        <p v-else-if="inference && !preview && busy" role="status">Rechecking the connection and matching instance…</p>
        <template v-else-if="!preview && !inference">
          <template v-if="!item">
            <q-select v-model="selected" outlined label="Observed item" :options="items" :option-label="itemLabel" :disable="busy" />
            <p v-if="!busy && !items.length && !error">No importable items are visible with this connection and your permissions.</p>
          </template>
          <InstancePicker v-if="showInstance && instances.length" v-model="instanceId"
            :options="instances" :disable="busy" :readonly="!!ownerInstanceId"
            :hint="selected?.kind === 'client' ? 'Choose the application that owns this client.' : requireInstance ? 'Choose the instance to link.' : 'Optional. Add a dependency to an application instance.'" />
          <p v-else-if="needsInstance">No application instances are available. Add an instance or check your permissions first.</p>
          <q-select v-if="withQueue" v-model="interaction" outlined label="Queue interaction" :options="directions" map-options emit-value :disable="busy" />
          <p class="muted">Preview checks the live connection again. Changes are saved only when you confirm.</p>
        </template>
        <template v-else-if="preview">
          <div class="changes">
            <div><q-icon name="inventory_2" /> {{ preview.existingId ? 'Reuse existing inventory' : 'Create inventory record' }} in <b>{{ preview.destination }}</b>.</div>
            <div v-if="preview.recordOrigin"><q-icon name="link" /> Attach the observed identity to this record.</div>
            <div v-if="preview.linkDependency">
              <q-icon name="account_tree" /> {{ chosenInstance }}
              <template v-if="preview.selection?.item?.kind === 'account'">
                {{ inference ? 'connects to' : 'will connect to' }} <b>{{ preview.destination }}</b> as <b>{{ preview.selection.item.name }}</b>.
              </template>
              <template v-else> <b>{{ verb }}</b> {{ preview.selection?.item?.name }}.</template>
            </div>
            <div v-else-if="instanceId && selected?.kind !== 'client'"><q-icon name="done" /> The dependency is already documented.</div>
            <div v-else-if="selected?.kind === 'client'"><q-icon name="badge" /> Owner · {{ chosenInstance }}</div>
          </div>
          <p v-if="preview.selection?.item?.coverage === 'limited'">The inspector observed this item with limited visibility.</p>
          <p v-if="inference && selected?.kind !== 'client'" class="muted">Clients supply their own names. Confirm only if this is the right application.</p>
          <p v-if="inference && preview.linkDependency" class="muted">This creates a full dependency for impact previews. You can adjust the severity on the instance.</p>
          <p class="muted">This updates Fuse inventory only. Provider access and credentials stay unchanged.</p>
        </template>
      </q-card-section>
      <q-separator />
      <q-card-actions align="right" class="q-pa-md">
        <q-btn flat no-caps :label="receipt ? 'Done' : 'Cancel'" :disable="busy" @click="emit('close')" />
        <q-btn v-if="receipt && focus" no-caps unelevated color="primary" label="Explore relationships"
          :to="{ name: 'relationships', query: { focus } }" @click="emit('explore')" />
        <template v-else-if="preview">
          <q-btn v-if="!inference" flat no-caps label="Back" :disable="busy" @click="preview = undefined; error = ''" />
          <q-btn no-caps unelevated color="primary" :label="inference ? 'Confirm link' : 'Confirm import'" :loading="busy" @click="confirm" />
        </template>
        <q-btn v-else-if="!receipt && inference && !busy" color="primary" no-caps unelevated label="Check again" @click="inspect" />
        <q-btn v-else-if="!receipt && !inference" no-caps unelevated color="primary" label="Preview import"
          :disable="!selected || (needsInstance && !instanceId)" :loading="busy" @click="inspect" />
      </q-card-actions>
    </q-card>
  </q-dialog>
</template>
<script setup lang="ts">
import { computed, onMounted, onBeforeUnmount, ref, watch } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import { DependencyInteraction, ImportSelection, TargetKind, type ImportPreview, type ImportReceipt, type ObservedItem, type ReviewSource } from 'api/client'
import { useFuseClient } from '../../composables/useFuseClient'
import { useFuseStore } from '../../stores/FuseStore'
import { interactionLabels, interactionsFor } from '../../utils/dependencyIntent'
import { inventoryKey, sourceName } from '../../utils/discovery'
import { linkReason, type LinkRow } from '../../utils/applicationLinks'
import InstancePicker from '../discovery/InstancePicker.vue'
import { reviewError } from './reviewDisplay'

const props = defineProps<{
  open: boolean
  source: ReviewSource
  instances: { value: string; label: string }[]
  item?: ObservedItem
  inference?: LinkRow
  requireInstance?: boolean
  ownerInstanceId?: string
  findingId?: string
  findingRevision?: string
}>()
const emit = defineEmits<{ close: []; imported: []; explore: [] }>()
const client = useFuseClient()
const store = useFuseStore()
const cache = useQueryClient()
const ctl = new AbortController()
onBeforeUnmount(() => ctl.abort())
const items = ref<ObservedItem[]>([])
const selected = ref<ObservedItem | undefined>(props.item)
const instanceId = ref<string | undefined>(props.inference?.link.instanceId ?? props.ownerInstanceId)
const interaction = ref(props.inference && props.source.provider === 'rabbitmq' ? DependencyInteraction.Consumes : DependencyInteraction.DependsOn)
const directions = interactionsFor(TargetKind.MessageBroker)
const preview = ref<ImportPreview>()
const receipt = ref<ImportReceipt>()
const busy = ref(false)
const error = ref('')
const focus = computed(() => props.inference ? 'appi-' + instanceId.value : inventoryKey(props.source, selected.value?.kind, receipt.value?.inventoryId))
const needsInstance = computed(() => selected.value?.kind === 'client' || !!props.requireInstance)
const showInstance = computed(() => needsInstance.value || store.hasPermission('application:instance:update'))
const chosenInstance = computed(() => props.instances.find(i => i.value === instanceId.value)?.label ?? preview.value?.application)
const withQueue = computed(() => selected.value?.kind === 'queue' && !!instanceId.value)
const verb = computed(() => interactionLabels[preview.value?.selection?.interaction ?? DependencyInteraction.DependsOn].toLowerCase())
const itemLabel = (item?: ObservedItem) => item ? [item.name, item.kind, item.scope].join(' · ') : ''
watch(selected, () => { interaction.value = DependencyInteraction.DependsOn; instanceId.value = undefined })

async function run(action: () => Promise<void>) {
  if (busy.value) return
  error.value = ''
  busy.value = true
  try { await action() }
  catch (e) {
    if (props.inference) preview.value = undefined
    if (!ctl.signal.aborted) error.value = (e as { status?: number })?.status === 403
      ? 'Your permissions do not allow this import.' : reviewError(e)
  } finally { busy.value = false }
}
onMounted(() => {
  if (props.inference) inspect()
  else if (!props.item) void run(async () => {
    items.value = await client.reviewImportChoices(props.source.provider!, props.source.id!, ctl.signal)
  })
})
function inspect() {
  void run(async () => {
    preview.value = await client.reviewImportPreview(new ImportSelection({
      provider: props.source.provider, integrationId: props.source.id, item: selected.value,
      findingId: props.findingId, findingRevision: props.findingRevision,
      instanceId: instanceId.value ?? undefined, requireEvidence: props.inference ? true : undefined, interaction: withQueue.value ? interaction.value : DependencyInteraction.DependsOn
    }), ctl.signal)
  })
}
function confirm() {
  void run(async () => {
    receipt.value = await client.reviewImportConfirm(preview.value!, ctl.signal)
    for (const key of ['relationships', 'applications', 'messageBrokers', 'accounts', 'discoveryBoard'])
      void cache.invalidateQueries({ queryKey: [key] })
    emit('imported')
  })
}
</script>
<style scoped>
.import-dialog { display: flex; flex-direction: column; flex-wrap: nowrap; max-height: calc(100dvh - 48px); overflow: hidden; width: 35rem; max-width: 95vw; overflow-wrap: anywhere; background: var(--fuse-card-bg); border-radius: 16px; }
.heading, .observed { display: flex; align-items: center; justify-content: space-between; gap: .9rem; }
h2 { font-size: 1.2rem; line-height: 1.5; font-weight: 650; margin: 0 0 .2rem; }
.content, .changes { display: grid; gap: 1rem; padding-top: .25rem; }
.content { overflow-y: auto; grid-auto-rows: max-content; }
.heading, .q-card__actions { flex: none; }
.content > * { min-width: 0; }
.observed { justify-content: flex-start; padding: .85rem 1rem; border-radius: 10px; background: var(--fuse-accent-soft); }
.basis { display: flex; align-items: flex-start; gap: .7rem; }
.basis p { font-size: .86rem; margin-top: .3rem; color: var(--fuse-text-muted); }
.changes { gap: .7rem; }
.changes .q-icon { font-size: 18px; color: var(--q-primary); margin-right: .3rem; }
.muted { color: var(--fuse-text-muted); font-size: .85rem; }
p { margin: 0; }
</style>
