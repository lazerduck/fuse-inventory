<template>
  <div class="account-editor">
    <q-input v-model="account.userName" outlined dense label="Username" />
    <q-select v-model="account.authKind" outlined dense label="Authentication"
      :options="authOptions" emit-value map-options />
    <q-input v-if="mongo" v-model="authSource" dense outlined label="Authentication database (authSource)" />
    <q-select v-model="account.tagIds" label="Tags" outlined dense multiple use-chips emit-value map-options
      :options="tags" />
    <q-select :model-value="account.secretBinding?.kind" dense outlined label="Secret type" :options="secrets"
      emit-value map-options @update:model-value="changeSecret" />
    <q-input v-if="account.secretBinding?.kind === SecretBindingKind.PlainReference"
      v-model="account.secretBinding.plainReference" dense outlined label="Secret reference"
      hint="Enter the reference only. Keep passwords out of Fuse." />
    <template v-if="account.secretBinding?.azureKeyVault">
      <q-select v-model="account.secretBinding.azureKeyVault.providerId" label="Secret provider" dense outlined
        :options="providers" option-label="name" option-value="id" emit-value map-options />
      <q-input v-model="account.secretBinding.azureKeyVault.secretName" dense outlined label="Secret name" />
      <q-input v-model="account.secretBinding.azureKeyVault.version" dense outlined label="Secret version (optional)" />
    </template>
    <div class="full-row">
      <div class="row items-center justify-between q-mb-sm">
        <strong>Grants for this account</strong>
        <q-btn color="primary" flat no-caps icon="add" label="Add grant"
          @click="account.grants!.push(new Grant({ privileges: [] }))" />
      </div>
      <div v-for="(grant, index) in account.grants" :key="index" class="grant-row">
        <q-input v-model="grant.database" dense outlined label="Database" />
        <q-input v-if="!sql || grant.schema" v-model="grant.schema" dense outlined label="Schema"
          :error="sql && !!grant.schema" error-message="Remove this grant or use a whole database." hide-bottom-space />
        <q-select v-model="grant.privileges" dense outlined multiple use-chips label="Privileges"
          :options="Object.values(Privilege)" />
        <q-btn flat round dense icon="delete_outline" color="negative" :aria-label="'Remove grant ' + (index + 1)"
          @click="account.grants!.splice(index, 1)" />
      </div>
      <span v-if="!account.grants?.length" class="fuse-text-muted">No grants</span>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { AzureKeyVaultBinding, Grant, Privilege, SecretBinding, SecretBindingKind, type CreateAccount } from 'api/client'
import { authOptions } from './bulkAccounts'

const props = defineProps<{
  sql: boolean
  mongo: boolean
  tags: { label: string, value: string }[]
  providers: { id?: string, name?: string }[]
}>()
const account = defineModel<CreateAccount>({ required: true })
const secrets = computed(() => [
  { label: 'No reference', value: SecretBindingKind.None },
  { label: 'Plain reference', value: SecretBindingKind.PlainReference },
  { label: 'Azure Key Vault', value: SecretBindingKind.AzureKeyVault, disable: !props.providers.length }
])

function changeSecret(kind: SecretBindingKind) {
  account.value.secretBinding = new SecretBinding({
    kind, azureKeyVault: kind === SecretBindingKind.AzureKeyVault ? new AzureKeyVaultBinding() : undefined
  })
}
const authSource = computed({
  get: () => account.value.parameters?.authSource ?? '',
  set: (value: string) => {
    const parameters = { ...account.value.parameters }
    if (value.trim()) parameters.authSource = value.trim()
    else delete parameters.authSource
    account.value.parameters = parameters
  }
})
</script>

<style scoped>
.account-editor { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(245px, 100%), 1fr)); gap: 16px; }
.full-row { grid-column: 1 / -1; }
.grant-row { display: flex; flex-wrap: wrap; align-items: flex-start; gap: 8px; margin: 8px 0; }
.grant-row .q-field { flex: 1 1 145px; min-width: 0; }
@media (max-width: 600px) {
  .grant-row { padding-bottom: 12px; border-bottom: 1px solid var(--fuse-panel-border); }
  .grant-row .q-field { flex-basis: 80%; }
}
</style>
