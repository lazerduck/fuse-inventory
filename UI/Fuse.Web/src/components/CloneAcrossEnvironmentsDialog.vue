<template>
  <q-dialog v-model="open" persistent>
    <q-card class="clone-card">
      <q-card-section class="row items-center no-wrap">
        <h2 class="col text-h6 q-my-none">Clone across environments</h2>
        <q-btn aria-label="Close dialog" flat round dense icon="close" :disable="saving" @click="open = false" />
      </q-card-section>
      <q-separator />
      <q-card-section>
        <p class="q-mb-sm text-body2">Select the environments to clone this {{ kind }} into.</p>
        <CloneTargetPicker v-if="open" v-model="selected" :kind="kind" :id="id" :disabled="saving" />
      </q-card-section>
      <q-separator />
      <q-card-actions align="right">
        <q-btn flat label="Cancel" :disable="saving" @click="open = false" />
        <q-btn color="primary" label="Clone" :loading="saving" :disable="!selected.length"
          @click="emit('clone', selected.map(target => target.id!))" />
      </q-card-actions>
    </q-card>
  </q-dialog>
</template>

<script setup lang="ts">
import { ref } from 'vue'
import { type CloneTarget } from 'api/client'
import CloneTargetPicker from './CloneTargetPicker.vue'

const open = defineModel<boolean>({ required: true })
defineProps<{ kind: 'account' | 'identity'; id: string; saving: boolean }>()
const emit = defineEmits<{ clone: [targetIds: string[]] }>()
const selected = ref<CloneTarget[]>([])
</script>

<style scoped>
.clone-card { width: 480px; max-width: 100%; overflow-wrap: anywhere; }
</style>
