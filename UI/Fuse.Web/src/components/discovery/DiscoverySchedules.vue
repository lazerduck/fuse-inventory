<template>
  <section class="panel schedules" aria-label="Discovery schedules">
    <div class="toolbar">
      <div class="heading">
        <span class="icon"><q-icon name="event_repeat" size="23px" /></span>
        <div>
          <h2>Discovery schedules</h2>
          <div class="muted">{{ active }} running on a schedule · {{ automatic }} with auto-accept</div>
        </div>
      </div>
      <q-input v-if="connections.length > 5" v-model="search" class="search" outlined dense clearable placeholder="Find a connection" aria-label="Find a connection">
        <template #prepend><q-icon name="search" /></template>
      </q-input>
      <q-btn no-caps flat dense class="refresh" aria-label="Refresh" :loading="refreshing" @click="emit('refresh')">
        <q-icon name="refresh" /><span class="q-ml-sm">Refresh</span>
      </q-btn>
    </div>
    <p class="note" v-if="!connections.some(c => c.canConfigure)">
      To manage schedules, sign in with direct permission to manage, refresh and import integration reviews and read the relevant inventory.
    </p>
    <p v-else class="note">A manual scan updates the queue. Only scheduled scans count towards auto-accept.</p>
    <div class="schedule-row labels"><span>Connection</span><span>Frequency</span><span>Latest scan</span><span class="align-end">Actions</span></div>
    <article v-for="c in visible" :key="c.source?.id" class="schedule-row" :aria-label="'Schedule for ' + c.source?.name">
      <div class="source-cell">
        <span class="source-icon"><q-icon :name="sourceIcon(c)" size="21px" /></span>
        <div><strong>{{ c.source?.name }}</strong><div class="muted">{{ providerNames[c.source?.provider ?? ''] }}</div></div>
      </div>
      <div class="timing">
        <div class="first-line">
          <span v-if="c.schedule?.suspension" class="match Conflict">Suspended</span>
          <span v-else-if="c.schedule?.paused" class="match Documented"><q-icon name="pause" /> Paused</span>
          <strong v-else-if="c.schedule">{{ scheduleLabel(c.schedule.intervalMinutes) }}</strong>
          <span v-else class="muted">Not set up</span>
        </div>
        <div v-if="c.schedule?.nextRun" class="muted">Next · {{ formatWhen(c.schedule.nextRun) }}</div>
        <div v-if="c.schedule?.autoAcceptAfter" class="rule" :class="{ inactive: c.schedule.paused || c.schedule.suspension }">
          <q-icon name="auto_awesome" size="14px" /> {{ c.schedule.paused || c.schedule.suspension ? 'Rule paused' : 'Auto-accept' }} · {{ c.schedule.autoAcceptAfter }} checks
        </div>
        <span v-else-if="c.schedule" class="muted">Manual review</span>
      </div>
      <div class="latest">
        <div v-if="c.schedule?.running || busy === c.source?.id" class="first-line"><q-spinner color="primary" size="17px" /> Checking…</div>
        <template v-else-if="c.schedule?.lastRun">
          <div class="first-line">
            <q-icon :name="needsAttention(c.schedule) ? 'info_outline' : 'check_circle_outline'" size="17px"
              :color="needsAttention(c.schedule) ? 'warning' : 'positive'" />
            {{ coverage(c.schedule) }}
          </div>
          <div class="muted">{{ formatWhen(c.schedule.lastRun.checkedAt) }} · {{ c.schedule.lastRun.scheduled ? 'Scheduled' : 'Manual' }}</div>
        </template>
        <span v-else-if="c.schedule" class="muted">Awaiting first scan</span>
        <span v-else class="muted">—</span>
        <router-link v-if="pending(c)" class="pending" :to="{ name: 'discovery', query: { tab: 'queue', connection: c.source?.id } }">
          {{ pending(c) }} to review <q-icon name="arrow_forward" size="14px" />
        </router-link>
      </div>
      <div class="actions">
        <template v-if="c.canConfigure">
          <q-btn v-if="!c.schedule" no-caps color="primary" outline icon="add" label="Set up" :disable="!!busy" @click="edit(c)" />
          <template v-else>
            <q-btn v-if="!c.schedule.suspension" no-caps color="primary" outline label="Run now" :loading="busy === c.source?.id"
              :disable="!!busy || c.schedule.running" @click="scan(c)" />
            <q-btn v-if="!c.removed" no-caps flat color="primary" :label="c.schedule.suspension ? 'Review settings' : 'Edit'"
              :disable="!!busy" @click="edit(c)" />
            <q-btn flat round dense icon="more_horiz" :aria-label="'More actions for ' + c.source?.name" :disable="!!busy">
              <q-menu auto-close>
                <q-list dense class="q-py-sm">
                  <q-item v-if="c.schedule.intervalMinutes && !c.schedule.suspension && (!c.schedule.autoAcceptAfter || c.canAutomate)" clickable @click="toggle(c)">
                    <q-item-section avatar><q-icon :name="c.schedule.paused ? 'play_arrow' : 'pause'" /></q-item-section>
                    <q-item-section>{{ c.schedule.paused ? 'Resume schedule' : 'Pause schedule' }}</q-item-section>
                  </q-item>
                  <q-item clickable @click="remove(c)">
                    <q-item-section avatar><q-icon name="delete_outline" /></q-item-section>
                    <q-item-section>Remove schedule</q-item-section>
                  </q-item>
                </q-list>
              </q-menu>
            </q-btn>
          </template>
        </template>
        <span v-else class="muted">Read only</span>
      </div>
      <div v-if="warning(c.schedule)" role="status" class="warning">
        <q-icon name="info_outline" size="17px" /><span>{{ warning(c.schedule) }}</span>
      </div>
    </article>
    <div v-if="!visible.length" class="empty">No matching connections.</div>
    <ScheduleDialog v-if="editing" :connection="editing" :saving="!!busy" :error="error" @close="editing = undefined" @save="save" />
  </section>
</template>

<script setup lang="ts">
import { computed, onMounted, ref, shallowRef } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useQuasar } from 'quasar'
import type { DiscoveryConnection, DiscoveryScheduleView, SaveDiscoverySchedule } from 'api/client'
import { useFuseClient } from '../../composables/useFuseClient'
import { formatWhen, needsAttention, pending, scheduleDraft, scheduleLabel } from '../../utils/discoveryQueue'
import { sourceName } from '../../utils/discovery'
import { providerNames, reviewError } from '../integrations/reviewDisplay'
import ScheduleDialog from './ScheduleDialog.vue'

const props = defineProps<{ connections: DiscoveryConnection[]; refreshing: boolean }>()
const emit = defineEmits<{ refresh: [] }>()
const route = useRoute()
const router = useRouter()
const client = useFuseClient()
const q = useQuasar()
const search = ref('')
const busy = ref('')
const error = ref('')
const editing = shallowRef<DiscoveryConnection>()
const activePlans = computed(() => props.connections.filter(c => c.schedule?.intervalMinutes && !c.schedule.paused && !c.schedule.suspension))
const active = computed(() => activePlans.value.length)
const automatic = computed(() => activePlans.value.filter(c => c.schedule?.autoAcceptAfter).length)
const visible = computed(() => props.connections.filter(c => c.source && sourceName(c.source).toLowerCase().includes(search.value?.trim().toLowerCase() ?? '')))
const sourceIcon = (c: DiscoveryConnection) => ['servicebus', 'rabbitmq'].includes(c.source?.provider ?? '') ? 'inbox'
  : c.source?.provider === 'keycloak' ? 'badge' : 'storage'
function coverage(s: DiscoveryScheduleView) {
  if (s.lastRun?.truncated) return 'Result limit reached'
  if (s.lastRun?.coverage === 'denied') return 'Access denied'
  if (s.lastRun?.coverage === 'unavailable') return 'Unavailable'
  if (s.lastRun?.coverage === 'limited') return 'Limited visibility'
  if (s.lastRun?.activityCoverage && s.lastRun.activityCoverage !== 'visible') return 'Limited activity'
  return 'Complete'
}
function warning(s?: DiscoveryScheduleView) {
  if (!s || !needsAttention(s)) return ''
  if (s.suspension) return s.suspension
  if (s.lastRun?.truncated) return 'Only the first 500 findings are shown. Automatic changes are on hold for this scan.'
  return 'Some data may be missing. Check connection access.' +
    (s.autoAcceptAfter ? ' No automatic changes were made.' : '') +
    (s.lastComplete ? ' Last complete scan · ' + formatWhen(s.lastComplete) : '')
}
function edit(c: DiscoveryConnection) {
  error.value = ''
  editing.value = c
}
onMounted(async () => {
  const setup = route.query.setup
  if (!setup) return
  // Quasar closes open dialogs on navigation. Consume the shortcut before opening the editor.
  if (await router.replace({ name: 'discovery', query: { tab: 'schedules' } })) return
  const connection = props.connections.find(c => c.source?.id === setup && c.canConfigure && !c.removed)
  if (connection) edit(connection)
})
async function perform(id: string, action: () => Promise<void>, message: string) {
  if (busy.value) return
  busy.value = id
  error.value = ''
  try {
    await action()
    editing.value = undefined
    q.notify({ message, type: 'positive', timeout: 2000 })
  } catch (e) {
    error.value = reviewError(e)
    if (!editing.value) q.notify({ message: error.value, type: 'negative' })
  } finally {
    busy.value = ''
    emit('refresh')
  }
}
function scan(c: DiscoveryConnection) {
  void perform(c.source!.id!, () => client.discoveryRunNow(c.schedule!.id!, c.schedule!.revision), 'Scan finished. Check the latest result.')
}
function save(settings: SaveDiscoverySchedule) {
  void perform(settings.integrationId!, async () => {
    await client.discoverySaveSchedule(settings)
    if (!settings.intervalMinutes) {
      editing.value = undefined
      const current = (await client.discoveryBoard()).find(c => c.source?.id === settings.integrationId && c.source?.provider === settings.provider)
      if (current?.schedule?.intervalMinutes === 0)
        await client.discoveryRunNow(current.schedule.id!, current.schedule.revision)
    }
  }, settings.intervalMinutes ? 'Schedule saved.' : 'Manual scan finished.')
}
function toggle(c: DiscoveryConnection) {
  const settings = scheduleDraft(c)
  settings.paused = !settings.paused
  if (!settings.paused && settings.autoAcceptAfter) {
    q.dialog({
      title: 'Resume automatic checks?',
      message: 'Fuse will start checking ' + c.source!.name + ' again under your permissions. Auto-accept will require ' +
        settings.autoAcceptAfter + ' new qualifying scans.',
      cancel: { flat: true, noCaps: true }, ok: { label: 'Resume schedule', noCaps: true }
    }).onOk(() => { void perform(c.source!.id!, () => client.discoverySaveSchedule(settings), 'Schedule resumed.') })
    return
  }
  void perform(c.source!.id!, () => client.discoverySaveSchedule(settings), settings.paused ? 'Schedule paused.' : 'Schedule resumed.')
}
function remove(c: DiscoveryConnection) {
  q.dialog({
    title: 'Remove this schedule?',
    message: 'This removes the schedule and review history for ' + c.source!.name + '. Saved inventory and audit entries stay in Fuse.',
    cancel: { noCaps: true, flat: true }, ok: { label: 'Remove schedule', color: 'negative', noCaps: true }
  }).onOk(() => {
    void perform(c.source!.id!, () => client.discoveryRemoveSchedule(c.schedule!.id!, c.schedule!.revision), 'Schedule removed.')
  })
}
</script>

<style scoped>
@import './discovery.css';
.schedule-row { display: grid; grid-template-columns: 1.15fr 1fr 1.1fr auto; gap: 1rem; align-items: center; padding: 1.05rem 1.35rem; }
.schedule-row > * { min-width: 0; }
.schedule-row + article { border-top: 1px solid var(--fuse-panel-border); }
.labels { padding-block: .7rem; }
.align-end { text-align: right; }
.align-end, .actions { min-width: 12rem; }
.source-cell, .first-line, .rule, .warning { display: flex; align-items: center; gap: .45rem; }
.source-cell { gap: .8rem; }
.first-line { font-weight: 550; }
.source-icon { display: grid; place-items: center; width: 38px; height: 38px; flex: none; color: var(--fuse-text-muted); background: var(--fuse-panel-bg); border-radius: 11px; }
.rule, .pending { font-size: .82rem; font-weight: 550; color: var(--q-primary); text-decoration: none; }
.rule.inactive { color: var(--fuse-text-muted); }
.pending:hover { text-decoration: underline; }
.timing > * + *, .latest > * + *, .source-cell .muted { margin-top: .25rem; }
.pending { display: inline-block; }
.warning { grid-column: 1/-1; color: var(--fuse-text-muted); font-size: .83rem; background: var(--fuse-panel-bg); border-radius: 9px; padding: .6rem .85rem; }
.actions { gap: .35rem; }
@media (max-width: 1050px) {
  .schedule-row { grid-template-columns: minmax(0,1fr) minmax(0,1fr) auto; }
  .source-cell { grid-column: 1/-1; }
  .labels { display: none; }
  .actions { max-width: none; }
}
@media (max-width: 650px) {
  .schedule-row { grid-template-columns: 1fr 1fr; gap: .8rem; padding: 1rem; align-items: start; }
  .actions { grid-column: 1/-1; min-width: 0; justify-content: flex-start; }
  .first-line, .rule { align-items: flex-start; }
  .first-line .q-icon, .rule .q-icon { margin-top: .15rem; }
}
</style>
