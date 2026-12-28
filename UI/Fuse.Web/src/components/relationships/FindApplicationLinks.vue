<template>
  <section ref="panel" class="find-links" aria-label="Find application links" tabindex="-1">
    <div class="tools">
      <div class="scope">
        <q-icon name="radar" size="22px" color="primary" />
        <div>
          <strong>{{ progress ? 'Checking links for' : 'Link check for' }} {{ scope.focus.name }}</strong>
          <div role="status">{{ status }}</div>
        </div>
      </div>
      <div class="controls">
        <q-btn v-if="progress" no-caps flat dense color="primary" icon="stop" label="Cancel" @click="cancel" />
        <q-btn v-else no-caps flat dense color="primary" icon="refresh" label="Check again" @click="check()" />
        <q-btn flat dense round aria-label="Close link check" icon="close" @click="emit('close')" />
      </div>
    </div>
    <q-linear-progress v-if="progress" indeterminate />
    <div v-for="warning in warnings" :key="warning" class="notice" role="status">
      <q-icon name="info_outline" size="16px" /> {{ warning }}
    </div>
    <ApplicationLinks :scope="scope" :resources="resources" :rows="rows" :results="results"
      :busy="!!progress" @imported="check" @explore="emit('close')" />
    <p v-if="!progress && !results.some(r => r.report?.applicationLinks)" class="notice">
      No client evidence was available for this record. Existing relationships are unchanged.
    </p>
  </section>
</template>
<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import type { RelationshipResource, ReviewSource } from 'api/client'
import { useInspections } from '../../composables/useConnectionDiscovery'
import type { LinkScope } from '../../utils/linkScope'
import ApplicationLinks from '../discovery/ApplicationLinks.vue'

const props = defineProps<{ scope: LinkScope, resources?: RelationshipResource[] }>()
const emit = defineEmits<{ close: [] }>()
const { results, rows, progress, cancelled, inspect, cancel } = useInspections()
const panel = ref<HTMLElement>()
const check = (source?: ReviewSource) => inspect(source ? [source] : props.scope.sources, !!source)
const status = computed(() => {
  if (progress.value) return progress.value
  const n = results.value.length
  return (cancelled.value ? 'Check cancelled · ' : '') + n + (n === 1 ? ' connection checked' : ' connections checked')
    + ' · Only confirmed changes update inventory.'
})
const warnings = computed(() => results.value.flatMap(({ source, report, error }) => {
  if (error) return [source.name + ' · ' + error]
  if (report?.coverage === 'limited') return [source.name + ' · Some items may be hidden.']
  if (report?.coverage === 'denied') return [source.name + ' · Access denied.']
  if (report?.coverage !== 'complete') return [source.name + ' · Connection unavailable.']
  return []
}))
onMounted(() => {
  panel.value?.focus({ preventScroll: true })
  panel.value?.scrollIntoView({ block: 'nearest' })
  void check()
})
</script>
<style scoped>
.find-links { padding: .9rem clamp(.65rem, 2cqw, 1.4rem) 1.15rem; display: grid; gap: .75rem; background: var(--fuse-page-bg); border-top: 1px solid var(--fuse-panel-border); scroll-margin: 88px; }
.find-links:focus-visible { outline: 2px solid var(--q-primary); outline-offset: -2px; }
.tools, .scope, .controls { display: flex; align-items: center; flex-wrap: wrap; gap: .65rem; }
.scope { flex-wrap: nowrap; }
.tools { justify-content: space-between; }
.controls { margin-left: auto; }
.scope strong { display: block; font-size: .95rem; }
.scope [role=status], .notice { font-size: .82rem; color: var(--fuse-text-muted); margin: 0; }
</style>
