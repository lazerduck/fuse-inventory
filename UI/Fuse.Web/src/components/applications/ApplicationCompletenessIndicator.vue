<template>
  <q-btn aria-label="Application documentation completeness"
    flat
    dense
    round
    :icon="indicator.icon"
    :color="indicator.color"
  >
    <q-tooltip>{{ indicator.label }}</q-tooltip>
    <q-menu anchor="bottom right" self="top right">
      <q-card class="completeness-details-card">
        <q-card-section class="row items-center q-gutter-sm q-pb-sm">
          <q-icon :name="indicator.icon" :color="indicator.color" size="20px" />
          <div>
            <div class="text-subtitle2">{{ app.name ?? 'Application' }}</div>
            <div class="text-caption text-grey-7">{{ indicator.summary }}</div>
          </div>
        </q-card-section>

        <q-separator />

        <q-card-section class="q-pt-sm">
          <div v-if="requiredItems.length" class="q-mb-sm">
            <div class="text-caption text-negative text-weight-medium">Required fields</div>
            <q-list dense>
              <q-item v-for="item in requiredItems" :key="item">
                <q-item-section avatar>
                  <q-icon name="error" color="negative" size="18px" />
                </q-item-section>
                <q-item-section>{{ item }}</q-item-section>
              </q-item>
            </q-list>
          </div>

          <div v-if="recommendedItems.length" class="q-mb-sm">
            <div class="text-caption text-orange-9 text-weight-medium">Recommended fields</div>
            <q-list dense>
              <q-item v-for="item in recommendedItems" :key="item">
                <q-item-section avatar>
                  <q-icon name="warning" color="orange" size="18px" />
                </q-item-section>
                <q-item-section>{{ item }}</q-item-section>
              </q-item>
            </q-list>
          </div>

          <div v-if="instanceIssues.length">
            <div class="text-caption text-weight-medium q-mb-xs">Instance completeness</div>
            <q-list dense bordered separator class="rounded-borders">
              <q-expansion-item
                v-for="instanceIssue in instanceIssues"
                :key="instanceIssue.instanceId"
                dense
                expand-separator
                :label="`Instance ${formatShortId(instanceIssue.instanceId)}`"
              >
                <q-list dense>
                  <q-item v-for="issue in instanceIssue.required" :key="issue">
                    <q-item-section avatar>
                      <q-icon name="error_outline" color="negative" size="18px" />
                    </q-item-section>
                    <q-item-section>{{ issue }}</q-item-section>
                  </q-item>
                  <q-item v-for="issue in instanceIssue.recommended" :key="issue">
                    <q-item-section avatar><q-icon name="warning" color="orange" size="18px" /></q-item-section>
                    <q-item-section>{{ issue }}</q-item-section>
                  </q-item>
                </q-list>
              </q-expansion-item>
            </q-list>
          </div>

          <div
            v-if="!requiredItems.length && !recommendedItems.length && !instanceIssues.length"
            class="text-positive text-caption"
          >
            Completeness checks passed.
          </div>
        </q-card-section>
      </q-card>
    </q-menu>
  </q-btn>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import type { Application, ApplicationHealth } from 'api/client'
import { documentationIssues } from '../../utils/documentationIssues'

interface Props {
  app: Application
  completeness?: ApplicationHealth
}

const props = defineProps<Props>()
const issues = computed(() => documentationIssues(props.completeness))
const requiredItems = computed(() => props.app.id ? issues.value.application.required : ['Application ID is missing'])
const recommendedItems = computed(() => issues.value.application.recommended)
const instanceIssues = computed(() => issues.value.instances)

const indicator = computed(() => {
  const totalRequired = requiredItems.value.length + instanceIssues.value.reduce((sum, item) => sum + item.required.length, 0)
  const totalRecommended = recommendedItems.value.length + instanceIssues.value.reduce((sum, item) => sum + item.recommended.length, 0)

  if (totalRequired > 0) {
    return {
      icon: 'error',
      color: 'negative',
      label: 'Incomplete',
      summary: `${totalRequired} required item${totalRequired === 1 ? '' : 's'} need attention.`
    }
  }

  if (totalRecommended > 0) {
    return {
      icon: 'warning',
      color: 'orange',
      label: 'Needs details',
      summary: `${totalRecommended} recommended field${totalRecommended === 1 ? '' : 's'} missing.`
    }
  }

  return {
    icon: 'check_circle',
    color: 'positive',
    label: 'Complete',
    summary: 'Core completeness checks passed.'
  }
})

function formatShortId(id?: string): string {
  if (!id) return 'Unknown'
  return id.length > 8 ? `${id.slice(0, 8)}...` : id
}

</script>

<style scoped>
.completeness-details-card {
  min-width: 360px;
  max-width: 460px;
}
</style>
