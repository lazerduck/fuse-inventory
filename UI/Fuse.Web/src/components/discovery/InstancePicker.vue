<template>
  <q-select v-model="value" :options="filtered" :label="label" :aria-label="label" outlined map-options emit-value
    :clearable="!readonly" :readonly="readonly" use-input fill-input hide-selected input-debounce="0" @filter="filter">
    <template #no-option><q-item><q-item-section>No matching instances</q-item-section></q-item></template>
  </q-select>
</template>
<script setup lang="ts">
import { computed, ref } from 'vue'
import { matchesSearch, searchTerms } from '../../utils/inventorySearch'

const props = withDefaults(defineProps<{
  options: { value: string; label: string }[]
  label?: string
  readonly?: boolean
}>(), { label: 'Application instance' })
const value = defineModel<string>()
const query = ref('')
const filtered = computed(() => {
  const terms = searchTerms(query.value)
  return props.options.filter(item => matchesSearch(terms, [item.label]))
})
function filter(text: string, update: (fn: () => void) => void) { update(() => { query.value = text }) }
</script>
