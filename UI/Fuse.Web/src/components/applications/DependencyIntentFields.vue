<template>
  <div class="intent-fields" :class="{ compact }">
    <q-select :model-value="value.interaction" :options="interactionsFor(kind)" outlined dense emit-value map-options
      label="Interaction" aria-label="Interaction" :disable="disable"
      @update:model-value="interaction => update({ interaction, subscription: undefined })" />
    <q-select v-if="kind === TargetKind.MessageBroker" :model-value="value.channelId" :options="channels"
      outlined dense emit-value map-options clearable label="Queue or topic" aria-label="Queue or topic"
      :disable="disable || !broker" :display-value="value.channelId ? channels.find(c => c.value === value.channelId)?.label ?? 'Channel unavailable' : 'Whole broker'"
      @update:model-value="id => update({ channelId: id ?? undefined, subscription: undefined })">
      <template #no-option><q-item><q-item-section>No channels documented on this broker</q-item-section></q-item></template>
    </q-select>
    <q-select v-if="value.interaction === DependencyInteraction.Consumes && subscriptions.length"
      :model-value="value.subscription" :options="subscriptions" outlined dense clearable
      label="Subscription (optional)" aria-label="Subscription (optional)" :disable="disable"
      @update:model-value="name => update({ subscription: name ?? undefined })" />
    <q-input :model-value="value.purpose" label="Purpose (optional)" aria-label="Purpose (optional)" outlined dense maxlength="240"
      :disable="disable" placeholder="e.g. Sends order confirmations" @update:model-value="v => update({ purpose: String(v ?? '') || undefined })" />
  </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { DependencyInteraction, TargetKind, type IMessageBroker } from 'api/client'
import { interactionsFor, type DependencyIntent } from '../../utils/dependencyIntent'

const props = defineProps<{ kind: TargetKind; broker?: IMessageBroker; compact?: boolean; disable?: boolean }>()
const value = defineModel<DependencyIntent>({ required: true })
const channels = computed(() => [
  ...(props.broker?.queues ?? []).map(q => ({ label: 'Queue · ' + q.name, value: q.id })),
  ...(props.broker?.topics ?? []).map(t => ({ label: 'Topic · ' + t.name, value: t.id }))
].filter(c => !!c.value))
const subscriptions = computed(() => props.broker?.topics?.find(t => t.id === value.value.channelId)?.subscribers ?? [])
function update(fields: Partial<DependencyIntent>) {
  value.value = { ...value.value, ...fields }
}
</script>

<style scoped>
.intent-fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); gap: 12px; }
.intent-fields > * { min-width: 0; }
.intent-fields.compact { grid-template-columns: minmax(0, 1fr); gap: 8px; margin-block: 8px; min-width: 230px; max-width: 290px; }
</style>
