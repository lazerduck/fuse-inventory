<template>
  <section class="panel queue" aria-label="Review queue">
    <div class="toolbar">
      <div class="heading">
        <span class="icon"><q-icon name="fact_check" size="23px" /></span>
        <div>
          <h2>Review queue</h2>
          <div class="muted">{{ summary }}</div>
        </div>
      </div>
      <q-select v-if="sources.length" v-model="source" class="picker" outlined dense label="Connection"
        :options="sourceOptions" map-options emit-value />
      <q-btn no-caps flat dense class="refresh" aria-label="Refresh" :loading="refreshing" @click="emit('refresh')">
        <q-icon name="refresh" /><span class="q-ml-sm">Refresh</span>
      </q-btn>
    </div>
    <p v-if="route.query.finding && !linked" role="status" class="note">The requested evidence is no longer available to you.</p>
    <div v-if="!sources.length" class="empty">
      <q-icon name="event_repeat" size="34px" color="primary" />
      <h2>Choose a connection to start</h2>
      <p>Run discovery once or set a schedule. The queue keeps the evidence and decisions together across scans.</p>
      <q-btn no-caps unelevated color="primary" label="Open schedules" :to="schedules" />
    </div>
    <template v-else>
      <div v-if="attention" class="attention" role="status">
        <q-icon name="info_outline" size="18px" />
        <span>{{ attention }} {{ attention === 1 ? 'connection needs' : 'connections need' }} attention.<span class="extra"> Some findings may be missing.</span></span>
        <router-link :to="schedules">View schedules</router-link>
      </div>
      <div class="controls">
        <div role="group" aria-label="Filter reviews" class="filters">
          <button type="button" v-for="label in queueFilters" :key="label" :aria-pressed="filter === label" @click="filter = label">
            {{ label }} <span>{{ count(label) }}</span>
          </button>
        </div>
        <q-input v-model="search" dense outlined clearable class="search" placeholder="Search findings" aria-label="Search findings">
          <template #prepend><q-icon name="search" /></template>
        </q-input>
      </div>
      <div v-if="!visible.length" class="empty" role="status">
        <q-icon name="task_alt" size="32px" color="primary" />
        <h2>{{ search ? 'No matching findings' : emptyTitle }}</h2>
        <p>{{ search ? 'Try a different item, application or connection.' : emptyText }}</p>
        <q-btn v-if="search" flat no-caps color="primary" label="Clear search" @click="search = ''" />
        <q-btn v-else-if="filter === 'To review'" no-caps flat color="primary" label="Open schedules" :to="schedules" />
      </div>
      <template v-else>
        <div class="review-row labels"><span>Finding</span><span>Connection</span><span>Decision</span><span class="end">Actions</span></div>
        <article v-for="entry in visible" :key="entry.row.key" :id="'finding-' + entry.row.key" :aria-label="'Finding for ' + entry.row.candidate.item?.name">
          <div class="review-row">
            <div class="subject">
              <span class="symbol" :class="{ inferred: entry.inference }"><q-icon :name="icon(entry)" size="20px" /></span>
              <div>
                <template v-if="entry.inference">
                  <router-link class="app" :to="focus('appi-' + entry.inference.link.instanceId)">{{ entry.inference.link.application }}</router-link>
                  <div class="descriptor">{{ verb(entry) }} <strong>{{ entry.row.candidate.item?.name }}</strong></div>
                </template>
                <template v-else>
                  <strong>{{ entry.row.candidate.item?.name }}</strong>
                  <div class="descriptor">{{ entry.row.candidate.item?.kind }} · {{ entry.row.candidate.item?.scope }}</div>
                </template>
              </div>
            </div>
            <div class="origin">
              <span>{{ entry.row.source.name }}</span>
              <div class="muted">{{ providerNames[entry.row.source.provider!] }}</div>
            </div>
            <div class="decision">
              <span class="match" :class="tone(entry)"><q-icon :name="mark(entry)" size="15px" /> {{ reviewLabel(entry) }}</span>
              <div class="muted">{{ formatWhen(entry.finding.decidedAt ?? entry.finding.lastSeen) }}</div>
            </div>
            <div class="actions">
              <q-btn dense flat no-caps label="Evidence" :aria-expanded="expanded === entry.row.key"
                :icon-right="expanded === entry.row.key ? 'expand_less' : 'expand_more'" @click="expand(entry)" />
              <q-btn v-if="canAccept(entry, store.hasPermission)" outline no-caps color="primary" label="Review"
                :disable="!!busy" @click="active = entry" />
              <q-btn v-else-if="entry.row.focus || entry.inference" flat dense no-caps color="primary" label="Explore"
                :to="focus(entry.row.focus ?? 'appi-' + entry.inference?.link.instanceId)" />
              <q-btn v-if="entry.connection.canDecide && entry.category === 'Dismissed'" no-caps outline color="primary"
                label="Reopen" :disable="!!busy" :loading="entry.row.key === busy" @click="decide(entry, false)" />
              <q-btn v-else-if="entry.connection.canDecide && entry.finding.decision === DiscoveryDecision.Pending" dense flat round
                icon="close" :aria-label="'Dismiss ' + entry.row.candidate.item?.name" :loading="entry.row.key === busy"
                :disable="!!busy" @click="decide(entry, true)"><q-tooltip>Dismiss</q-tooltip></q-btn>
            </div>
          </div>
          <div v-if="expanded === entry.row.key" class="evidence">
            <div class="basis">
              <h3>{{ entry.inference ? 'Why Fuse suggested this' : 'What Fuse observed' }}</h3>
              <p>{{ entry.evidence }}</p>
              <p v-if="entry.connection.schedule?.suspension">{{ entry.connection.schedule.suspension }}</p>
              <p v-else-if="checkMapping(entry)">Check the existing inventory before changing this mapping.</p>
              <p v-else-if="entry.category === 'Earlier'">The latest scan could not confirm this finding. Any saved relationship stays in place.</p>
              <p v-else-if="entry.finding.ruleNote">{{ entry.finding.ruleNote }}</p>
              <p v-else-if="entry.category === 'To review' && entry.inference && entry.connection.schedule?.autoAcceptAfter">
                {{ entry.connection.schedule.paused ? 'The rule is paused.' : 'Only consecutive, complete scheduled checks count. Fuse verifies the match again before saving.' }}
              </p>
              <router-link v-if="entry.row.focus" :to="focus(entry.row.focus)">Explore {{ entry.row.candidate.item?.name }} <q-icon name="arrow_forward" /></router-link>
            </div>
            <dl>
              <div><dt>First seen</dt><dd>{{ formatWhen(entry.finding.firstSeen) }}</dd></div>
              <div><dt>Last seen</dt><dd>{{ formatWhen(entry.finding.lastSeen) }}</dd></div>
              <div><dt>Scans seen</dt><dd>{{ entry.finding.sightings }}</dd></div>
              <div><dt>Scope</dt><dd>{{ entry.row.candidate.item?.scope }}</dd></div>
            </dl>
          </div>
        </article>
        <div v-if="filtered.length > size" class="footer">
          <span>{{ filtered.length }} findings</span>
          <q-pagination v-model="page" :max="Math.ceil(filtered.length / size)" :max-pages="5" direction-links />
        </div>
      </template>
    </template>
    <ReviewImportDialog v-if="active" :open="true" :source="active.row.source" :item="active.row.candidate.item"
      :finding-id="active.finding.id" :finding-revision="active.finding.revision" :instances="instances"
      :inference="active.inference" :owner-instance-id="active.row.candidate.ownerInstanceId"
      :require-instance="!active.inference && active.row.match === DiscoveryMatch.Linked"
      @close="active = undefined" @explore="active = undefined" />
  </section>
</template>

<script setup lang="ts">
import { computed, nextTick, ref, shallowRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useQuasar } from 'quasar'
import { DiscoveryDecision, DiscoveryMatch, ReviewDecision, type DiscoveryConnection } from 'api/client'
import { useFuseClient } from '../../composables/useFuseClient'
import { useRelationships } from '../../composables/useRelationships'
import { useFuseStore } from '../../stores/FuseStore'
import { instanceOptions, sourceName } from '../../utils/discovery'
import { canAccept, checkMapping, formatWhen, needsAttention, queueEntries, queueFilters, reviewLabel,
  type QueueEntry, type QueueFilter } from '../../utils/discoveryQueue'
import { providerNames, reviewError } from '../integrations/reviewDisplay'
import ReviewImportDialog from '../integrations/ReviewImportDialog.vue'

const props = defineProps<{ connections: DiscoveryConnection[]; refreshing: boolean }>()
const emit = defineEmits<{ refresh: [] }>()
const store = useFuseStore()
const client = useFuseClient()
const route = useRoute()
const router = useRouter()
const q = useQuasar()
const { data } = useRelationships()
const instances = computed(() => instanceOptions(data.value?.resources))
const sources = computed(() => props.connections.filter(c => c.schedule && c.source && !c.removed))
const sourceOptions = computed(() => [{ value: '', label: 'All connections' },
  ...sources.value.map(c => ({ label: sourceName(c.source!), value: c.source!.id! }))])
const source = computed({
  get: () => sources.value.find(c => c.source?.id === route.query.connection)?.source?.id ?? '',
  set: (id: string) => { void router.replace({ name: 'discovery', query: { tab: 'queue', connection: id || undefined } }) }
})
const selected = computed(() => sources.value.filter(c => !source.value || source.value === c.source?.id))
const attention = computed(() => selected.value.filter(c => needsAttention(c.schedule)).length)
const filter = ref<QueueFilter>('To review')
const entries = computed(() => queueEntries(selected.value))
const search = ref('')
const busy = ref('')
const active = shallowRef<QueueEntry>()
const expanded = ref('')
const page = ref(1)
const size = 20
const count = (label: QueueFilter) => entries.value.filter(e => e.category === label).length
const summary = computed(() => {
  const n = selected.value.length
  return n ? count('To review') + ' pending across ' + n + (n === 1 ? ' connection' : ' connections') : 'No saved scans yet'
})
const filtered = computed(() => entries.value.filter(e => e.category === filter.value && e.search.includes(search.value?.toLowerCase().trim() ?? '')))
const visible = computed(() => filtered.value.slice((page.value - 1) * size, page.value * size))
const schedules = { name: 'discovery', query: { tab: 'schedules' } }
const focus = (id: string) => ({ name: 'relationships', query: { focus: id } })
const emptyTitle = computed(() => ({ 'To review': 'No pending findings', Accepted: 'No accepted findings yet',
  Dismissed: 'Nothing dismissed', Earlier: 'No earlier findings' })[filter.value])
const emptyText = computed(() => ({
  'To review': 'New suggestions will appear here after the next scan.',
  Accepted: 'Confirmed links, automatic approvals and items saved elsewhere appear here.',
  Dismissed: 'Dismissed findings stay here until you reopen them.',
  Earlier: 'Pending findings that a later scan could not confirm appear here.'
})[filter.value])
const verb = (entry: QueueEntry) => entry.row.source.provider === 'rabbitmq' ? 'Consumes from'
  : entry.row.source.provider === 'keycloak' ? 'Owns client' : 'Connects as'
const icon = (entry: QueueEntry) => entry.inference ? 'account_tree' :
  entry.row.candidate.item?.kind === 'queue' ? 'inbox' : entry.row.candidate.item?.kind === 'client' ? 'badge' : 'person_outline'
const tone = (e: QueueEntry) => e.category === 'Accepted' ? 'Linked' : e.category !== 'To review' ? 'Documented'
  : checkMapping(e) || e.connection.schedule?.suspension || e.finding.ruleNote ? 'Conflict' : ''
const mark = (e: QueueEntry) => e.finding.decision === DiscoveryDecision.AutoAccepted ? 'auto_awesome'
  : e.category === 'Accepted' ? 'check_circle_outline' : e.category !== 'To review' ? 'history'
    : checkMapping(e) ? 'difference' : e.finding.ruleNote ? 'info_outline' : e.finding.consecutive ? 'event_repeat' : 'rate_review'
function expand(e: QueueEntry) { expanded.value = expanded.value === e.row.key ? '' : e.row.key }
async function decide(e: QueueEntry, dismiss: boolean) {
  if (busy.value) return
  busy.value = e.row.key
  try {
    await client.discoveryDecide(e.row.key, new ReviewDecision({ revision: e.finding.revision, dismiss }))
    q.notify({ type: 'positive', message: dismiss ? 'Finding dismissed. Reopen it from Dismissed.' : 'Reopened for manual review.', timeout: 2300 })
  } catch (error) {
    q.notify({ type: 'negative', message: reviewError(error) })
  } finally { busy.value = ''; emit('refresh') }
}
watch([filter, source, search], () => { page.value = 1; expanded.value = '' }, { flush: 'sync' })
const linked = computed(() => entries.value.find(e => e.row.key === route.query.finding))
// Navigate once. A periodic update should not move someone reading another finding.
watch(() => linked.value?.row.key, async id => {
  if (!id || !linked.value) return
  search.value = ''
  filter.value = linked.value.category
  page.value = Math.floor(filtered.value.findIndex(e => e.row.key === id) / size) + 1
  expanded.value = id
  await nextTick()
  const row = document.getElementById('finding-' + id)
  row?.scrollIntoView({ block: 'center' })
  row?.querySelector<HTMLButtonElement>('button[aria-expanded]')?.focus({ preventScroll: true })
}, { immediate: true })
watch(filtered, rows => { page.value = Math.min(page.value, Math.max(1, Math.ceil(rows.length / size))) })
</script>

<style scoped>
@import './discovery.css';
.queue .toolbar { padding-bottom: .75rem; }
.attention { display: flex; align-items: center; gap: .5rem; margin: .4rem 1.35rem 0; background: var(--fuse-panel-bg); border-radius: 10px; padding: .7rem .9rem; font-size: .84rem; }
.attention .q-icon { color: var(--q-primary); }
.attention a { margin-left: auto; white-space: nowrap; }
a { color: var(--q-primary); text-decoration: none; font-weight: 550; }
a:hover { text-decoration: underline; }
.review-row { display: grid; align-items: center; grid-template-columns: minmax(0,1.25fr) minmax(0,1fr) minmax(0,.9fr) 14.5rem; gap: .95rem; padding: 1rem 1.35rem; }
.review-row > * { min-width: 0; }
.review-row.labels { padding-block: .65rem; }
.end { text-align: right; }
article + article { border-top: 1px solid var(--fuse-panel-border); }
article:hover { background: color-mix(in srgb, var(--fuse-hover-bg) 40%, transparent); }
.subject, .descriptor { display: flex; align-items: center; gap: .75rem; }
.symbol { display: grid; place-items: center; width: 36px; height: 36px; flex: none; background: var(--fuse-panel-bg); color: var(--fuse-text-muted); border-radius: 10px; }
.symbol.inferred { background: var(--fuse-accent-soft); color: var(--q-primary); }
.app { font-weight: 650; color: var(--fuse-text); }
.app:hover { color: var(--q-primary); }
.descriptor { display: block; color: var(--fuse-text-muted); font-size: .84rem; margin-top: .2rem; }
.descriptor strong { color: var(--fuse-text); font-weight: 550; }
.origin .muted, .decision .muted { margin-top: .3rem; }
.actions { gap: .55rem; }
.actions .q-btn:first-child { color: var(--fuse-text-muted); }
.actions :deep(.q-icon) { font-size: 18px; }
.actions :deep(.q-btn .on-right) { margin-left: .15rem; }
.evidence { display: grid; grid-template-columns: 1.35fr 1fr; align-items: center; gap: 1rem 2rem; margin: 0 1.35rem 1.15rem; padding: 1rem 1.15rem; background: var(--fuse-panel-bg); border-radius: 10px; font-size: .86rem; }
.evidence > * { min-width: 0; }
.evidence h3 { font-size: .91rem; line-height: 1.45; margin: 0; font-weight: 650; }
.evidence p { margin: .4rem 0 0; color: var(--fuse-text-muted); }
.evidence a { display: inline-block; margin-top: .55rem; }
dl { margin: 0; display: grid; gap: .3rem; }
dl > div { display: flex; gap: .6rem; justify-content: space-between; }
dt { color: var(--fuse-text-muted); flex: none; }
dd { text-align: right; margin: 0; font-variant-numeric: tabular-nums; }
@media (max-width: 1100px) {
  .review-row { grid-template-columns: 1.15fr 1fr 1fr; }
  .review-row.labels { display: none; }
  .actions { grid-column: 1/-1; justify-content: flex-end; max-width: none; }
  article { border-top: 1px solid var(--fuse-panel-border); }
}
@media (max-width: 760px) {
  .review-row { grid-template-columns: minmax(0,1fr) auto; gap: .65rem; padding: 1rem; }
  .decision { grid-row: 1; grid-column: 2; text-align: right; }
  .origin { grid-column: 1/-1; display: flex; flex-wrap: wrap; gap: .2rem .55rem; align-items: baseline; font-size: .84rem; }
  .origin .muted { margin: 0; }
  .actions { justify-content: flex-start; }
  .attention { margin: 0 1rem; font-size: .79rem; padding: .45rem .6rem; }
  .attention .extra { display: none; }
  .controls { gap: .5rem; padding-block: .65rem; }
  .evidence { grid-template-columns: minmax(0,1fr); margin-inline: 1rem; padding: .9rem; }
}
@media (max-width: 480px) {
  .symbol, .attention .q-icon { display: none; }
  .filters button { padding: .4rem; }
  .decision .muted { font-size: .77rem; }
  .decision .match { font-size: .75rem; }
  .actions { gap: .25rem; }
}
</style>
