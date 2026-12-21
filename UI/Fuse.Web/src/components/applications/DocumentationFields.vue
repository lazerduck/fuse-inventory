<template>
  <div ref="panel" class="gap-panel">
    <span class="text-weight-medium">Documentation check</span>
    <q-btn v-for="field in fields" :key="field" flat dense no-caps color="primary"
      :label="fieldLabel(field)" :icon="filled(field) ? 'check' : undefined"
      :aria-label="fieldLabel(field) + (filled(field) ? ', filled in' : '')" :disable="unavailable(field)" @click="focus(field)" />
    <span v-if="fields.includes('platformId') && !platformAvailable" class="fuse-text-muted">
      No platforms available to select.
    </span>
  </div>
</template>

<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { fieldLabel } from '../../utils/documentationIssues'

const props = defineProps<{ fields: string[]; values: Record<string, unknown>; platformAvailable?: boolean }>()
const panel = ref<HTMLElement>()
const filled = (field: string) => !!String(props.values[field] ?? '').trim()
const unavailable = (field: string) => field === 'platformId' && !props.platformAvailable

function focus(field: string) {
  const inputs = panel.value?.closest('form')?.querySelectorAll<HTMLElement>('[data-doc-field]')
  const element = Array.from(inputs ?? []).find(el => el.dataset.docField === field)
  const control = element?.querySelector<HTMLElement>('input, textarea, [role="combobox"]') ?? element
  control?.focus()
}

onMounted(() => {
  const field = props.fields.find(key => !unavailable(key))
  if (field) focus(field)
})
</script>

<style scoped>
.gap-panel { display: flex; gap: 4px 12px; flex-wrap: wrap; align-items: center; padding: 8px 16px; background: var(--fuse-accent-soft); }
</style>
