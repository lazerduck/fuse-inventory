<template>
  <q-linear-progress v-if="isPending" indeterminate aria-label="Loading Docker reports" />
  <div v-else-if="isError" class="panel empty" role="alert">
    <h2>Docker reports could not be loaded</h2>
    <p>Check your access to platforms and applications.</p>
    <q-btn no-caps flat color="primary" label="Retry" @click="refresh" />
  </div>
  <template v-else>
    <section class="panel" aria-label="Reporting hosts">
      <div class="toolbar">
        <div class="heading">
          <span class="icon"><q-icon name="view_in_ar" size="24px" /></span>
          <div><h2>Docker workloads</h2>
            <span class="muted">{{ currentCount }} observed · {{ linkedCount }} linked<span v-if="missingCount"> · {{ missingCount }} unobserved</span> · {{ reportingCount }} active {{ reportingCount === 1 ? 'host' : 'hosts' }}</span>
          </div>
        </div>
        <q-input v-if="hosts.length" outlined dense clearable class="search" v-model="search" label="Search hosts or workloads">
          <template #prepend><q-icon name="search" /></template>
        </q-input>
        <q-btn outline no-caps color="primary" icon="refresh" label="Refresh" :loading="isFetching" @click="refresh" />
      </div>
      <div v-if="scopedPlatform" class="note">
        Showing hosts on this platform.
        <q-btn flat no-caps dense color="primary" label="Show all hosts" :to="{ name: 'discovery', query: { tab: 'docker' } }" />
      </div>
      <p v-if="!canLink" class="note">Read only. Updating an application instance requires additional permission.</p>
      <p v-else-if="relationships.isError.value" class="note" role="alert">Instance details are unavailable. Refresh before linking a workload.</p>
    </section>

    <div v-if="!hosts.length" class="panel empty">
      <q-icon name="dns" color="primary" size="32px" />
      <h2>No registered hosts here yet</h2>
      <p>Pair a reporting agent with a server, container host or cluster node to get started.</p>
      <q-btn outline no-caps color="primary" label="Open platforms" :to="{ name: 'platforms' }" />
    </div>
    <div v-else-if="!visible.length" class="panel empty" role="status">
      <h2>No matching workloads or hosts</h2>
      <q-btn flat no-caps color="primary" label="Clear search" @click="search = ''" />
    </div>
    <section v-for="{ host, rows, missing } in visible" :key="host.target!.platformId + '/' + host.target!.nodeId" class="panel"
      :aria-label="hostName(host)">
      <div class="host">
        <div class="heading">
          <q-icon name="dns" size="23px" />
          <div>
            <router-link class="host-name" :to="deviceRoute(host)">{{ hostName(host) }} <q-icon name="arrow_outward" size="14px" /></router-link>
            <div class="muted">{{ host.observedAt ? 'Last observation · ' + host.observedAt.toLocaleString() :
              'Last check-in · ' + host.lastSeenAt?.toLocaleString() }}</div>
          </div>
        </div>
        <span class="match" :class="isCurrent(host) ? (host.coverage === 'complete' ? 'Linked' : 'Conflict') : 'Documented'">
          <q-icon :name="isCurrent(host) ? 'sensors' : 'sensors_off'" size="16px" />{{ coverage[host.coverage ?? ''] ?? 'Unknown' }}
        </span>
        <q-btn dense flat color="primary" icon="account_tree" :aria-label="'Explore ' + host.platform"
          :to="{ name: 'relationships', query: { focus: 'platform-' + host.target!.platformId } }"><q-tooltip>Explore platform</q-tooltip></q-btn>
      </div>
      <p v-if="notice(host)" class="note">{{ notice(host) }}</p>
      <article v-for="row in missing" :key="row.instanceId" class="workload" :aria-label="'Unobserved workloads for ' + names.get(row.instanceId!)">
        <div class="observed">
          <span class="icon"><q-icon name="layers" size="21px" /></span>
          <div>
            <strong>{{ names.get(row.instanceId!) || 'Application instance' }}</strong>
            <div class="muted">{{ row.count }} {{ row.count === 1 ? 'workload' : 'workloads' }} · Last confirmed {{ row.lastConfirmedAt?.toLocaleDateString() }}</div>
          </div>
        </div>
        <div class="resolution">
          <span class="match Unobserved"><q-icon name="visibility_off" size="16px" /> Unobserved</span>
          <div class="muted">Check the service and discovery label. Hosting is unchanged.</div>
        </div>
        <div class="actions">
          <q-btn flat no-caps color="primary" icon="account_tree" label="Explore instance"
            :to="{ name: 'relationships', query: { focus: 'appi-' + row.instanceId } }" />
        </div>
      </article>
      <article v-for="item in rows" :key="item.containerId" class="workload" :aria-label="item.name">
        <div class="observed">
          <span class="icon"><q-icon name="view_in_ar" size="21px" /></span>
          <div>
            <strong>{{ item.name }}</strong>
            <div class="muted">{{ item.image }}</div>
            <div v-if="item.project || item.service" class="muted">Compose · {{ [item.project, item.service].filter(Boolean).join(' / ') }}</div>
          </div>
        </div>
        <div class="resolution">
          <span class="match" :class="badges[item.match!].style">
            <q-icon :name="badges[item.match!].icon" size="16px" />{{ badges[item.match!].label }}
          </span>
          <div v-if="item.instanceId && names.get(item.instanceId)" class="instance">{{ names.get(item.instanceId) }}</div>
          <div class="muted">{{ item.reason }}</div>
        </div>
        <div class="actions">
          <q-btn v-if="item.instanceId" flat dense color="primary" icon="account_tree" :aria-label="'Explore instance for ' + item.name"
            :to="{ name: 'relationships', query: { focus: 'appi-' + item.instanceId } }"><q-tooltip>Explore instance</q-tooltip></q-btn>
          <q-btn v-if="canLink && reviewable(item)" no-caps outline color="primary" :disable="!relationships.isSuccess.value"
            :label="item.instanceId ? 'Review link' : 'Match instance'" @click="active = { host, item }" />
        </div>
      </article>
    </section>
    <DockerSetup :instances="instances" :initially-open="reportingCount === 0" />
    <DockerLinkDialog v-if="active" :item="active.item" :host="active.host" :instances="instances"
      @close="active = undefined" @saved="refetch()" />
  </template>
</template>

<script setup lang="ts">
import { computed, ref, shallowRef } from 'vue'
import { useRoute } from 'vue-router'
import { useQuery } from '@tanstack/vue-query'
import { DockerMatch, type DockerHostView, type DockerCandidate } from 'api/client'
import { useFuseClient } from '../../composables/useFuseClient'
import { useFuseStore } from '../../stores/FuseStore'
import { useRelationships } from '../../composables/useRelationships'
import { instanceOptions } from '../../utils/discovery'
import DockerSetup from './DockerSetup.vue'
import DockerLinkDialog from './DockerLinkDialog.vue'

const coverage: Record<string, string> = {
  complete: 'Current', limited: 'Limited visibility', unavailable: 'Unavailable', disabled: 'Not enabled', stale: 'Stale'
}
const badges = {
  Suggested: { label: 'Suggested match', icon: 'link', style: 'Suggested' },
  Ambiguous: { label: 'Multiple matches', icon: 'call_split', style: 'Conflict' },
  Unmatched: { label: 'No match', icon: 'search', style: 'Documented' },
  Conflict: { label: 'Conflict', icon: 'report_problem', style: 'Conflict' },
  Linked: { label: 'Linked', icon: 'check_circle_outline', style: 'Linked' },
  Inactive: { label: 'Last seen', icon: 'schedule', style: 'Documented' }
}
const client = useFuseClient()
const store = useFuseStore()
const route = useRoute()
const canLink = computed(() => store.hasPermission('application:instance:update'))
const scopedPlatform = computed(() => typeof route.query.platformId === 'string' ? route.query.platformId : '')
const active = shallowRef<{ host: DockerHostView; item: DockerCandidate }>()
const relationships = useRelationships()
const { data, isPending, isError, isFetching, refetch } = useQuery({
  queryKey: computed(() => ['docker-discovery', store.currentUser?.id, store.isAdmin, store.userPermissions, store.posturePermissions]),
  queryFn: ({ signal }) => client.dockerDiscovery(signal),
  gcTime: 0, retry: 1,
  refetchInterval: computed(() => active.value ? false : 30_000),
  refetchOnWindowFocus: false
})
const instances = computed(() => instanceOptions(relationships.data.value?.resources))
const names = computed(() => new Map(instances.value.map(i => [i.value, i.label])))
const search = ref('')
const hosts = computed(() => (data.value ?? []).filter(h => h.target && (!scopedPlatform.value || h.target.platformId === scopedPlatform.value)))
const isCurrent = (host: DockerHostView) => host.coverage === 'complete' || host.coverage === 'limited'
const hostName = (host: DockerHostView) => [host.platform, host.node].filter(Boolean).join(' · ')
const deviceRoute = (host: DockerHostView) => ({
  name: 'registeredDevices', query: { platformId: host.target?.platformId, nodeId: host.target?.nodeId }
})
const current = computed(() => hosts.value.filter(isCurrent).flatMap(h => h.candidates ?? []))
const reportingCount = computed(() => hosts.value.filter(isCurrent).length)
const currentCount = computed(() => current.value.length)
const linkedCount = computed(() => current.value.filter(i => i.match === DockerMatch.Linked).length)
const missingCount = computed(() => hosts.value.flatMap(h => h.unobserved ?? []).reduce((sum, row) => sum + (row.count ?? 0), 0))
const visible = computed(() => {
  const query = search.value?.trim().toLowerCase()
  return hosts.value.flatMap(host => {
    const rows = host.candidates ?? []
    const missing = host.unobserved ?? []
    if (!query || hostName(host).toLowerCase().includes(query)) return [{ host, rows, missing }]
    const matches = rows.filter(i => [i.name, i.project, i.image, i.service, i.instanceId && names.value.get(i.instanceId), i.match]
      .join(' ').toLowerCase().includes(query))
    const absent = missing.filter(i => ('Unobserved ' + (names.value.get(i.instanceId!) ?? '')).toLowerCase().includes(query))
    return matches.length || absent.length ? [{ host, rows: matches, missing: absent }] : []
  })
})
const reviewable = (i: DockerCandidate) => i.match === DockerMatch.Suggested || i.match === DockerMatch.Ambiguous || i.match === DockerMatch.Unmatched
function notice(host: DockerHostView) {
  switch (host.coverage) {
    case 'disabled': return 'No collector report. Enable Docker discovery on a current Fuse agent to see workloads.'
    case 'stale': return 'No recent report. Check the reporting agent before linking.'
    case 'unavailable': return 'Inspection failed. Check the local collector and Docker access.'
    case 'limited': return 'Only part of the inventory is visible. The collector reports up to 50 running, labelled containers.'
    default: return host.candidates?.length ? '' : 'No running containers with the discovery label were observed.'
  }
}
function refresh() { void refetch(); void relationships.refetch() }
</script>

<style scoped>
@import './discovery.css';
.host { display: flex; gap: .85rem; flex-wrap: wrap; align-items: center; padding: 1.1rem 1.35rem; }
.host .heading { flex: auto; }
.host-name { font-size: .99rem; font-weight: 650; color: var(--fuse-text); text-decoration: none; }
.host-name:hover { color: var(--q-primary); text-decoration: underline; }
.workload { display: grid; grid-template-columns: 1fr 1fr minmax(11rem, auto); align-items: center; gap: 1rem;
  border-top: 1px solid var(--fuse-panel-border); padding: 1.25rem 1.35rem; }
.workload > *, .observed > div { min-width: 0; }
.resolution { display: grid; gap: .35rem; justify-items: start; }
.instance { font-weight: 550; font-size: .87rem; }
@media (max-width: 880px) {
  .workload { grid-template-columns: minmax(0, 1fr); }
  .host, .workload { padding: 1rem; }
  .host .heading { flex-basis: 100%; }
  .host .match { margin-right: auto; }
  .search { flex-basis: 100%; }
  .actions:empty { display: none; }
}
</style>
