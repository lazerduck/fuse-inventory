<template>
  <div v-if="!failed" class="q-pa-sm fuse-text-muted" role="status">
    <template v-if="loading">Loading {{ noun }}…</template>
    <template v-else-if="query.trim() || filtered">
      <span>No {{ noun }} match your {{ filtered ? 'filters' : 'search' }}.</span>
      <q-btn flat no-caps color="primary" :label="filtered ? 'Clear filters' : 'Clear search'" @click="$emit('clear')" />
    </template>
    <slot v-else />
  </div>
</template>

<script setup lang="ts">
defineProps<{ noun: string; query: string; loading?: boolean; failed?: boolean; filtered?: boolean }>()
defineEmits<{ clear: [] }>()
</script>
