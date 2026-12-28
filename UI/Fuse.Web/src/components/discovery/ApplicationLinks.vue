<template>
  <section v-if="reports.length" class="panel link-panel" aria-label="Application links">
    <div class="toolbar">
      <div class="heading">
        <span class="icon"><q-icon name="account_tree" size="23px" /></span>
        <div>
          <h2>Application links <span class="total">{{ links.length }}</span></h2>
          <div class="muted">{{ summary }}</div>
        </div>
      </div>
      <button type="button" class="explain" :aria-expanded="showRules" @click="showRules = !showRules">
        How matching works <q-icon :name="showRules ? 'expand_less' : 'expand_more'" size="18px" />
      </button>
    </div>
    <div v-if="showRules" class="rules muted">
      <p>Fuse compares PostgreSQL application names, RabbitMQ consumer connection names and Keycloak client IDs with application names.
        Case and word separators can differ. Database and queue matches must be unique in the destination environment.
        Client IDs must match one instance across all environments.</p>
      <p>Clients supply these names. Review the evidence before adding a dependency or assigning an owner.
        Missing activity never removes a documented link.</p>
      <p v-if="scope">Counts below cover each entire connection. Only matches for {{ scope.focus.name }} are shown here.</p>
      <div v-for="{ source, report } in reports" :key="source.provider + '-' + source.id">
        {{ sourceName(source) }} · {{ report?.applicationLinks?.unmatched }} unmatched · {{ report?.applicationLinks?.ambiguous }} ambiguous
      </div>
    </div>
    <p class="note" v-for="warning in warnings" :key="warning" role="status"><q-icon name="info_outline" size="17px" /> {{ warning }}</p>
    <p v-if="!links.length && !busy" class="note">Only visible activity and registrations can be matched. Existing links stay in inventory.</p>
    <div v-if="links.length">
      <article v-for="item in shown" :key="item.key" class="link-row" :aria-label="'Application link for ' + item.link.application">
        <div class="pair">
          <component :is="isCurrent(item) ? 'div' : RouterLink" class="app" :to="isCurrent(item) ? undefined : instance(item)">
            <q-icon name="layers" size="18px" />
            <span><strong>{{ item.link.application }}</strong><small v-if="environments.get(item.link.instanceId!)">{{ environments.get(item.link.instanceId!) }}</small></span>
          </component>
          <div class="verb">
            <span>{{ verb(item) }}</span><q-icon name="east" size="17px" />
          </div>
          <div class="destination">
            <strong>{{ item.row.source.provider === 'postgresql' ? item.link.destination : item.link.item?.name }}</strong>
            <small>{{ observed(item) }}</small>
          </div>
        </div>
        <div class="status">
          <span class="match" :class="meta(item).style"><q-icon :name="meta(item).icon" size="15px" /> {{ meta(item).label }}</span>
          <button type="button" class="explain" :aria-expanded="expanded === item.key"
            @click="expanded = expanded === item.key ? '' : item.key">
            Evidence <q-icon :name="expanded === item.key ? 'expand_less' : 'expand_more'" size="16px" />
          </button>
        </div>
        <div class="actions">
          <q-btn v-if="canReviewLink(item, store.hasPermission)" outline color="primary" no-caps label="Review link"
            :disable="busy" @click="active = item" />
          <q-btn v-else-if="item.link.disposition === LinkDisposition.CheckExisting && item.row.candidate.ownerInstanceId"
            flat color="primary" no-caps label="View owner" icon-right="arrow_forward"
            :to="{ name: 'relationships', query: { focus: 'appi-' + item.row.candidate.ownerInstanceId } }" />
          <q-btn v-else-if="!isCurrent(item) || item.row.focus" flat color="primary" no-caps label="Explore" icon-right="arrow_forward"
            :to="isCurrent(item) ? { name: 'relationships', query: { focus: item.row.focus } } : instance(item)" />
          <span v-else class="muted">Read only</span>
        </div>
        <div v-if="expanded === item.key" class="evidence">
          <q-icon name="fact_check" size="20px" color="primary" />
          <div>
            <strong>{{ sourceName(item.row.source) }}</strong>
            <span v-if="item.checkedAt" class="muted"> · {{ item.checkedAt.toLocaleString() }}</span>
            <p>{{ linkReason(item) }}</p>
            <p v-if="item.link.disposition === LinkDisposition.CheckExisting">An existing relationship differs. Check the documented account, direction or owner before editing the record.</p>
            <p v-else-if="item.link.disposition === LinkDisposition.Documented">This matches the relationship already in inventory.</p>
            <p v-else>Fuse will check this evidence again before saving.</p>
          </div>
        </div>
      </article>
      <div v-if="links.length > 5" class="footer">
        {{ shown.length }} of {{ links.length }} links
        <q-btn flat dense no-caps color="primary" :label="limit < links.length ? 'Show more links' : 'Show fewer links'"
          @click="limit = limit < links.length ? limit + 15 : 5" />
      </div>
    </div>
  </section>
  <ReviewImportDialog v-if="active" :open="true" :source="active.row.source" :item="active.row.candidate.item"
    :instances="instances" :inference="active" @close="active = undefined"
    @imported="emit('imported', active.row.source)" @explore="active = undefined; emit('explore')" />
</template>
<script setup lang="ts">
import { computed, ref, shallowRef, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { LinkDisposition, type RelationshipResource, type ReviewSource } from 'api/client'
import ReviewImportDialog from '../integrations/ReviewImportDialog.vue'
import type { LinkScope } from '../../utils/linkScope'
import { useFuseStore } from '../../stores/FuseStore'
import { applicationLinks, canReviewLink, dispositions, linkReason, type LinkRow } from '../../utils/applicationLinks'
import { instanceOptions, sourceName, type DiscoveryRow, type ScanResult } from '../../utils/discovery'

const props = defineProps<{ rows: DiscoveryRow[], results: ScanResult[], resources?: RelationshipResource[], busy: boolean, scope?: LinkScope }>()
const emit = defineEmits<{ imported: [source: ReviewSource], explore: [] }>()
const active = shallowRef<LinkRow>()
const instances = computed(() => instanceOptions(props.resources))
const isCurrent = (item: LinkRow) => props.scope?.focus.kind === 'Instance' && props.scope.focus.id === item.link.instanceId
const store = useFuseStore()
const limit = ref(5)
const showRules = ref(false)
const expanded = ref('')
const reports = computed(() => props.results.filter(r => r.report?.applicationLinks))
const links = computed(() => applicationLinks(props.results, props.rows).filter(l => !props.scope || props.scope.includes(l)))
const shown = computed(() => links.value.slice(0, limit.value))
const environments = computed(() => new Map(props.resources?.filter(r => r.kind === 'Instance').map(r => [r.id, r.environmentName])))
const instance = (item: LinkRow) => ({ name: 'relationships', query: { focus: 'appi-' + item.link.instanceId } })
const meta = (item: LinkRow) => dispositions[item.link.disposition!]
const verb = (item: LinkRow) => item.row.source.provider === 'postgresql' ? 'Connects to'
  : item.row.source.provider === 'rabbitmq' ? 'Consumes from' : item.link.disposition === LinkDisposition.Documented ? 'Owns client' : 'May own client'
function observed({ row, link }: LinkRow) {
  const n = link.observations ?? 1
  if (row.source.provider === 'postgresql') return link.item?.name + ' · ' + n + (n === 1 ? ' session' : ' sessions')
  if (row.source.provider === 'rabbitmq') return link.destination + ' · ' + n + (n === 1 ? ' consumer' : ' consumers')
  return 'Keycloak · ' + link.destination
}
const summary = computed(() => {
  const parts = Object.values(LinkDisposition).map(status => {
    const n = links.value.filter(i => i.link.disposition === status).length
    return n ? n + ' ' + (status === LinkDisposition.CheckExisting ? 'to check' : dispositions[status].label.toLowerCase()) : ''
  }).filter(Boolean)
  const ambiguous = reports.value.reduce((sum, r) => sum + (r.report?.applicationLinks?.ambiguous ?? 0), 0)
  if (ambiguous && !props.scope) parts.push(ambiguous + ' ambiguous')
  return parts.join(' · ') || (props.busy ? 'Checking visible activity…' : reports.value.every(r =>
    ['denied', 'unavailable'].includes(r.report?.applicationLinks?.coverage ?? '')) ? 'Client activity could not be checked.' : props.scope
    ? 'No unique match for this record in the visible results.' : 'No unique matches found. Check client names and visibility.')
})
const warnings = computed(() => reports.value.flatMap(({ source, report }) => {
  switch (report?.applicationLinks?.coverage) {
    case 'denied': return [source.name + ' · The inspector cannot read client activity.']
    case 'unavailable': return [source.name + ' · Client activity is unavailable.']
    case 'limited': return [source.name + ' · Only some client activity was visible.']
    default: return []
  }
}))
watch(() => props.results, () => { expanded.value = ''; limit.value = 5 })
</script>
<style scoped>
@import './discovery.css';
.link-panel { container-type: inline-size; }
.heading { flex: 1 1 auto; }
.total { font-size: .8rem; color: var(--fuse-text-muted); font-variant-numeric: tabular-nums; margin-inline-start: .3rem; }
.link-row, .pair { display: grid; align-items: center; gap: 1rem; min-width: 0; }
.link-row { grid-template-columns: minmax(0,1fr) 9rem 8rem; border-top: 1px solid var(--fuse-panel-border); padding: .9rem 1.35rem; }
.pair { grid-template-columns: minmax(0,1fr) 9.2rem minmax(0,1.12fr); gap: .75rem; }
.app, .verb, .explain, .evidence { display: flex; align-items: center; gap: .55rem; }
.app { color: inherit; text-decoration: none; }
a.app:hover strong { text-decoration: underline; }
.app .q-icon, a.app:hover { color: var(--q-primary); }
.verb { color: var(--fuse-text-muted); font-size: .81rem; }
.verb .q-icon { color: var(--q-primary); }
small { display: block; font-size: .81rem; color: var(--fuse-text-muted); margin-block-start: .16rem; }
.status { display: grid; justify-items: start; gap: .18rem; grid-column: auto; grid-row: auto; }
.explain { border: none; color: var(--q-primary); background: transparent; font: inherit; font-size: .81rem; font-weight: 550; padding: .25rem; cursor: pointer; gap: .12rem; }
.explain:hover { text-decoration: underline; }
.explain:focus-visible, .app:focus-visible { outline: 2px solid var(--q-primary); outline-offset: 3px; }
.evidence, .rules { background: var(--fuse-panel-bg); border-radius: 10px; padding: .9rem 1rem; font-size: .85rem; }
.evidence { align-items: flex-start; grid-column: 1/-1; gap: .75rem; }
.evidence p { margin: .3rem 0 0; }
.rules { margin: 0 1.35rem 1rem; }
.rules p { margin: 0 0 .55rem; }
@container (max-width: 810px) {
  .link-row { grid-template-columns: 1fr auto; gap: .65rem; padding: .9rem 1rem; }
  .pair { grid-column: 1/-1; }
  .status { display: flex; align-items: center; flex-wrap: wrap; gap: .25rem; }
}
@container (max-width: 520px) {
  .pair { grid-template-columns: minmax(0,1fr); gap: .38rem; }
  .verb, .destination { padding-left: 1.68rem; }
  .verb .q-icon { transform: rotate(90deg); order: -1; margin-left: -1.65rem; }
  .status { gap: .4rem; }
  .match { font-size: .75rem; }
  .rules { margin-inline: 1rem; }
}
</style>
