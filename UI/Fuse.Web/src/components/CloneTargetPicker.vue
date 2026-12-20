<template>
  <div v-if="loading" class="row items-center justify-center q-pa-md" role="status">
    <q-spinner color="primary" size="2em" />
    <span class="q-ml-sm">Loading environments…</span>
  </div>
  <q-banner v-else-if="failed" role="alert">
    Could not load the available environments.
    <template #action>
      <q-btn flat label="Retry" color="primary" @click="load" />
    </template>
  </q-banner>
  <p v-else-if="!targets.length" class="q-ma-none">No other environments found for this {{ kind }}.</p>
  <q-list v-else bordered separator class="rounded-borders">
    <q-item v-for="target in targets" :key="target.id" tag="label">
      <q-item-section side>
        <q-checkbox v-model="selected" :val="target" :aria-label="target.environmentName || target.label" :disable="disabled" />
      </q-item-section>
      <q-item-section>
        <q-item-label>{{ target.label }}</q-item-label>
        <q-item-label v-if="target.environmentName && !target.label?.includes(target.environmentName)" caption>
          {{ target.environmentName }}
        </q-item-label>
      </q-item-section>
    </q-item>
  </q-list>
</template>

<script setup lang="ts">
import { ref, watch } from 'vue'
import type { CloneTarget } from 'api/client'
import { useFuseClient } from '../composables/useFuseClient'

const selected = defineModel<CloneTarget[]>({ required: true })
const props = defineProps<{ kind: 'account' | 'identity'; id: string; disabled?: boolean }>()
const client = useFuseClient()
const targets = ref<CloneTarget[]>([])
const loading = ref(false)
const failed = ref(false)
let request: AbortController | undefined

watch([() => props.id, () => props.kind], (_, __, onCleanup) => {
  void load()
  onCleanup(() => request?.abort())
}, { immediate: true })

async function load() {
  request?.abort()
  request = new AbortController()
  const { signal } = request
  selected.value = []
  targets.value = []
  failed.value = false
  loading.value = true
  try {
    const result = props.kind === 'account'
      ? await client.accountCloneTargets(props.id, signal)
      : await client.identityCloneTargets(props.id, signal)
    if (!signal.aborted) targets.value = result
  } catch {
    if (!signal.aborted) failed.value = true
  } finally {
    if (!signal.aborted) loading.value = false
  }
}
</script>
