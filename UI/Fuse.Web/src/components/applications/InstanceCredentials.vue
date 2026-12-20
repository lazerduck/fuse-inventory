<template>
  <section v-if="configured" class="credentials" aria-label="Credentials">
    <div class="credential-label">
      <q-icon name="vpn_key" color="primary" size="22px" />
      <div>
        <h3>Credentials</h3>
        <div class="credential-meta">
          <span>API key · {{ vaultBacked ? 'Azure Key Vault' : 'Stored reference' }}</span>
          <span v-if="vaultBinding?.secretName"> · {{ vaultBinding.secretName }}</span>
          <span v-if="vaultName"> · {{ vaultName }}</span>
        </div>
        <div v-if="vaultBacked" class="credential-meta">
          {{ vaultBinding?.version ? `Pinned version: ${vaultBinding.version}` : 'Follows latest version' }}
        </div>
        <div v-if="!canReveal" class="credential-meta">The value isn’t available with your current access.</div>
      </div>
    </div>
    <div class="row items-center q-gutter-xs">
      <SecretReferenceButton
        v-if="vaultBinding?.providerId && vaultBinding.secretName && store.hasPermission(Permission.AzureKeyVaultRead)"
        :provider="vaultBinding.providerId" :name="vaultBinding.secretName" :version="vaultBinding.version"
      />
      <q-btn v-if="canReveal" outline no-caps color="primary" icon="visibility"
        label="View API key" @click="open = true" />
    </div>
    <q-dialog :model-value="open" @update:model-value="onDialogChange">
      <q-card class="credential-dialog">
        <q-card-section class="row items-center no-wrap">
          <h3 class="text-h6 q-ma-none">View API key</h3>
          <q-space />
          <q-btn flat round dense icon="close" aria-label="Close" @click="reset" />
        </q-card-section>
        <q-card-section class="q-pt-none">
          <p class="text-weight-medium">{{ instanceName }}</p>
          <p v-if="value === null" class="q-mb-none">
            The key is hidden until you reveal it.<template v-if="vaultBacked"> Key Vault reveals are recorded in the audit log.</template>
          </p>
          <q-input v-else :model-value="value" label="API key" readonly outlined dense
            :type="visible ? 'text' : 'password'">
            <template #append>
              <q-btn flat round dense :icon="visible ? 'visibility_off' : 'visibility'"
                :aria-label="visible ? 'Hide API key' : 'Show API key'" @click="visible = !visible" />
              <q-btn flat round dense icon="content_copy" aria-label="Copy API key" @click="copyKey" />
            </template>
          </q-input>
          <p v-if="error" role="alert" class="text-negative q-mt-sm q-mb-none">{{ error }}</p>
          <p v-if="copied && value !== null" role="status" class="q-mt-sm q-mb-none">API key copied.</p>
        </q-card-section>
        <q-card-actions align="right">
          <q-btn flat no-caps label="Close" @click="reset" />
          <q-btn v-if="value === null" color="primary" no-caps label="Reveal API key"
            :loading="loading" :disable="!canReveal" @click="reveal" />
        </q-card-actions>
      </q-card>
    </q-dialog>
  </section>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { copyToClipboard } from 'quasar'
import { SecretBindingKind, type SecretBinding, type SecretProviderResponse } from 'api/client'
import { Permission } from 'permissions'
import { useFuseClient } from '../../composables/useFuseClient'
import { useFuseStore } from '../../stores/FuseStore'
import { hasCapability, isAppConfiguration } from '../../utils/secretProviders'
import SecretReferenceButton from '../secretProvider/SecretReferenceButton.vue'

const props = defineProps<{
  applicationId: string
  instanceId: string
  instanceName: string
  binding?: SecretBinding | null
  providers?: SecretProviderResponse[]
}>()

const client = useFuseClient()
const store = useFuseStore()
const vaultBacked = computed(() => props.binding?.kind === SecretBindingKind.AzureKeyVault)
const configured = computed(() => vaultBacked.value || props.binding?.kind === SecretBindingKind.PlainReference)
const vaultBinding = computed(() => vaultBacked.value ? props.binding?.azureKeyVault : undefined)
const vault = computed(() => props.providers?.find(p => p.id === vaultBinding.value?.providerId && !isAppConfiguration(p)))
const vaultName = computed(() => store.hasPermission(Permission.AzureKeyVaultRead) ? vault.value?.name : undefined)
const canReveal = computed(() =>
  vaultBacked.value
    ? !!vaultBinding.value?.providerId && !!vaultBinding.value.secretName &&
      store.hasPermission(Permission.AzureKeyVaultSecretsReveal) && hasCapability(vault.value, 'Read')
    : props.binding?.kind === SecretBindingKind.PlainReference && store.hasPermission(Permission.ApplicationInstanceApiKeyRead)
)

const open = ref(false)
const loading = ref(false)
const value = ref<string | null>(null)
const visible = ref(false)
const copied = ref(false)
const error = ref('')
let request: AbortController | undefined

function onDialogChange(value: boolean) {
  if (!value) reset()
}

function reset() {
  request?.abort()
  request = undefined
  open.value = false
  loading.value = false
  value.value = null
  visible.value = false
  copied.value = false
  error.value = ''
}

watch(() => [props.applicationId, props.instanceId, props.binding?.kind, vaultBinding.value?.providerId,
  vaultBinding.value?.secretName, vaultBinding.value?.version, canReveal.value], reset, { flush: 'sync' })
onBeforeUnmount(reset)

async function reveal() {
  if (!open.value || !canReveal.value || loading.value) return
  const current = new AbortController()
  request = current
  loading.value = true
  error.value = ''
  try {
    const binding = vaultBinding.value
    const result = binding?.providerId && binding.secretName
      ? (await client.reveal(binding.providerId, binding.secretName, binding.version || undefined, current.signal)).value
      : await client.instanceApiKey(props.applicationId, props.instanceId, current.signal)
    if (request !== current) return
    if (typeof result !== 'string' || !result) {
      error.value = 'No API key value was returned.'
    } else {
      value.value = result
      visible.value = true
    }
  } catch {
    if (request === current) error.value = 'Couldn’t retrieve the API key. Check your access or try again.'
  } finally {
    if (request === current) {
      request = undefined
      loading.value = false
    }
  }
}

async function copyKey() {
  if (value.value === null) return
  const current = value.value
  try {
    await copyToClipboard(current)
    if (open.value && value.value === current) copied.value = true
  } catch {
    if (open.value && value.value === current) error.value = 'Couldn’t copy the API key.'
  }
}
</script>

<style scoped>
.credentials {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px 20px;
  padding: 14px 16px;
  border: 1px solid var(--fuse-border, rgba(128, 128, 128, 0.3));
  border-radius: 8px;
  margin: 0 0 16px;
}
.credential-label {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  min-width: 0;
  overflow-wrap: anywhere;
}
.credential-label h3 {
  font-size: 1rem;
  font-weight: 600;
  line-height: 1.5;
  margin: 0;
}
.credential-meta { font-size: 0.85rem; }
.credential-dialog { width: 460px; max-width: 90vw; }
</style>
