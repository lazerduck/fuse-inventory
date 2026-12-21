<template>
  <template v-for="severity in severities" :key="severity">
    <div v-if="group[severity].length" class="field-group" :class="{ compact }">
      <span class="severity">
        <q-icon :name="severity === 'required' ? 'error_outline' : 'info_outline'"
          :color="severity === 'required' ? 'negative' : 'primary'" />
        {{ severity === 'required' ? 'Required' : 'Recommended' }}
      </span>
      <div class="fields">
        <button v-for="field in group[severity]" :key="field" type="button" class="field-link"
          @click="emit('open', field)">{{ fieldLabel(field) }}<span class="visually-hidden"> is not set</span></button>
      </div>
    </div>
  </template>
</template>

<script setup lang="ts">
import { fieldLabel, type IssueGroup } from '../../utils/documentationIssues'

defineProps<{ group: IssueGroup; compact?: boolean }>()
const emit = defineEmits<{ open: [field: string] }>()
const severities = ['required', 'recommended'] as const
</script>

<style scoped>
.visually-hidden { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
.field-group { display: flex; gap: 4px 12px; align-items: baseline; }
.field-group + .field-group { margin-top: 4px; }
.severity { color: var(--fuse-text-muted); min-width: 120px; white-space: nowrap; }
.severity .q-icon { font-size: 16px; }
.fields { display: flex; flex-wrap: wrap; gap: 4px 12px; }
.field-link { border: 0; background: transparent; color: var(--q-primary); padding: 3px 0; cursor: pointer; font: inherit; }
.field-link:hover, .field-link:focus-visible { text-decoration: underline; }
.compact { flex-direction: column; }
@media (max-width: 1150px) {
  .field-group { flex-direction: column; }
}
</style>
