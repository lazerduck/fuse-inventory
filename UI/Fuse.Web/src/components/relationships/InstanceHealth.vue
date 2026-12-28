<template>
  <router-link v-if="result" :to="{ name: 'healthOverview' }" class="health" :class="result.state">
    <q-icon name="monitor_heart" size="17px" />
    {{ result.state }}<span v-if="result.checkedAt"> · {{ result.checkedAt.toLocaleString([], { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' }) }}</span>
    <q-tooltip>Service health · {{ result.checkedAt?.toLocaleString() }}</q-tooltip>
  </router-link>
</template>
<script setup lang="ts">
import { computed } from 'vue'
import { useHealthMonitoring } from '../../composables/useHealthMonitoring'

const props = defineProps<{ instanceId: string }>()
const { current } = useHealthMonitoring()
const result = computed(() => current.value?.results?.find(r => r.instanceId === props.instanceId))
</script>
<style scoped>
.health { display: inline-flex; align-items: center; gap: .25rem; font-weight: 550; font-size: .81rem; color: var(--fuse-text-muted); text-decoration: none; }
.health:hover { text-decoration: underline; }
.Healthy { color: color-mix(in srgb, var(--q-positive) 60%, var(--fuse-text)); }
.Unhealthy { color: var(--q-negative); }
</style>
