<template>
  <q-linear-progress v-if="loading" indeterminate aria-label="Loading connections" />
  <div v-else-if="failed" class="panel empty" role="alert">
    <h2>Connections could not be loaded</h2>
    <q-btn flat color="primary" no-caps label="Try again" @click="refresh()" />
  </div>
  <div v-else-if="!sources.length" class="panel empty">
    <q-icon name="cloud_queue" size="34px" color="primary" />
    <h2>No connections available for discovery</h2>
    <p>Connect PostgreSQL, Redis, MongoDB, RabbitMQ, Azure Service Bus or Keycloak.
      You also need read access to the connection and its inventory.</p>
    <q-btn no-caps unelevated color="primary" label="Open integrations" :to="{ name: 'integrations' }" />
  </div>
  <template v-else>
    <section class="panel" aria-label="Connection inspection">
      <div class="toolbar">
        <div class="heading">
          <span class="icon"><q-icon name="radar" size="24px" /></span>
          <div><h2>Inspect connections</h2><span class="muted">Compare accounts, queues and clients with inventory</span></div>
        </div>
        <q-select v-model="selected" class="picker" outlined dense label="Connection" :disable="!!progress"
          :options="options" map-options emit-value />
        <q-btn v-if="progress" no-caps outline color="primary" label="Cancel" icon="stop" @click="cancel" />
        <q-btn v-else no-caps unelevated color="primary" :label="results.length ? 'Inspect again' : 'Inspect'"
          :icon="results.length ? 'refresh' : 'search'" :disable="!targets.length" @click="inspect()" />
      </div>
      <div v-if="progress" class="progress" role="status">
        <span>{{ progress }}</span><q-linear-progress indeterminate />
      </div>
      <p v-if="cancelled" role="status" class="note">Inspection cancelled. Only completed checks are shown.</p>
      <div v-if="results.length" class="checks">
        <div v-for="{ source, report, error } in results" :key="source.id" class="check">
          <q-icon :name="report?.coverage === 'complete' ? 'check_circle_outline' : 'info_outline'" size="18px"
            :color="report?.coverage === 'complete' ? 'positive' : 'warning'" />
          <span class="source">{{ sourceName(source) }}</span>
          <span v-if="error">{{ error }}</span>
          <span v-else-if="report?.coverage === 'complete'">Complete</span>
          <span v-else-if="report?.coverage === 'limited'">Limited visibility · Some items may be hidden</span>
          <span v-else-if="report?.coverage === 'denied'">Access denied · Check the inspector’s read permissions</span>
          <span v-else>Unavailable · Check the connection and access</span>
          <span class="muted checked" v-if="report?.checkedAt">{{ report.checkedAt.toLocaleString() }}</span>
          <q-btn v-if="schedule(source)?.canConfigure" dense flat no-caps color="primary" icon="event_repeat"
            :label="schedule(source)?.schedule ? 'Edit schedule' : 'Set up discovery'"
            :to="{ name: 'discovery', query: { tab: 'schedules', setup: source.id } }" :disable="!!progress">
            <q-tooltip>Choose manual or recurring scans for this connection</q-tooltip>
          </q-btn>
          <q-btn dense flat no-caps color="primary" icon="refresh" :aria-label="'Recheck ' + source.name"
            :disable="!!progress" @click="inspect(source)"><q-tooltip>Recheck connection</q-tooltip></q-btn>
        </div>
      </div>
    </section>

    <ApplicationLinks v-if="store.hasPermission('application:read')" :rows="rows" :results="results"
      :resources="data?.resources" :busy="!!progress" @imported="inspect" />
    <div v-if="!results.length && !progress && !cancelled" class="panel empty">
      <q-icon name="compare_arrows" size="36px" color="primary" />
      <h2>See what’s already documented</h2>
      <p>Choose a connection or inspect them all. Fuse compares each observed identity with inventory at the same destination.</p>
      <p v-if="store.hasPermission('application:read')">Named PostgreSQL sessions, active RabbitMQ consumers and Keycloak client IDs can reveal application links.</p>
      <p>Nothing is imported, changed or deleted during inspection.</p>
    </div>
    <div v-else-if="!rows.length && !progress && results.length" class="panel empty" role="status">
      <h2>{{ noCoverage ? 'No results available' : 'No visible items' }}</h2>
      <p>{{ noCoverage ? 'Check the connections above and try again.' : 'Check the source scope and read permissions if you expected more.' }}</p>
    </div>
    <section v-else-if="rows.length" class="panel" aria-label="Discovered inventory">
      <div class="controls">
        <div role="group" aria-label="Filter by match" class="filters">
          <button v-for="(filter, i) in filters" :key="filter.label" type="button" :aria-pressed="filterIndex === i"
            @click="filterIndex = i">{{ filter.label }} <span>{{ counts[i] }}</span></button>
        </div>
        <q-input v-model="search" dense outlined clearable label="Search results" class="search">
          <template #prepend><q-icon name="search" /></template>
        </q-input>
      </div>
      <div v-if="!filtered.length" class="empty" role="status">
        <h2>No matching items</h2>
        <q-btn flat no-caps color="primary" label="Clear filters" @click="clear" />
      </div>
      <div v-else class="items">
        <div class="item labels" aria-hidden="true"><span>Observed item</span><span>Connection</span><span>Inventory match</span><span /></div>
        <article v-for="row in visible" :key="row.key" class="item" :aria-label="row.candidate.item?.name">
          <div class="observed">
            <span class="icon"><q-icon :name="kindIcon(row.candidate.item?.kind)" size="21px" /></span>
            <div><strong>{{ row.candidate.item?.name }}</strong>
              <div class="muted">{{ kindName(row.candidate.item?.kind) }} · {{ row.candidate.item?.scope }}</div></div>
          </div>
          <div class="connection"><span>{{ row.source.name }}</span>
            <div class="muted">{{ providerNames[row.source.provider!] }}</div></div>
          <div class="status">
            <span class="match" :class="row.match">
              <q-icon :name="matchDetails[row.match].icon" size="16px" /> {{ matchDetails[row.match].label }}
              <q-tooltip>{{ matchDetails[row.match].help }}</q-tooltip>
            </span>
            <div class="muted reason" v-if="row.candidate.reason">{{ row.candidate.reason }}</div>
          </div>
          <div class="actions">
            <q-btn v-if="row.focus" flat dense no-caps icon="account_tree" color="primary" :aria-label="'Explore ' + row.candidate.item?.name"
              :to="{ name: 'relationships', query: { focus: row.focus } }"><q-tooltip>Explore relationships</q-tooltip></q-btn>
            <q-btn v-if="canImport(row, store.hasPermission)" outline no-caps color="primary" :disable="!!progress"
              :label="row.match === DiscoveryMatch.Linked ? 'Link instance' : 'Review'" @click="active = row" />
            <span v-else-if="!row.focus && row.match !== DiscoveryMatch.Conflict" class="muted">Read only</span>
            <q-btn v-else-if="row.match === DiscoveryMatch.Conflict" flat no-caps color="primary" label="Inspect source"
              :to="sourceRoute(row.source)" />
          </div>
        </article>
      </div>
      <div v-if="filtered.length > pageSize" class="footer">
        <span>{{ filtered.length }} results</span>
        <q-pagination v-model="page" :max="Math.ceil(filtered.length / pageSize)" :max-pages="5" direction-links />
      </div>
    </section>
    <ReviewImportDialog v-if="active" :open="true" :source="active.source" :item="active.candidate.item"
      :instances="instances" :owner-instance-id="active.candidate.ownerInstanceId" :require-instance="active.match === DiscoveryMatch.Linked"
      @close="active = undefined" @imported="inspect(active.source)" />
  </template>
</template>

<script setup lang="ts">
import { computed, ref, shallowRef, watch } from 'vue'
import { DiscoveryMatch, type DiscoveryConnection, type ReviewSource } from 'api/client'
import { useFuseStore } from '../../stores/FuseStore'
import { useConnectionDiscovery } from '../../composables/useConnectionDiscovery'
import { useRelationships } from '../../composables/useRelationships'
import { canImport, filters, instanceOptions, matchDetails, sourceName, type DiscoveryRow } from '../../utils/discovery'
import { integrationProviders } from '../integrations/integrationProviders'
import { providerNames } from '../integrations/reviewDisplay'
import ApplicationLinks from './ApplicationLinks.vue'
import ReviewImportDialog from '../integrations/ReviewImportDialog.vue'

const props = defineProps<{ schedules: DiscoveryConnection[] }>()
const schedule = (source: ReviewSource) => props.schedules.find(c => c.source?.id === source.id && c.source?.provider === source.provider)
const store = useFuseStore()
const { loading, failed, refresh, selected, sources, targets, results, rows, progress, cancelled, inspect, cancel } = useConnectionDiscovery()
const { data } = useRelationships()
const instances = computed(() => instanceOptions(data.value?.resources))
const options = computed(() => [{ label: 'All connections (' + sources.value.length + ')', value: '' },
  ...sources.value.map(s => ({ label: sourceName(s), value: s.id! }))])
const noCoverage = computed(() => results.value.every(r => !r.report || ['unavailable', 'denied'].includes(r.report.coverage ?? '')))
const active = shallowRef<DiscoveryRow>()
const search = ref('')
const filterIndex = ref(0)
const page = ref(1)
const pageSize = 25
const counts = computed(() => filters.map(f => rows.value.filter(r => f.matches.includes(r.match)).length))
const filtered = computed(() => {
  const query = search.value?.trim().toLowerCase()
  return rows.value.filter(r => filters[filterIndex.value]!.matches.includes(r.match) && (!query || r.search.includes(query)))
})
const visible = computed(() => filtered.value.slice((page.value - 1) * pageSize, page.value * pageSize))
const kindName = (kind?: string) => kind === 'queue' ? 'Queue' : kind === 'client' ? 'Client' : 'Account'
const kindIcon = (kind?: string) => kind === 'queue' ? 'inbox' : kind === 'client' ? 'badge' : 'person_outline'
const sourceRoute = (source: ReviewSource) => ({
  name: integrationProviders.find(p => p.key === source.provider)?.route,
  query: { connection: source.id, kind: source.provider }
})
function clear() { search.value = ''; filterIndex.value = 0 }
watch(selected, clear)
watch([search, filterIndex], () => { page.value = 1 })
watch(filtered, results => { page.value = Math.min(page.value, Math.max(1, Math.ceil(results.length / pageSize))) })
</script>

<style scoped>
@import './discovery.css';
</style>
