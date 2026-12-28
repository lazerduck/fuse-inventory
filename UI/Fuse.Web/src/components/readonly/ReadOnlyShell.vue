<template>
  <div class="readonly-shell" :class="{ 'stacked-shell': layout === 'stacked' }">
    <header class="shell-header">
      <div class="header-content">
        <div class="header-heading">
          <nav v-if="resourceLabel" class="shell-breadcrumb" aria-label="Breadcrumb">
            <ol>
              <li><router-link :to="cataloguePath">Documentation</router-link></li>
              <li v-for="parent in parentLinks" :key="parent.path">
                <q-icon name="chevron_right" aria-hidden="true" />
                <router-link :to="{ path: parent.path, query: { from: cataloguePath } }">{{ parent.label }}</router-link>
              </li>
              <li aria-current="page">
                <q-icon name="chevron_right" aria-hidden="true" />
                <span>{{ resourceLabel }}</span>
              </li>
            </ol>
          </nav>
          <div v-else class="shell-eyebrow">Documentation</div>
          <h1 class="shell-title">{{ title }}</h1>
          <p v-if="description" class="shell-description">{{ description }}</p>
        </div>
        <nav class="header-actions" aria-label="Documentation navigation">
          <q-btn flat no-caps icon="arrow_back" :label="fromApplications ? 'Back to applications' : 'Back to catalogue'"
            :to="fromApplications ? { name: 'applications' } : cataloguePath" />
          <q-btn v-if="graphNodeId" outline no-caps color="primary" icon="account_tree" label="View in graph" :to="{ name: 'graph', query: { node: graphNodeId } }" />
        </nav>
      </div>
    </header>

    <div v-if="relationshipKey" class="shell-relationships">
      <RelationshipExplorer :start-key="relationshipKey" />
    </div>
    <div class="shell-columns" :class="columnLayout">
      <!-- Details come first for keyboard users and on narrow screens. -->
      <main class="column-center" aria-label="Resource details">
        <div class="center-content"><slot /></div>
      </main>
      <aside v-if="higher.length" class="context-column column-left" aria-label="Resource context">
        <ReadOnlyContextList :items="higher" title="Context" header-icon="layers" empty-message="No additional context recorded." />
      </aside>
      <aside v-if="lower.length" class="context-column column-right" aria-label="Related resources">
        <ReadOnlyContextList :items="lower" title="Related resources" header-icon="hub" empty-message="No related resources recorded." />
      </aside>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import RelationshipExplorer from '../relationships/RelationshipExplorer.vue'
import ReadOnlyContextList from './ReadOnlyContextList.vue'
import type { HigherItem, LowerItem } from '../../types/readonly'
import { validateDocumentationOrigin } from '../../utils/documentationNavigation'
import { useFuseStore } from '../../stores/FuseStore'

const props = withDefaults(defineProps<{
  higher?: HigherItem[]
  lower?: LowerItem[]
  title: string
  description?: string
  resourceLabel?: string
  relationshipKey?: string
  parentLinks?: { path: string; label: string }[]
  layout?: 'standard' | 'stacked'
}>(), {
  higher: () => [], lower: () => [], parentLinks: () => [], layout: 'standard'
})
const columnLayout = computed(() => {
  if (props.higher.length && props.lower.length) return 'both-rails'
  if (props.higher.length) return 'context-only'
  if (props.lower.length) return 'related-only'
  return 'details-only'
})
const route = useRoute()
const fromApplications = computed(() => route.name === 'viewApp' && window.history.state?.fromApplications === true)
const store = useFuseStore()
const cataloguePath = computed(() => validateDocumentationOrigin(route.query.from) ?? '/view')
const graphNodeId = computed(() => {
  if (!store.hasPermission('application:read')) return null
  const prefixes: Record<string, string> = { viewInstance: 'appi', viewDatastore: 'ds', viewExternal: 'ext', viewMessageBroker: 'mb' }
  const prefix = prefixes[String(route.name)]
  const id = route.params.id
  return prefix && typeof id === 'string' && id ? `${prefix}-${id}` : null
})
</script>

<style scoped>
.readonly-shell { min-height: calc(100dvh - 64px); color: var(--fuse-text); }
.shell-header { background: var(--fuse-panel-bg); border-bottom: 1px solid var(--fuse-panel-border); }
.header-content { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 1rem; max-width: 1600px; margin: 0 auto; padding: 1.5rem clamp(1rem, 2vw, 2rem); }
.header-heading { min-width: 0; flex: 1 1 260px; }
.shell-eyebrow { color: var(--fuse-text-muted); font-size: 0.75rem; font-weight: 600; letter-spacing: 0.08em; text-transform: uppercase; margin-bottom: 0.35rem; }
.shell-breadcrumb ol { list-style: none; display: flex; flex-wrap: wrap; gap: 0.25rem; margin: 0 0 0.4rem; padding: 0; font-size: 0.85rem; }
.shell-breadcrumb li { display: inline-flex; align-items: baseline; gap: 0.25rem; min-width: 0; color: var(--fuse-text-muted); overflow-wrap: anywhere; }
.shell-breadcrumb .q-icon { align-self: center; }
.shell-breadcrumb a { color: var(--q-primary); text-decoration: underline; text-underline-offset: 2px; }
.shell-title { margin: 0; font-size: clamp(1.3rem, 2vw, 1.8rem); line-height: 1.3; font-weight: 650; overflow-wrap: anywhere; }
.shell-description { margin: 0.5rem 0 0; max-width: 70ch; color: var(--fuse-text-muted); overflow-wrap: anywhere; }
.header-actions { display: flex; align-items: center; flex-wrap: wrap; gap: 0.5rem; }
.shell-relationships { max-width: 1600px; margin: 0 auto; padding: 1rem clamp(1rem, 2vw, 2rem) 0; }
.stacked-shell .shell-relationships { max-width: 1250px; }
.shell-relationships + .shell-columns { padding-top: 1rem; }
.shell-columns { display: grid; grid-template-columns: minmax(180px, 230px) minmax(0, 1fr) minmax(200px, 270px); grid-template-areas: 'context details related'; align-items: start; gap: 1.25rem; width: 100%; max-width: 1600px; margin: 0 auto; padding: 1.5rem clamp(1rem, 2vw, 2rem); }
.column-center { grid-area: details; min-width: 0; background: var(--fuse-card-bg); border: 1px solid var(--fuse-panel-border); border-radius: 6px; }
.center-content { padding: clamp(1rem, 2vw, 1.75rem); overflow-wrap: anywhere; }
.context-column { min-width: 0; position: sticky; top: 5.25rem; max-height: calc(100dvh - 8rem); overflow-y: auto; border: 1px solid var(--fuse-panel-border); border-radius: 6px; background: var(--fuse-card-bg); }
.column-left { grid-area: context; }
.column-right { grid-area: related; }
/* Opt-in: instance documentation prioritises the work area over cross-links. */
.stacked-shell .header-content,
.stacked-shell .shell-columns { max-width: 1250px; }
.stacked-shell .shell-columns {
  grid-template-columns: repeat(2, minmax(0, 1fr));
  grid-template-areas: 'details details' 'context related';
}
.stacked-shell .context-column { position: static; max-height: none; }
@media (min-width: 1101px) {
  .shell-columns.context-only { grid-template-columns: minmax(180px, 230px) minmax(0, 1fr); grid-template-areas: 'context details'; }
  .shell-columns.related-only { grid-template-columns: minmax(0, 1fr) minmax(200px, 270px); grid-template-areas: 'details related'; }
  .stacked-shell .shell-columns.context-only { grid-template-columns: minmax(0, 1fr); grid-template-areas: 'details' 'context'; }
  .stacked-shell .shell-columns.related-only { grid-template-columns: minmax(0, 1fr); grid-template-areas: 'details' 'related'; }
}
@media (max-width: 1100px) {
  .shell-columns { grid-template-columns: repeat(2, minmax(0, 1fr)); grid-template-areas: 'details details' 'context related'; }
  .context-column { position: static; max-height: 440px; }
}
@media (max-width: 760px) {
  .header-content { padding: 1.15rem 1rem; }
  .header-actions { width: 100%; }
  .shell-columns, .stacked-shell .shell-columns { grid-template-columns: minmax(0, 1fr); grid-template-areas: 'details' 'context' 'related'; gap: 1rem; padding: 1rem; }
  .context-column { position: static; max-height: 380px; }
}
/* Single-rail and empty pages should not reserve space for an empty card. */
.shell-columns.details-only { grid-template-columns: minmax(0, 1fr); grid-template-areas: 'details'; }
@media (max-width: 1100px) {
  .shell-columns.context-only { grid-template-columns: minmax(0, 1fr); grid-template-areas: 'details' 'context'; }
  .shell-columns.related-only { grid-template-columns: minmax(0, 1fr); grid-template-areas: 'details' 'related'; }
}
</style>
