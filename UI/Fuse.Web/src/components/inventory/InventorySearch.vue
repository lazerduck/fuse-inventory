<template>
  <q-input :model-value="model" dense outlined clearable :placeholder="placeholder" :aria-label="label"
    class="inventory-search" @update:model-value="model = String($event ?? '')" @keydown.esc.stop="model = ''">
    <template #prepend><q-icon name="search" /></template>
  </q-input>
</template>

<script setup lang="ts">
const model = defineModel<string>({ required: true })
withDefaults(defineProps<{ label: string; placeholder?: string }>(), { placeholder: 'Search...' })
</script>

<style scoped>
.inventory-search { width: min(100%, 320px); }
</style>
