<template>
  <q-banner v-if="failed.length" dense role="alert" class="q-mb-sm">
    Some labels could not be loaded. Search results may be incomplete.
    <q-btn flat dense no-caps color="primary" label="Retry" @click="retry" />
  </q-banner>
</template>

<script setup lang="ts">
import { computed, type Ref } from 'vue'

interface Lookup {
  isEnabled: Ref<boolean>
  isError: Ref<boolean>
  refetch: () => Promise<unknown>
}

const props = defineProps<{ queries: Lookup[] }>()
const failed = computed(() => props.queries.filter(q => q.isEnabled.value && q.isError.value))
function retry() {
  for (const query of failed.value) void query.refetch()
}
</script>
