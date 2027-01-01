<template>
  <q-dialog :model-value="true" :persistent="saving" @update:model-value="v => { if (!v) emit('close') }">
    <q-card class="schedule-dialog">
      <q-card-section class="dialog-title">
        <div>
          <h2>{{ connection.schedule ? 'Edit schedule' : 'Set up discovery' }}</h2>
          <p>{{ sourceName(connection.source!) }}</p>
        </div>
        <q-btn round dense flat icon="close" aria-label="Close" :disable="saving" @click="emit('close')" />
      </q-card-section>
      <q-separator />
      <q-card-section class="fields">
        <div v-if="connection.schedule?.suspension" class="callout attention" role="status">
          <q-icon name="warning_amber" size="20px" />
          <div>{{ connection.schedule.suspension }} Review the settings before enabling automatic changes again.</div>
        </div>
        <div class="cadence">
          <q-select outlined dense label="Scan frequency" v-model="frequency" :options="intervals" map-options emit-value />
          <q-input v-if="frequency === -1" type="number" v-model.number="custom" min="15" max="10080" step="1"
            outlined dense label="Minutes" hint="15 to 10,080" :error="invalidInterval" />
          <q-toggle v-else-if="scheduled" v-model="paused" label="Paused" />
        </div>
        <p v-if="frequency === -1" class="custom-pause"><q-toggle v-model="paused" label="Paused" /></p>
        <div class="group">
          <h3>Send to review queue</h3>
          <div v-if="links" class="included"><q-icon name="check_circle_outline" color="primary" size="19px" />
            {{ provider === 'keycloak' ? 'Suggested client owners' : 'Inferred application links' }}</div>
          <q-checkbox v-if="links" v-model="include" dense label="Also include new inventory and changes" />
          <p>{{ inventoryHint }}</p>
        </div>
        <div v-if="eligibleProvider" class="group">
          <div class="switch-line">
            <h3><q-icon name="auto_awesome" size="18px" /> Auto-accept links</h3>
            <q-toggle :model-value="!!auto" aria-label="Auto-accept links" :disable="!canEnable" @update:model-value="value => enabled = value" />
          </div>
          <p v-if="!scheduled">Choose a recurring schedule to enable automatic checks. Manual scans always require review.</p>
          <p v-else-if="!connection.canAutomate">Updating application instances requires an explicit role or administrator access.
            <strong v-if="connection.schedule?.autoAcceptAfter">Saving will disable this rule.</strong>
          </p>
          <p v-else-if="!options.length">Import a {{ record }} from this connection first. Fuse only accepts links to existing, verified inventory.</p>
          <template v-else-if="enabled">
            <q-select v-model="trustedIds" outlined dense multiple use-chips map-options emit-value
              :label="provider === 'rabbitmq' ? 'Trusted queues' : 'Trusted logins'" :options="options"
              :max-values="50" :hint="'Select up to 50 existing ' + (provider === 'rabbitmq' ? 'queues.' : 'logins.')" />
            <q-select v-model="threshold" outlined dense label="Consecutive scheduled checks"
              :options="[2, 3, 4, 5]" />
            <div class="callout">
              <q-icon name="verified_user" size="20px" />
              <div>Only a unique match in the same environment can add a dependency. Fuse checks activity again before saving.
                Shared records, conflicts and limited scans stay in review.</div>
            </div>
            <p>Clients provide their own names. Only select records used by clients you trust. Fuse never grants access or edits the provider.</p>
          </template>
          <p v-else>Leave off to review every suggestion. When enabled, only selected {{ provider === 'rabbitmq' ? 'queues' : 'logins' }} qualify.</p>
        </div>
        <p v-else-if="provider === 'keycloak'">A registered client ID can suggest an owner. Each match needs your confirmation.</p>
        <p class="summary">{{ summary }}<template v-if="connection.schedule?.autoAcceptAfter"> Saving resets qualifying checks.</template></p>
        <p v-if="error" class="text-negative" role="alert">{{ error }}</p>
      </q-card-section>
      <q-separator />
      <q-card-actions align="right" class="q-pa-md">
        <q-btn flat no-caps label="Cancel" :disable="saving" @click="emit('close')" />
        <q-btn no-caps unelevated color="primary" :label="scheduled ? 'Save schedule' : 'Save and scan'"
          :loading="saving" :disable="!valid" @click="save" />
      </q-card-actions>
    </q-card>
  </q-dialog>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import type { DiscoveryConnection } from 'api/client'
import { sourceName } from '../../utils/discovery'
import { scheduleDraft, scheduleLabel } from '../../utils/discoveryQueue'

const props = defineProps<{ connection: DiscoveryConnection; saving: boolean; error: string }>()
const emit = defineEmits<{ close: []; save: [settings: ReturnType<typeof scheduleDraft>] }>()
const draft = scheduleDraft(props.connection)
const provider = draft.provider
const links = ['postgresql', 'rabbitmq', 'keycloak'].includes(provider ?? '')
const eligibleProvider = provider === 'postgresql' || provider === 'rabbitmq'
const record = provider === 'rabbitmq' ? 'queue' : 'login'
const common = [0, 15, 30, 60, 360, 720, 1440, 10080]
const intervals = [...common.map(value => ({ value, label: scheduleLabel(value) })), { label: 'Custom interval', value: -1 }]
const frequency = ref(common.includes(draft.intervalMinutes!) ? draft.intervalMinutes! : -1)
const custom = ref(draft.intervalMinutes || 60)
const paused = ref(!!draft.paused)
const include = ref(!!draft.includeInventory)
const threshold = ref(draft.autoAcceptAfter || 2)
const options = (props.connection.options ?? []).map(record => ({ value: record.id!, label: record.name + ' · ' + record.scope }))
const suspended = !!props.connection.schedule?.suspension
const trustedIds = ref(suspended ? [] : (draft.trustedIds ?? []).filter(id => options.some(o => o.value === id)))
const enabled = ref(!!draft.autoAcceptAfter && !suspended && !!props.connection.canAutomate)
const scheduled = computed(() => frequency.value !== 0)
const canEnable = computed(() => scheduled.value && props.connection.canAutomate && !!options.length)
const auto = computed(() => enabled.value && canEnable.value)
const minutes = computed(() => frequency.value === -1 ? custom.value : frequency.value)
const invalidInterval = computed(() => scheduled.value && (!Number.isInteger(minutes.value) || minutes.value < 15 || minutes.value > 10080))
const valid = computed(() => !invalidInterval.value && (!auto.value || trustedIds.value.length > 0))
const inventoryHint = computed(() => {
  if (links && !include.value) return 'Only possible application relationships will appear.'
  return 'Includes new records, conflicts and previously imported items no longer observed. Fuse never removes inventory.'
})
const summary = computed(() => !scheduled.value ? 'Scan once now. Run again from Schedules whenever you need.'
  : paused.value ? 'Scheduled scans and automatic changes will stay paused.'
    : 'The first scan will start within a minute. Scheduled checks use your current direct permissions.')

function save() {
  if (!valid.value) return
  draft.intervalMinutes = minutes.value
  draft.includeInventory = include.value
  draft.paused = scheduled.value && paused.value
  draft.autoAcceptAfter = auto.value ? threshold.value : 0
  draft.trustedIds = auto.value ? trustedIds.value : []
  emit('save', draft)
}
</script>

<style scoped>
.schedule-dialog { display: flex; flex-direction: column; flex-wrap: nowrap; max-height: calc(100dvh - 48px); overflow: hidden; width: 35rem; max-width: 96vw; color: var(--fuse-text); background: var(--fuse-card-bg); border-radius: 16px; overflow-wrap: anywhere; }
.dialog-title, .switch-line, .cadence, .included, h3, .callout { display: flex; gap: .7rem; align-items: center; }
.dialog-title, .switch-line { justify-content: space-between; }
.dialog-title, .fields { padding: 1.25rem 1.45rem; }
h2, h3 { margin: 0; font-weight: 650; line-height: 1.4; letter-spacing: -.02em; }
h2 { font-size: 1.22rem; }
h3 { font-size: .98rem; }
p { margin: 0; color: var(--fuse-text-muted); font-size: .84rem; line-height: 1.5; }
.dialog-title p { margin-top: .25rem; }
.fields, .group { display: grid; gap: 1rem; grid-template-columns: minmax(0, 1fr); }
.fields { overflow-y: auto; grid-auto-rows: max-content; }
.dialog-title, .q-card__actions { flex: none; }
.group { border-top: 1px solid var(--fuse-panel-border); padding-top: .95rem; gap: .8rem; }
.cadence { align-items: flex-start; }
.cadence .q-field { flex: 1; min-width: 0; }
.custom-pause { margin-top: -.7rem; }
.included { gap: .5rem; }
.callout { align-items: flex-start; background: var(--fuse-accent-soft); border-radius: 10px; padding: .8rem; font-size: .86rem; }
.callout .q-icon, h3 .q-icon { color: var(--q-primary); }
.attention { background: var(--fuse-status-drift-bg); }
.summary { border-top: 1px solid var(--fuse-panel-border); padding-top: .85rem; }
@media (max-width: 500px) {
  .dialog-title, .fields { padding: 1rem; }
  .cadence { flex-wrap: wrap; gap: .4rem; }
  .cadence .q-field { flex: 1 1 100%; }
}
</style>
