<template>
  <div ref="editorRoot" class="page-container">
    <AccountEditHeader
      :title="pageTitle"
      :subtitle="pageSubtitle"
      :primary-label="isEditMode ? 'Save' : 'Create Account'"
      :is-saving="isSaving"
      :dirty="draft.isDirty.value"
      :saved="draft.hasSaved.value"
      :can-modify="canModify && !isLoadingInitialData && !loadError"
      :show-clone="isEditMode && account?.targetKind !== TargetKind.External"
      @cancel="handleCancel"
      @save="handleSave"
      @save-close="handleSave(true)"
      @clone="isCloneDialogOpen = true"
    />

    <q-banner v-if="loadError" dense class="bg-red-1 text-negative q-mb-md">
      {{ loadError }}
    </q-banner>

    <q-banner v-if="!canRead" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to {{ isEditMode ? 'view' : 'create' }} accounts.
    </q-banner>

    <q-card v-if="canRead && !loadError" class="content-card">
      <q-card-section>
        <div class="text-h6 q-mb-md">Account Details</div>
        <div v-if="isLoadingInitialData" class="row items-center justify-center q-pa-lg">
          <q-spinner color="primary" size="3em" />
        </div>
        <AccountForm
          v-else
          v-model="form"
          :target-kind-options="targetKindOptions"
          :target-options="targetOptions"
          :auth-kind-options="authKindOptions"
        />
      </q-card-section>

      <q-separator />

      <q-card-section>
        <div class="text-h6 q-mb-md">Grants & Permissions</div>
        <AccountGrantsSection
          :grants="isEditMode ? (account?.grants ?? []) : form.grants"
          :database-grants-only="databaseGrantsOnly"
          :disable-actions="grantMutationPending || !canModify"
          @add="handleGrantCreateRequest"
          @edit="handleGrantEditRequest"
          @delete="handleGrantDeleteRequest"
        />
      </q-card-section>

      <q-card-section v-if="isEditMode && accountId"><IntegrationFindings :account-id="accountId" /></q-card-section>
      <q-separator v-if="showSqlStatus" />

      <q-card-section v-if="showSqlStatus">
        <AccountSqlStatusSection :account-id="accountId!" />
      </q-card-section>

      <q-separator v-if="showSecretOperations" />

      <AccountSecretOperationsSection
        v-if="showSecretOperations"
        :can-rotate="canRotateSecret"
        :can-reveal="canRevealSecret"
        @rotate="openRotateDialog"
        @reveal="openRevealDialog"
      />

      <template v-if="isEditMode && accountId">
        <q-separator />
        <q-card-section>
          <EntityHistoryTab :entity-type="EntityType.Account" :entity-id="accountId" @removed="handleCancel" />
        </q-card-section>
      </template>
    </q-card>

    <AccountGrantsDialog
      v-model="isGrantDialogOpen"
      :initial-grant="editingGrant"
      :has-sql-integration="hasSqlIntegration"
      :database-grants-only="databaseGrantsOnly"
      :database-options="databaseOptions"
      :is-databases-loading="isDatabasesLoading"
      :privilege-options="privilegeOptions"
      :loading="grantDialogLoading"
      @save="handleGrantSubmit"
    />

    <AccountSecretRotateDialog
      v-model="isRotateDialogOpen"
      v-model:new-secret-value="newSecretValue"
      :loading="rotateSecretLoading"
      @submit="handleRotateSecret"
      @cancel="closeRotateDialog"
    />

    <AccountSecretRevealDialog
      v-model="isRevealDialogOpen"
      :revealed-secret="revealedSecret"
      :show-secret="showRevealedValue"
      :loading="revealSecretLoading"
      @close="closeRevealDialog"
      @reveal="handleRevealSecret"
      @toggle-visibility="toggleRevealedValue"
      @copy="copySecretToClipboard"
    />

    <CloneAcrossEnvironmentsDialog v-if="accountId" v-model="isCloneDialogOpen"
      kind="account" :id="accountId" :saving="isCloning" @clone="handleClone" />
  </div>
</template>

<script setup lang="ts">
import CloneAcrossEnvironmentsDialog from '../components/CloneAcrossEnvironmentsDialog.vue'
import IntegrationFindings from '../components/integrations/IntegrationFindings.vue'
import { useSaveShortcut } from '../composables/useSaveShortcut'
import { computed, ref, watch } from 'vue'
import { Notify, Dialog } from 'quasar'
import { Grant, CloneAccount, TargetKind, EntityType } from 'api/client'
import { Permission } from 'permissions'
import AccountForm from '../components/accounts/AccountForm.vue'
import AccountGrantsSection from '../components/accounts/AccountGrantsSection.vue'
import AccountSqlStatusSection from '../components/accounts/AccountSqlStatusSection.vue'
import EntityHistoryTab from '../components/activity/EntityHistoryTab.vue'
import AccountEditHeader from './account-edit/components/AccountEditHeader.vue'
import AccountGrantsDialog from './account-edit/components/AccountGrantsDialog.vue'
import AccountSecretOperationsSection from './account-edit/components/AccountSecretOperationsSection.vue'
import AccountSecretRotateDialog from './account-edit/components/AccountSecretRotateDialog.vue'
import AccountSecretRevealDialog from './account-edit/components/AccountSecretRevealDialog.vue'
import { useAccountEdit } from './account-edit/composables/useAccountEdit'
import { useAccountGrants, type GrantFormInput } from './account-edit/composables/useAccountGrants'
import { useAccountSecretOperations } from './account-edit/composables/useAccountSecretOperations'
import { useFuseClient } from '../composables/useFuseClient'
import { useFuseStore } from '../stores/FuseStore'
import { useMutation, useQueryClient } from '@tanstack/vue-query'
import { getErrorMessage } from '../utils/error'

const {
  draft,
  accountId,
  isEditMode,
  pageTitle,
  pageSubtitle,
  account,
  loadError,
  form,
  isLoadingInitialData,
  targetKindOptions,
  targetOptions,
  authKindOptions,
  privilegeOptions,
  hasSqlIntegration,
  databaseGrantsOnly,
  databaseOptions,
  isDatabasesLoading,
  showSqlStatus,
  canModify,
  isSaving,
  handleSave,
  handleCancel,
  sqlIntegrationsQuery,
  currentSqlIntegrationId,
  selectedProvider
} = useAccountEdit()

const editorRoot = ref<HTMLElement | null>(null)
useSaveShortcut(editorRoot, () => handleSave(false), () => canModify.value && !isSaving.value && !isLoadingInitialData.value && !loadError.value)

const fuseStore = useFuseStore()
const canRead = computed(() => fuseStore.hasPermission(Permission.AccountsRead))

const secretFields = computed(() => form.value.secret)

const {
  showSecretOperations,
  canRotateSecret,
  canRevealSecret,
  isRotateDialogOpen,
  newSecretValue,
  rotateSecretLoading,
  openRotateDialog,
  closeRotateDialog,
  handleRotateSecret,
  isRevealDialogOpen,
  revealedSecret,
  showRevealedValue,
  revealSecretLoading,
  openRevealDialog,
  closeRevealDialog,
  handleRevealSecret,
  toggleRevealedValue,
  copySecretToClipboard
} = useAccountSecretOperations({
  secret: secretFields,
  isEditMode,
  selectedProvider
})

const {
  grantMutationPending,
  grantDialogLoading,
  createGrant,
  updateGrant,
  deleteGrant
} = useAccountGrants({
  accountId,
  account,
  currentSqlIntegrationId,
  sqlIntegrations: sqlIntegrationsQuery.data
})

const isGrantDialogOpen = ref(false)
const editingGrant = ref<Grant | null>(null)

watch(isGrantDialogOpen, (isOpen) => {
  if (!isOpen) {
    editingGrant.value = null
  }
})

function closeGrantDialog() {
  isGrantDialogOpen.value = false
  editingGrant.value = null
}

function handleGrantSubmit(payload: GrantFormInput) {
  if (!accountId.value) return
  if (editingGrant.value?.id) {
    updateGrant(editingGrant.value.id, payload, closeGrantDialog)
  } else {
    createGrant(payload, closeGrantDialog)
  }
}

function handleGrantCreateRequest() {
  if (!isEditMode.value) {
    Notify.create({ type: 'warning', message: 'Save the account first before adding grants' })
    return
  }
  if (!accountId.value) {
    Notify.create({ type: 'warning', message: 'Account ID is required' })
    return
  }
  editingGrant.value = null
  isGrantDialogOpen.value = true
}

function handleGrantEditRequest({ grant }: { grant: Grant }) {
  if (databaseGrantsOnly.value && (grant.schema || !grant.database?.trim())) return
  editingGrant.value = grant
  isGrantDialogOpen.value = true
}

function handleGrantDeleteRequest({ grant }: { grant: Grant }) {
  if (!accountId.value || !grant.id) return
  Dialog.create({
    title: 'Delete grant',
    message: `Delete grant for "${grant.database ?? 'this database'}"?`,
    cancel: true,
    persistent: true
  }).onOk(() => deleteGrant(grant.id!))
}

// Clone across environments
const client2 = useFuseClient()
const queryClient2 = useQueryClient()
const isCloneDialogOpen = ref(false)

const cloneMutation = useMutation({
  mutationFn: ({ id, payload }: { id: string; payload: CloneAccount }) =>
    client2.accountClone(id, payload),
  onSuccess: (created) => {
    queryClient2.invalidateQueries({ queryKey: ['accounts'] })
    isCloneDialogOpen.value = false
    Notify.create({ type: 'positive', message: `Cloned to ${created.length} environment${created.length !== 1 ? 's' : ''}` })
  },
  onError: (err) => {
    Notify.create({ type: 'negative', message: getErrorMessage(err, 'Unable to clone account') })
  }
})

const isCloning = computed(() => cloneMutation.isPending.value)

function handleClone(targetIds: string[]) {
  if (!accountId.value || targetIds.length === 0) return
  const payload = Object.assign(new CloneAccount(), {
    targetIds
  })
  cloneMutation.mutate({ id: accountId.value, payload })
}
</script>

<style scoped>
@import '../styles/pages.css';

.form-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: 1rem;
}
</style>
