<template>
  <q-expansion-item class="setup" icon="tune" label="Set up Docker discovery" :default-opened="initiallyOpen"
    caption="Choose which containers the agent can report">
    <div class="steps">
      <div>
        <h3>1. Enable the collector</h3>
        <p>Pair a current Fuse agent on a Linux host with Docker Engine. Run this command on the host.</p>
        <div class="snippet"><code>{{ command }}</code>
          <q-btn flat dense round icon="content_copy" aria-label="Copy enable command" @click="copy(command, 'Command')" /></div>
        <p>The separate collector needs Docker group access. Enable it only on hosts you administer.
          The reporting worker keeps its existing permissions.</p>
        <p>To stop inspection, run <code>sudo systemctl disable --now fuse-agent-docker.socket</code>.</p>
      </div>
      <div>
        <h3>2. Label a Compose service</h3>
        <p>Choose an instance for an exact match, or leave it blank for name matching. Add the labels to the service and redeploy it.</p>
        <InstancePicker dense v-model="instance" :options="instances" label="Instance for label (optional)" />
        <div class="snippet"><code>{{ labels }}</code>
          <q-btn flat dense round icon="content_copy" aria-label="Copy Compose labels" @click="copy(labels, 'Labels')" /></div>
        <p>The next check-in includes the container ID, name, image, Compose project and service, and any instance hint.</p>
      </div>
      <div v-if="notice" role="status" class="notice">{{ notice }}</div>
    </div>
  </q-expansion-item>
</template>
<script setup lang="ts">
import { computed, ref } from 'vue'
import InstancePicker from './InstancePicker.vue'
import { copyToClipboard } from 'quasar'

defineProps<{ initiallyOpen: boolean; instances: { value: string; label: string }[] }>()
const instance = ref<string>()
const notice = ref('')
const command = 'sudo systemctl enable --now fuse-agent-docker.socket'
const labels = computed(() => 'labels:\n  io.fuse-inventory.discover: "true"' +
  (instance.value ? '\n  io.fuse-inventory.instance-id: "' + instance.value + '"' : ''))
async function copy(text: string, type: string) {
  try { await copyToClipboard(text); notice.value = type + ' copied.' }
  catch { notice.value = 'Copy the text manually if clipboard access is unavailable.' }
}
</script>
<style scoped>
.setup { background: var(--fuse-card-bg); border: 1px solid var(--fuse-panel-border); border-radius: 14px; overflow: hidden; }
.setup :deep(.q-item) { padding: .85rem 1.35rem; }
.setup :deep(.q-item__section--avatar) { color: var(--q-primary); min-width: 40px; }
.setup :deep(.q-item__label--caption) { color: var(--fuse-text-muted); }
.steps { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(22rem, 100%), 1fr)); gap: 1rem 2rem; padding: 0 1.35rem 1rem; }
.steps > div { min-width: 0; overflow-wrap: anywhere; }
h3 { font-size: .99rem; font-weight: 650; line-height: 1.45; margin: .5rem 0; }
p, .notice { font-size: .85rem; color: var(--fuse-text-muted); margin: .6rem 0; }
.notice { grid-column: 1/-1; }
.snippet { display: flex; align-items: flex-start; gap: .5rem; justify-content: space-between; padding: .85rem; margin-top: .65rem; background: var(--fuse-panel-bg); border-radius: 10px; }
code { font-size: .82rem; white-space: pre-wrap; user-select: all; }
</style>
