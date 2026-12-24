<template>
  <q-select
    outlined use-input :multiple="!single" :use-chips="!single"
    :model-value="single ? selected[0] ?? null : selected"
    :label="single ? 'Target' : 'Targets'" option-value="id"
    :options="filtered" input-debounce="0"
    @filter="filter" @update:model-value="value => selected = single ? [value] : value"
  >
    <template #prepend><q-icon name="search" /></template>
    <template #option="scope">
      <q-item v-bind="scope.itemProps">
        <q-item-section>
          <q-item-label>{{ scope.opt.label }}</q-item-label>
          <q-item-label caption>{{ scope.opt.description }}</q-item-label>
        </q-item-section>
        <q-item-section v-if="scope.selected" side><q-icon name="check" color="primary" /></q-item-section>
      </q-item>
    </template>
    <template #no-option><q-item><q-item-section>No matching targets</q-item-section></q-item></template>
  </q-select>
</template>

<script setup lang="ts">
import { matchesSearch, searchTerms } from '../../utils/inventorySearch'
import { computed, ref } from 'vue'
import type { AccountTarget } from '../../composables/useAccountTargets'

const props = defineProps<{ targets: AccountTarget[], single?: boolean }>()
const selected = defineModel<AccountTarget[]>({ required: true })
const search = ref('')
const filtered = computed(() => {
  const terms = searchTerms(search.value)
  return props.targets.filter(t => matchesSearch(terms, [t.label, t.description]))
})
function filter(value: string, update: (apply: () => void) => void) {
  update(() => { search.value = value })
}
</script>
