<template>
  <q-dialog :model-value="true" :persistent="busy" @update:model-value="v => { if (!v) emit('close') }">
    <q-card class="docker-link">
      <q-card-section class="heading">
        <h2>{{ receipt ? 'Workload linked' : preview ? 'Review hosting change' : 'Match a workload' }}</h2>
        <q-btn flat dense round icon="close" aria-label="Close" :disable="busy" @click="emit('close')" />
      </q-card-section>
      <q-linear-progress v-if="busy" indeterminate />
      <q-card-section class="content">
        <div class="workload">
          <q-icon name="view_in_ar" size="24px" color="primary" />
          <div><strong>{{ item.name }}</strong><div class="muted">{{ item.image }}</div></div>
        </div>
        <p role="alert" v-if="error" class="text-negative">{{ error }}</p>
        <p v-if="receipt" role="status">
          <q-icon color="positive" size="20px" name="check_circle" />
          {{ receipt.linked ? 'Hosting evidence saved.' : 'This workload was already linked.' }}
        </p>
        <template v-else-if="!preview">
          <div><strong>{{ hostName }}</strong><div class="muted">{{ item.reason }}</div></div>
          <q-select v-if="choices.length" v-model="instanceId" outlined map-options emit-value
            :options="choices" label="Application instance" :readonly="!!item.instanceId" :disable="busy" />
          <p v-else>No matching application instances are available. Refresh discovery or add the instance first.</p>
          <p class="muted">Preview verifies the latest report. Fuse will never move an instance from another platform here.</p>
        </template>
        <template v-else>
          <div class="route">
            <q-icon name="layers" /><span>{{ selectedLabel }}</span>
            <q-icon name="south" class="muted" /><span class="muted">Runs on</span>
            <q-icon name="dns" /><span>{{ preview.platform }}</span>
          </div>
          <p v-if="preview.node">Observed on node {{ preview.node }}. Hosting is recorded against the cluster.</p>
          <p>{{ preview.setPlatform ? 'Set the hosting platform and record this Docker association in Fuse.' :
            'Keep the current platform and attach the Docker observation as evidence.' }}</p>
          <p class="muted">This won’t modify the running container.</p>
        </template>
      </q-card-section>
      <q-separator />
      <q-card-actions align="right" class="q-pa-md">
        <q-btn flat no-caps :label="receipt ? 'Done' : 'Cancel'" :disable="busy" @click="emit('close')" />
        <q-btn v-if="receipt" no-caps unelevated color="primary" label="Explore relationships"
          :to="{ name: 'relationships', query: { focus: 'appi-' + receipt.instanceId } }" />
        <template v-else-if="preview">
          <q-btn flat no-caps label="Back" :disable="busy" @click="preview = undefined; error = ''" />
          <q-btn no-caps unelevated color="primary" label="Confirm link" :loading="busy" @click="save" />
        </template>
        <q-btn v-else no-caps unelevated color="primary" label="Preview link" :loading="busy" :disable="!selectedLabel" @click="inspect" />
      </q-card-actions>
    </q-card>
  </q-dialog>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { useQueryClient } from '@tanstack/vue-query'
import { ConfirmDockerLink, DockerSelection, type DockerHostView, type DockerCandidate, type DockerLinkPreview, type DockerReceipt } from 'api/client'
import { useFuseClient } from '../../composables/useFuseClient'
import { reviewError } from '../integrations/reviewDisplay'

const props = defineProps<{ host: DockerHostView; item: DockerCandidate; instances: { value: string; label: string }[] }>()
const emit = defineEmits<{ close: []; saved: [] }>()
const client = useFuseClient()
const cache = useQueryClient()
const hostName = computed(() => [props.host.platform, props.host.node].filter(Boolean).join(' · '))
const choices = computed(() => props.instances.filter(i => props.item.instanceId ? i.value === props.item.instanceId :
  !props.item.options?.length || props.item.options.includes(i.value)))
const instanceId = ref(props.item.instanceId)
const selectedLabel = computed(() => choices.value.find(i => i.value === instanceId.value)?.label)
const preview = ref<DockerLinkPreview>()
const receipt = ref<DockerReceipt>()
const busy = ref(false)
const error = ref('')
const ctl = new AbortController()
onBeforeUnmount(() => ctl.abort())
async function run(action: () => Promise<void>) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try { await action() }
  catch (e) {
    if (ctl.signal.aborted) return
    const status = (e as { status?: number })?.status
    error.value = status === 403 ? 'You no longer have permission to link this workload.' : reviewError(e)
    if (status === 409 || status === 404) preview.value = undefined
  } finally { busy.value = false }
}
function inspect() {
  void run(async () => {
    preview.value = await client.dockerLinkPreview(new DockerSelection({
      target: props.host.target, containerId: props.item.containerId, instanceId: instanceId.value
    }), ctl.signal)
  })
}
function save() {
  void run(async () => {
    receipt.value = await client.dockerLinkConfirm(new ConfirmDockerLink({
      confirmationToken: preview.value?.confirmationToken
    }), ctl.signal)
    for (const key of ['relationships', 'applications', 'platforms']) void cache.invalidateQueries({ queryKey: [key] })
    emit('saved')
  })
}
</script>
<style scoped>
.docker-link { background: var(--fuse-card-bg); width: 35rem; max-width: 95vw; border-radius: 16px; overflow-wrap: anywhere; }
.heading, .workload { display: flex; gap: .9rem; align-items: center; }
.heading { justify-content: space-between; }
h2 { font-size: 1.2rem; font-weight: 650; line-height: 1.5; }
p, h2 { margin: 0; }
.content { display: grid; gap: 1rem; padding-top: .25rem; }
.content > * { min-width: 0; }
.workload { border-radius: 10px; padding: .85rem 1rem; background: var(--fuse-accent-soft); }
.muted { color: var(--fuse-text-muted); font-size: .85rem; }
.route { display: grid; grid-template-columns: auto 1fr; align-items: center; gap: .5rem .75rem; padding-inline: .5rem; font-weight: 550; }
.route .q-icon { font-size: 20px; }
</style>
