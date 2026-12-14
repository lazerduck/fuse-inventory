<template>
  <q-dialog v-model="open" persistent>
    <q-card class="clone-card">
      <q-card-section class="row items-center no-wrap">
        <h2 class="col text-h6 q-my-none">Clone across environments</h2>
        <q-btn aria-label="Close dialog" flat round dense icon="close" :disable="saving" @click="open = false" />
      </q-card-section>
      <q-separator />
      <q-card-section>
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
        <p v-else-if="!targets.length" class="q-ma-none">
          No other environments found for this {{ kind }}.
        </p>
        <template v-else>
          <p class="q-mb-sm text-body2">Select the environments to clone this {{ kind }} into.</p>
          <q-list>
            <q-item v-for="target in targets" :key="target.id" tag="label" dense>
              <q-item-section side>
                <q-checkbox v-model="selected" :val="target.id" :aria-label="target.environmentName || target.label" :disable="saving" />
              </q-item-section>
              <q-item-section>
                <q-item-label>{{ target.label }}</q-item-label>
                <q-item-label caption>{{ target.environmentName }}</q-item-label>
              </q-item-section>
            </q-item>
          </q-list>
        </template>
      </q-card-section>
      <q-separator />
      <q-card-actions align="right">
        <q-btn flat label="Cancel" :disable="saving" @click="open = false" />
        <q-btn color="primary" label="Clone" :loading="saving" :disable="!selected.length || loading || failed"
          @click="emit('clone', [...selected])" />
      </q-card-actions>
    </q-card>
  </q-dialog>
</template>

<script setup lang="ts">
import { ref, watch } from 'vue'
import { type CloneTarget } from 'api/client'
import { useFuseClient } from '../composables/useFuseClient'

const open = defineModel<boolean>({ required: true })
const props = defineProps<{ kind: 'account' | 'identity'; id: string; saving: boolean }>()
const emit = defineEmits<{ clone: [targetIds: string[]] }>()
const client = useFuseClient()
const selected = ref<string[]>([])
const targets = ref<CloneTarget[]>([])
const loading = ref(false)
const failed = ref(false)
let request: AbortController | undefined

watch([open, () => props.id, () => props.kind], ([visible], _, onCleanup) => {
  if (!visible) return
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

<style scoped>
.clone-card { width: 480px; max-width: 100%; overflow-wrap: anywhere; }
</style>
