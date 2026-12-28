<template>
  <q-select :model-value="selected?.key" :options="options" outlined dense use-input hide-selected fill-input
    map-options emit-value clearable :label="label" :aria-label="label" input-debounce="0"
    :display-value="selected ? displayName(selected) : ''" @filter="filterOptions" @update:model-value="v => emit('pick', v ?? undefined)">
    <template #prepend><q-icon name="search" /></template>
    <template #option="scope">
      <q-item v-bind="scope.itemProps">
        <q-item-section avatar><q-icon :name="scope.opt.icon" /></q-item-section>
        <q-item-section><q-item-label>{{ scope.opt.label }}</q-item-label><q-item-label caption>{{ scope.opt.type }}</q-item-label></q-item-section>
      </q-item>
    </template>
    <template #no-option><q-item><q-item-section>No matching resources</q-item-section></q-item></template>
  </q-select>
</template>
<script setup lang="ts">
import { computed, ref } from 'vue'
import type { RelationshipResource } from 'api/client'
import { matchesSearch, searchTerms } from '../../utils/inventorySearch'
import { resourceStyle, type RelationshipIndex } from '../../utils/relationships'

const props = defineProps<{ index: RelationshipIndex; label: string; selected?: RelationshipResource; exclude?: string }>()
const emit = defineEmits<{ pick: [key?: string] }>()
const filter = ref('')
const displayName = (node: RelationshipResource) => [node.name, props.index.context(node)].filter(Boolean).join(' · ')
const options = computed(() => {
  const terms = searchTerms(filter.value)
  return [...props.index.nodes.values()].filter(n => n.kind && n.key && n.key !== props.exclude &&
    matchesSearch(terms, [displayName(n), resourceStyle[n.kind][0], n.owner]))
    .map(n => ({ value: n.key, label: displayName(n), icon: resourceStyle[n.kind!][1], type: resourceStyle[n.kind!][0] }))
    .sort((a, b) => a.label.localeCompare(b.label))
})
function filterOptions(value: string, update: (f: () => void) => void) { update(() => { filter.value = value }) }
</script>
