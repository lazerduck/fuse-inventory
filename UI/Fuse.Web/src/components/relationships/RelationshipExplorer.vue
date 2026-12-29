<template>
  <section class="explorer" aria-label="Inventory relationships" :class="{ embedded: !!startKey }">
    <div v-if="query.isLoading.value" role="status" class="notice"><q-spinner /> Loading relationships…</div>
    <div v-else-if="query.error.value" role="alert" class="notice">
      Relationships are unavailable.
      <q-btn flat no-caps dense color="primary" label="Retry relationships" @click="query.refetch()" />
    </div>
    <template v-else>
      <button v-if="startKey && start" class="summary" :class="{ overview: !!summaries.length || !!start.owner || start.kind === 'Instance' }"
        :aria-expanded="expanded" @click="expanded ? expanded = false : openGroup('All')">
        <q-icon name="account_tree" class="text-primary" size="21px" />
        <strong>Relationships</strong>
        <span class="metrics">
          <span class="summary-metric"><b>{{ incoming }}</b> incoming</span>
          <span class="summary-metric"><b>{{ initial.length - incoming }}</b> outgoing</span>
        </span>
        <span v-if="risks" class="risk-count"><q-icon name="warning_amber" /> {{ risks }} active {{ risks === 1 ? 'risk' : 'risks' }}</span>
        <span class="summary-action">{{ expanded ? 'Close' : 'Explore' }} <q-icon :name="expanded ? 'expand_less' : 'expand_more'" /></span>
      </button>
      <div v-if="start && !expanded && (summaries.length || start.owner || start.kind === 'Instance')" class="highlights">
        <div v-if="start.owner || start.kind === 'Instance'" class="facts">
          <span v-if="start.owner"><q-icon name="groups" size="18px" /> {{ start.owner }}</span>
          <span v-if="start.version"><q-icon name="sell" size="15px" /> {{ start.version }}</span>
          <InstanceHealth v-if="start.kind === 'Instance' && start.id" :instance-id="start.id" />
        </div>
        <div v-if="summaries.length" class="overview-grid" :class="{ balanced: summaries.length === 5 || summaries.length === 6 }">
          <button v-for="{ label, group: category, icon, names } in summaries" :key="category + label" type="button"
            class="overview-item" :aria-label="'Show ' + label.toLowerCase() + ' relationships · ' + names.slice(0, 2).join(', ')"
            @click="openGroup(category)">
            <span class="overview-title"><q-icon :name="icon" size="17px" /> {{ label }} <b>{{ names.length }}</b></span>
            <span class="overview-text">{{ names.slice(0, 2).join(', ') }}{{ names.length > 2 ? ' +' + (names.length - 2) : '' }}</span>
            <q-tooltip v-if="names.length > 1">{{ names.slice(0, 8).join(' · ') }}{{ names.length > 8 ? ' …' : '' }}</q-tooltip>
          </button>
        </div>
      </div>
      <div v-if="!startKey || expanded" class="workspace">
        <div v-if="!startKey" class="picker" :class="{ tracing }">
          <ResourcePicker :index="index" :selected="focus" label="Find a resource" @pick="choose" />
          <template v-if="tracing">
            <q-btn :disable="!destination" flat dense round color="primary" icon="swap_horiz" aria-label="Reverse path"
              @click="setPath(destination?.key, focusKey)"><q-tooltip>Reverse path</q-tooltip></q-btn>
            <ResourcePicker :index="index" :selected="destination" :exclude="focusKey" label="Connect to"
              @pick="key => setPath(focusKey, key ?? '')" />
            <q-btn flat round icon="close" aria-label="Close path" @click="setPath(focusKey)" />
          </template>
          <div v-else class="picker-actions">
            <q-btn v-if="focus" flat no-caps icon="route" color="primary" label="Trace connection" @click="setPath(focusKey, '')" />
            <q-btn flat round icon="refresh" aria-label="Refresh relationships" :loading="query.isFetching.value" @click="query.refetch()" />
          </div>
        </div>
        <div v-if="!focus" class="starting-points">
          <h2>{{ focusKey ? 'Resource unavailable' : 'Start exploring' }}</h2>
          <p>{{ focusKey ? 'This record may have changed or you may no longer have access.' : 'Choose a resource above or start with one of the most connected records.' }}</p>
          <div class="start-grid">
            <button v-for="r in suggestions" :key="r.key" class="neighbour" @click="choose(r.key)">
              <span class="resource-icon"><q-icon :name="styleFor(r)[1]" /></span>
              <span class="node-text"><strong>{{ r.name }}</strong><span>{{ [styleFor(r)[0], index.context(r)].filter(Boolean).join(' · ') }}</span>
              <span class="verb">{{ index.related.get(r.key!)?.length ?? 0 }} connections</span></span>
              <q-icon name="chevron_right" />
            </button>
          </div>
          <p v-if="!suggestions.length">No resources are visible yet.</p>
        </div>
        <ConnectionPath v-else-if="tracing" :index="index" :start="focus" :target-key="targetKey" @open="key => setPath(key)" />
        <template v-else>
          <div class="explorer-toolbar">
            <nav v-if="trail.length" class="trail" aria-label="Exploration path">
              <button v-for="(key, i) in trail" :key="i" @click="returnTo(i)">{{ index.nodes.get(key)?.name }} <q-icon name="chevron_right" /></button>
              <span>{{ focus.name }}</span>
            </nav>
            <div v-else-if="groups.length <= 1" class="help">
              {{ rows.length ? 'Select a connected record to keep exploring.' : 'No visible relationships for this record.' }}
            </div>
            <div class="filters" v-if="groups.length > 1">
              <button v-for="g in ['All', ...groups]" :key="g" :aria-pressed="group === g" @click="group = g">{{ g }}</button>
            </div>
            <q-btn v-if="startKey" color="primary" flat dense no-caps icon="open_in_full" label="Full explorer"
              :to="{ name: 'relationships', query: { focus: focusKey, from: origin } }" />
          </div>
          <FindApplicationLinks v-if="checking && scope" :scope="scope" :resources="query.data.value?.resources"
            @close="closeCheck" />
          <div class="diagram">
            <article class="focus-card" tabindex="-1" ref="focusCard" aria-live="polite">
              <div class="focus-kind"><q-icon :name="styleFor(focus)[1]" size="19px" /> {{ styleFor(focus)[0] }}</div>
              <h2>{{ focus.name }}</h2>
              <span v-if="index.context(focus)" class="focus-context">{{ index.context(focus) }}</span>
              <InstanceHealth v-if="focus.kind === 'Instance' && focus.id" :instance-id="focus.id" />
              <dl v-if="focus.owner || focus.version || focus.checkedAt">
                <template v-if="focus.owner"><dt>Owner</dt><dd>{{ focus.owner }}</dd></template>
                <template v-if="focus.version"><dt>Version</dt><dd>{{ focus.version }}</dd></template>
                <template v-if="focus.checkedAt"><dt>Checked</dt><dd>{{ focus.checkedAt.toLocaleString() }}</dd></template>
              </dl>
              <div v-if="record || impact || scope" class="actions">
                <q-btn v-if="record" dense flat color="primary" no-caps icon="description" :label="recordLabel" :to="record" />
                <q-btn v-if="focus.kind === 'Platform' && store.hasPermission('application:read')" dense flat no-caps
                  color="primary" icon="view_in_ar" label="Docker workloads"
                  :to="{ name: 'discovery', query: { tab: 'docker', platformId: focus.id } }" />
                <q-btn v-if="scope" dense flat color="primary" no-caps icon="radar" :aria-expanded="checking"
                  :label="checking ? 'Close results' : 'Find links'" @click="checking = !checking">
                  <q-tooltip>Check {{ scope.sources.length }} {{ scope.sources.length === 1 ? 'connection' : 'connections' }} for this record</q-tooltip>
                </q-btn>
                <q-btn v-if="impact" dense flat color="primary" no-caps icon="crisis_alert" label="Preview impact" :to="impact" />
              </div>
            </article>
            <section v-for="side in sides" :key="side.name" class="side" :class="side.name" :aria-label="side.title">
              <header><q-icon :name="side.name === 'incoming' ? 'south_east' : 'north_east'" /> {{ side.title }} <span>{{ side.rows.length }}</span></header>
              <div class="connections">
                <div v-for="(row, i) in side.rows.slice(0, limits[side.name])" :key="i" class="branch">
                <button class="neighbour"
                  :aria-label="exploreLabel(row)" @click="follow(row.resource.key)">
                  <span class="resource-icon"><q-icon :name="styleFor(row.resource)[1]" /></span>
                  <span class="node-text">
                    <span class="verb">{{ row.caption }}</span>
                    <strong>{{ row.resource.name }}</strong>
                    <span>{{ [styleFor(row.resource)[0], index.context(row.resource)].filter(Boolean).join(' · ') }}</span>
                    <span v-if="row.resource.owner" class="owner">{{ row.resource.owner }}</span>
                    <span v-if="row.description" class="explanation">{{ row.description }}</span>
                  </span>
                  <q-icon name="chevron_right" class="more" />
                </button>
                <router-link v-if="row.discovery?.findingId" class="decision-link"
                  :to="{ name: 'discovery', query: { tab: 'queue', finding: row.discovery.findingId } }"
                  :aria-label="'View discovery evidence for ' + row.resource.name">
                  <q-icon :name="row.discovery.automatic ? 'auto_awesome' : 'fact_check'" size="15px" />
                  View discovery evidence <q-icon name="arrow_forward" size="14px" />
                </router-link>
                </div>
                <div v-if="!side.rows.length" class="empty">No visible {{ side.name }} links</div>
              </div>
              <q-btn v-if="side.rows.length > limits[side.name]" no-caps dense flat color="primary"
                :label="'Show more (' + (side.rows.length - limits[side.name]) + ')'" @click="limits[side.name] += 12" />
            </section>
          </div>
        </template>
        <details v-if="query.data.value?.warnings?.length" class="unresolved">
          <summary>{{ query.data.value.warnings.length }} unresolved inventory {{ query.data.value.warnings.length === 1 ? 'link' : 'links' }}</summary>
          <div v-for="(warning, i) in query.data.value.warnings" :key="i">{{ warning }}</div>
        </details>
      </div>
    </template>
  </section>
</template>

<script setup lang="ts">
import { computed, defineAsyncComponent, nextTick, ref, watch } from 'vue'
import { linkScope } from '../../utils/linkScope'
import { useRoute, useRouter } from 'vue-router'
import type { RelationshipResource } from 'api/client'
import { useRelationships } from '../../composables/useRelationships'
import { useFuseStore } from '../../stores/FuseStore'
import ConnectionPath from './ConnectionPath.vue'
import ResourcePicker from './ResourcePicker.vue'
import { validateDocumentationOrigin } from '../../utils/documentationNavigation'
import InstanceHealth from './InstanceHealth.vue'
import { impactRoute, overviewGroups, overviewNames, recordRoute, relationshipIndex, resourceStyle, type RelatedRow } from '../../utils/relationships'

const FindApplicationLinks = defineAsyncComponent(() => import('./FindApplicationLinks.vue'))
const props = defineProps<{ startKey?: string }>()
const route = useRoute()
const router = useRouter()
const store = useFuseStore()
const query = useRelationships()
const index = computed(() => relationshipIndex(query.data.value))
const expanded = ref(false)
const trail = ref<string[]>([])
const localKey = ref(props.startKey)
const focusKey = computed(() => props.startKey ? localKey.value : typeof route.query.focus === 'string' ? route.query.focus : undefined)
const focus = computed(() => index.value.nodes.get(focusKey.value))
const focusCard = ref<HTMLElement>()
const checking = ref(false)
const scope = computed(() => linkScope(focus.value, index.value, store.hasPermission))
const checkContext = computed(() => JSON.stringify([store.currentUser?.id, store.isAdmin, store.userPermissions,
  store.posturePermissions, scope.value?.sources.map(s => [s.provider, s.id, s.targetId])]))
async function closeCheck() {
  checking.value = false
  await nextTick()
  focusCard.value?.focus()
}
const start = computed(() => index.value.nodes.get(props.startKey))
const initial = computed(() => index.value.related.get(props.startKey ?? '') ?? [])
const summaries = computed(() => overviewGroups(initial.value).map(bucket => ({
  label: bucket.label, group: bucket.group, icon: bucket.icon, names: overviewNames(bucket)
})))
const incoming = computed(() => initial.value.filter(r => r.incoming).length)
const risks = computed(() => new Set(initial.value
  .filter(r => r.resource.kind === 'Risk' && !['Closed', 'Mitigated'].includes(r.resource.status ?? ''))
  .map(r => r.resource.key)).size)
const origin = computed(() => validateDocumentationOrigin(route.query.from))
const record = computed(() => focus.value && focusKey.value !== props.startKey ? recordRoute(focus.value, origin.value) : undefined)
const recordLabel = computed(() => {
  const kind = focus.value?.kind
  if (kind === 'Queue' || kind === 'Topic' || kind === 'Subscription') return 'Open broker'
  if (kind === 'Integration' || kind === 'SecretProvider') return 'Open integrations'
  return 'Open record'
})
const impact = computed(() => focus.value && store.hasPermission('application:read') ? impactRoute(focus.value) : undefined)
const group = ref('All')
const limits = ref({ incoming: 5, outgoing: 5 })
const rows = computed(() => index.value.related.get(focusKey.value ?? '') ?? [])
const groups = computed(() => [...new Set(rows.value.map(r => r.group))].sort())
const sides = computed(() => {
  const visible = rows.value.filter(r => group.value === 'All' || group.value === r.group)
  return [
    { name: 'incoming' as const, title: 'Incoming', rows: visible.filter(r => r.incoming) },
    { name: 'outgoing' as const, title: 'Outgoing', rows: visible.filter(r => !r.incoming) }
  ]
})
const tracing = computed(() => !props.startKey && !!focus.value && typeof route.query.to === 'string')
const targetKey = computed(() => typeof route.query.to === 'string' ? route.query.to : '')
const destination = computed(() => index.value.nodes.get(targetKey.value))
function setPath(start?: string, to?: string) {
  trail.value = []
  void router.push({ name: 'relationships', query: { ...route.query, focus: start, to } })
}
const styleFor = (node: RelationshipResource) => resourceStyle[node.kind!]
const displayName = (node: RelationshipResource) => [node.name, index.value.context(node)].filter(Boolean).join(' · ')
const exploreLabel = (row: RelatedRow) => 'Explore ' + [displayName(row.resource), row.caption, row.description].filter(Boolean).join(' · ')
const suggestions = computed(() => [...index.value.nodes.values()].filter(n => n.kind && n.key)
  .sort((a, b) => (index.value.related.get(b.key!)?.length ?? 0) - (index.value.related.get(a.key!)?.length ?? 0)).slice(0, 6))
async function openGroup(category: string) {
  expanded.value = true
  trail.value = []
  localKey.value = props.startKey
  await nextTick()
  group.value = category
  focusCard.value?.focus({ preventScroll: true })
}
function navigate(key?: string) {
  if (props.startKey) localKey.value = key
  else void router.push({ name: 'relationships', query: { ...route.query, focus: key, to: tracing.value && key && key !== targetKey.value ? targetKey.value : undefined } })
}
function choose(key?: string | null) {
  trail.value = []
  navigate(key ?? undefined)
}
function returnTo(index: number) {
  const key = trail.value[index]
  trail.value = trail.value.slice(0, index)
  navigate(key)
}
function follow(key?: string) {
  if (!key || key === focusKey.value) return
  const earlier = trail.value.indexOf(key)
  if (earlier >= 0) return returnTo(earlier)
  if (focusKey.value) trail.value.push(focusKey.value)
  navigate(key)
}
watch([focusKey, checkContext, expanded, tracing], () => { checking.value = false })
watch(() => props.startKey, key => { expanded.value = false; trail.value = []; localKey.value = key })
watch(focusKey, async key => {
  const previous = key ? trail.value.indexOf(key) : -1
  if (previous >= 0) trail.value = trail.value.slice(0, previous)
  if (!key) trail.value = []
  group.value = 'All'
  limits.value = { incoming: 5, outgoing: 5 }
  await nextTick()
  focusCard.value?.focus({ preventScroll: true })
  if (focusCard.value && focusCard.value.getBoundingClientRect().top < 60) focusCard.value.scrollIntoView({ block: 'center' })
})
</script>

<style scoped src="./explorer.css"></style>
