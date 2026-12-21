<template>
  <q-btn flat dense no-caps align="left" class="completeness" aria-haspopup="dialog" :data-application-warning="app.id"
    :aria-label="'Application documentation completeness for ' + app.name + ', ' + summary">
    <q-icon :name="icon" :color="color" size="17px" />
    <span>{{ summary }}</span>
    <q-menu auto-close anchor="bottom left" self="top left">
      <q-card class="completeness-details-card" role="dialog" :aria-label="'Documentation for ' + app.name">
        <q-card-section>
          <div class="text-subtitle2">{{ app.name ?? 'Application' }}</div>
          <div class="fuse-text-muted">{{ summary }}</div>
        </q-card-section>
        <template v-for="(group, index) in groups" :key="group.instanceId ?? 'app'">
          <q-separator />
          <q-card-section>
            <div class="text-weight-medium" :title="group.instanceId">
              {{ group.instanceId ? names.get(group.instanceId) ?? 'Instance ' + group.instanceId.slice(0, 8) : 'Application' }}
            </div>
            <GapFields :group="group" compact @open="open(index, $event)" />
          </q-card-section>
        </template>
      </q-card>
    </q-menu>
  </q-btn>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import GapFields from './GapFields.vue'
import { gapEditor } from '../../composables/useGapWorklist'
import type { Application, ApplicationHealth } from 'api/client'
import { deploymentLabels, documentationIssues, documentationSummary } from '../../utils/documentationIssues'

const props = defineProps<{
  app: Application
  completeness?: ApplicationHealth
  environments: Record<string, string>
  platforms: Record<string, string>
}>()
const router = useRouter()
function open(index: number, field: string) {
  if (!props.app.id) return
  const applicationId = props.app.id
  const queue = groups.value.map((group, i) => {
    const fields = [...group.required, ...group.recommended]
    return { applicationId, instanceId: group.instanceId,
      fields: i === index ? [field, ...fields.filter(key => key !== field)] : fields }
  })
  void router.push(gapEditor(queue, index, 'applications'))
}
const names = computed(() => deploymentLabels(props.app.instances, props.environments, props.platforms))
const groups = computed(() => {
  const { application, instances } = documentationIssues(props.completeness)
  return [application, ...instances].filter(group => group.required.length || group.recommended.length)
})
const summary = computed(() => documentationSummary(props.completeness))
const required = computed(() => groups.value.some(group => group.required.length))
const icon = computed(() => !props.completeness ? 'help_outline' : required.value ? 'error_outline' :
  groups.value.length ? 'info_outline' : 'check_circle')
const color = computed(() => !props.completeness ? 'grey' : required.value ? 'negative' :
  groups.value.length ? 'primary' : 'positive')
</script>

<style scoped>
.completeness { text-align: left; font-size: 13px; line-height: 1.45; }
.completeness :deep(.q-btn__content) { flex-wrap: nowrap; gap: 6px; }
.completeness-details-card { width: min(390px, 90vw); overflow-wrap: anywhere; }
.completeness-details-card .q-card__section { padding: 12px 16px; }
</style>
