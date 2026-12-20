<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Applications</h1>
        <p class="subtitle">Manage applications, deployments, and delivery pipelines.</p>
      </div>
      <q-btn
        color="primary"
        label="Create Application"
        icon="add"
        :disable="!fuseStore.hasPermission(Permission.ApplicationsCreate)"
        @click="openCreateDialog"
        data-tour-id="create-application"
      />
    </div>

    <q-banner v-if="applicationsError" dense class="bg-red-1 text-negative q-mb-md">
      {{ applicationsError }}
    </q-banner>

    <q-banner v-if="applicationCompletenessError" dense class="bg-orange-1 text-orange-9 q-mb-md">
      {{ applicationCompletenessError }}
    </q-banner>

    <q-banner v-if="!fuseStore.hasPermission(Permission.ApplicationsRead)" dense class="bg-orange-1 text-orange-9 q-mb-md">
      You do not have permission to view applications. Please log in with appropriate credentials.
    </q-banner>

    <q-card v-if="fuseStore.hasPermission(Permission.ApplicationsRead)" class="content-card">
      <q-table
        flat
        bordered
        :rows="applications ?? []"
        :columns="columns"
        row-key="id"
        :loading="applicationsLoading || applicationCompletenessLoading"
        :pagination="pagination"
        @update:pagination="Object.assign(pagination, $event)"
        :filter="filter"
        data-tour-id="applications-table"
      >
        <template #top-right>
          <q-input
            v-model="filter"
            dense
            outlined
            aria-label="Search applications"
            placeholder="Search applications"
          >
            <template #append>
              <q-icon name="search" />
            </template>
          </q-input>
        </template>
        <template #body-cell-name="props">
          <q-td :props="props">
            <router-link v-if="props.row.id" class="text-primary" :to="{ name: 'viewApp', params: { id: props.row.id } }">
              {{ props.value }}
            </router-link>
            <span v-else>{{ props.value }}</span>
          </q-td>
        </template>
        <template #body-cell-tags="props">
          <q-td :props="props">
            <div v-if="props.row.tagIds?.length" class="tag-list">
              <TagChip
                v-for="tagId in props.row.tagIds"
                :key="tagId"
                :label="tagInfoLookup[tagId]?.name ?? tagId"
                :color="tagInfoLookup[tagId]?.color"
              />
            </div>
            <span v-else class="text-grey">—</span>
          </q-td>
        </template>

        <template #body-cell-completeness="props">
          <q-td :props="props">
            <ApplicationCompletenessIndicator
              :app="props.row"
              :completeness="applicationCompletenessLookup.get(props.row.id ?? '')"
            />
          </q-td>
        </template>

        <template #body-cell-actions="props">
          <q-td :props="props" class="text-right">
            <q-btn v-if="canOpenEditor" aria-label="Edit application"
              flat
              dense
              round
              icon="edit"
              color="primary"
              @click="navigateToEdit(props.row)"
            />
            <q-btn aria-label="Delete application"
              flat
              dense
              round
              icon="delete"
              color="negative"
              class="q-ml-xs"
              :disable="!fuseStore.hasPermission(Permission.ApplicationsDelete)"
              @click="confirmApplicationDelete(props.row)"
            />
          </q-td>
        </template>

        <template #no-data>
          <div v-if="!applicationsLoading && !applicationsError" class="q-pa-md">
            <template v-if="filter">
              No applications match your search.
              <q-btn flat dense no-caps color="primary" label="Clear search" @click="filter = ''" />
            </template>
            <template v-else>
              No applications yet.
              <span v-if="fuseStore.hasPermission(Permission.ApplicationsCreate)">Create one to get started.</span>
            </template>
          </div>
        </template>
      </q-table>
    </q-card>

    <q-dialog v-model="isCreateDialogOpen" persistent>
      <q-card class="form-dialog">
        <q-card-section class="dialog-header">
          <div class="text-h6">Create Application</div>
          <q-btn aria-label="Close dialog" flat round dense icon="close" @click="createDraft.discard(() => isCreateDialogOpen = false)" />
        </q-card-section>
        <q-separator />
        <q-form @submit.prevent="submitCreate">
          <q-card-section>
            <div class="form-grid">
              <q-input v-model="createForm.name" label="Name" dense outlined />
              <q-input v-model="createForm.version" label="Version" dense outlined />
              <q-input v-model="createForm.owner" label="Owner" dense outlined />
              <q-input v-model="createForm.framework" label="Framework" dense outlined />
              <q-input v-model="createForm.repositoryUri" label="Repository URI" dense outlined />
              <q-select
                v-model="createForm.icon"
                :options="iconOptions"
                label="Icon"
                dense
                outlined
                emit-value
                map-options
                clearable
              >
                <template #prepend>
                  <q-icon :name="createForm.icon || DEFAULT_APPLICATION_ICON" />
                </template>
                <template #option="scope">
                  <q-item v-bind="scope.itemProps">
                    <q-item-section avatar>
                      <q-icon :name="scope.opt.value" />
                    </q-item-section>
                    <q-item-section>
                      <q-item-label>{{ scope.opt.label }}</q-item-label>
                    </q-item-section>
                  </q-item>
                </template>
              </q-select>
              <q-select
                v-model="createForm.tagIds"
                label="Tags"
                dense
                outlined
                use-chips
                multiple
                emit-value
                map-options
                :options="tagOptions"
              />
              <q-input
                v-model="createForm.description"
                type="textarea"
                label="Description"
                dense
                outlined
                autogrow
                class="full-span"
              />
              <q-input
                v-model="createForm.notes"
                type="textarea"
                label="Notes"
                dense
                outlined
                autogrow
                class="full-span"
              />
            </div>
          </q-card-section>
          <q-separator />
          <q-card-actions align="right">
            <q-btn flat label="Cancel" @click="createDraft.discard(() => isCreateDialogOpen = false)" />
            <q-btn color="primary" type="submit" label="Create" :loading="createApplicationMutation.isPending.value" />
          </q-card-actions>
        </q-form>
      </q-card>
    </q-dialog>
  </div>
</template>

<script setup lang="ts">
import { useDialogDraft } from '../composables/useDialogDraft'
import { computed, reactive, ref, watch } from 'vue'
import { useRouter, useRoute } from 'vue-router'
import { useOnboardingStore } from '../stores/OnboardingStore'
import { useQuery, useMutation, useQueryClient } from '@tanstack/vue-query'
import { Notify, Dialog } from 'quasar'
import type { QTableColumn } from 'quasar'
import {
  Application,
  ApplicationHealth,
  CreateApplication,
} from 'api/client'
import { Permission } from 'permissions'
import { useFuseClient } from '../composables/useFuseClient'
import { useFuseStore } from '../stores/FuseStore'
import { useTags } from '../composables/useTags'
import { usePersistedTableState } from '../composables/usePersistedTableState'
import { getErrorMessage } from '../utils/error'
import { APPLICATION_ICON_OPTIONS, DEFAULT_APPLICATION_ICON } from '../constants/applicationIcons'
import TagChip from '../components/tags/TagChip.vue'
import ApplicationCompletenessIndicator from '../components/applications/ApplicationCompletenessIndicator.vue'

interface ApplicationForm {
  name: string
  version: string
  description: string
  owner: string
  notes: string
  framework: string
  repositoryUri: string
  icon: string
  tagIds: string[]
}

const router = useRouter()
const route = useRoute()
const onboardingStore = useOnboardingStore()
const client = useFuseClient()
const queryClient = useQueryClient()
const fuseStore = useFuseStore()
const canOpenEditor = computed(() => [
  Permission.ApplicationsUpdate,
  Permission.ApplicationInstancesCreate,
  Permission.ApplicationInstancesUpdate,
  Permission.ApplicationInstancesDelete
].some(permission => fuseStore.hasPermission(permission)))

const STORAGE_KEY_FILTER = 'fuse_applications_filter'
const STORAGE_KEY_PAGE = 'fuse_applications_page'

const pagination = reactive({ rowsPerPage: 10, page: 1 })
const filter = ref('')

usePersistedTableState({
  filterStorageKey: STORAGE_KEY_FILTER,
  pageStorageKey: STORAGE_KEY_PAGE,
  filter,
  pagination
})

const iconOptions = APPLICATION_ICON_OPTIONS

const { data: applicationsData, isLoading, error: applicationsErrorRef } = useQuery({
  queryKey: ['applications'],
  queryFn: () => client.applicationAll()
})

const applications = computed(() => applicationsData.value ?? [])
const applicationsLoading = computed(() => isLoading.value)
const applicationsError = computed(() =>
  applicationsErrorRef.value ? getErrorMessage(applicationsErrorRef.value) : null
)

const { data: applicationCompletenessData, isLoading: applicationCompletenessLoadingRef, error: applicationCompletenessErrorRef } = useQuery({
  queryKey: ['applicationCompleteness'],
  queryFn: () => client.applicationHealth(),
  enabled: computed(() => fuseStore.hasPermission(Permission.ApplicationsRead))
})

const applicationCompletenessLoading = computed(() => applicationCompletenessLoadingRef.value)
const applicationCompletenessError = computed(() =>
  applicationCompletenessErrorRef.value ? getErrorMessage(applicationCompletenessErrorRef.value, 'Unable to load application completeness') : null
)

const applicationCompletenessLookup = computed(() => {
  const map = new Map<string, ApplicationHealth>()
  for (const entry of applicationCompletenessData.value ?? []) {
    if (entry.applicationId) {
      map.set(entry.applicationId, entry)
    }
  }
  return map
})

const tagsStore = useTags()

const tagOptions = tagsStore.options
const tagInfoLookup = tagsStore.tagInfoLookup

const columns = computed<QTableColumn<Application>[]>(() => {
  const output: QTableColumn<Application>[] = [
    { name: 'name', label: 'Name', field: 'name', align: 'left', sortable: true },
    { name: 'completeness', label: 'Completeness', field: 'id', align: 'left' },
    { name: 'version', label: 'Version', field: 'version', align: 'left', sortable: true },
    { name: 'owner', label: 'Owner', field: 'owner', align: 'left' },
    { name: 'repositoryUri', label: 'Repository', field: 'repositoryUri', align: 'left' },
    { name: 'tags', label: 'Tags', field: 'tagIds', align: 'left' },
    { name: 'actions', label: '', field: (row: Application) => row.id, align: 'right' }
  ];

  if (!fuseStore.appSettings?.incompleteDataWarningEnabled) {
    // If the incomplete data warning is disabled, hide the completeness column
    return output.filter(col => col.name !== 'completeness')
  }

  return output;
});

const isCreateDialogOpen = ref(false)

const createForm = reactive<ApplicationForm>(getEmptyApplicationForm())

function getEmptyApplicationForm(): ApplicationForm {
  return {
    name: '',
    version: '',
    description: '',
    owner: '',
    notes: '',
    framework: '',
    repositoryUri: '',
    icon: '',
    tagIds: []
  }
}

function resetCreateForm() {
  Object.assign(createForm, getEmptyApplicationForm())
}

function openCreateDialog() {
  resetCreateForm()
  isCreateDialogOpen.value = true
}

function navigateToEdit(app: Application) {
  if (!app.id) return
  router.push({ name: 'applicationEdit', params: { id: app.id } })
}

watch(() => [route.query.create, fuseStore.hasPermission(Permission.ApplicationsCreate)], ([create, allowed]) => {
  if (create !== '1' || !allowed) return
  openCreateDialog()
  const { create: _create, ...query } = route.query
  void router.replace({ query })
}, { immediate: true })

const createApplicationMutation = useMutation({
  mutationFn: (payload: CreateApplication) => client.applicationPOST(payload),
  onSuccess: (createdApp) => {
    // Immediately add the new application to the cache so the edit page can find it
    if (createdApp) {
      queryClient.setQueryData<Application[]>(['applications'], (old) => {
        return old ? [...old, createdApp] : [createdApp]
      })
    }
    // Still invalidate to ensure a fresh fetch in the background
    queryClient.invalidateQueries({ queryKey: ['applications'] })
    isCreateDialogOpen.value = false
    Notify.create({ type: 'positive', message: 'Application created' })
    if (createdApp?.id) {
      if (route.query.guide === 'first-application') onboardingStore.trackApplication(createdApp.id)
      router.push({ name: 'applicationEdit', params: { id: createdApp.id } })
    }
  },
  onError: (error) => {
    Notify.create({ type: 'negative', message: getErrorMessage(error, 'Unable to create application') })
  }
})

const deleteApplicationMutation = useMutation({
  mutationFn: (id: string) => client.applicationDELETE(id),
  onSuccess: () => {
    queryClient.invalidateQueries({ queryKey: ['applications'] })
    Notify.create({ type: 'positive', message: 'Application deleted' })
  },
  onError: (error) => {
    Notify.create({ type: 'negative', message: getErrorMessage(error, 'Unable to delete application') })
  }
})

function submitCreate() {
  const payload = Object.assign(new CreateApplication(), {
    name: createForm.name || undefined,
    version: createForm.version || undefined,
    description: createForm.description || undefined,
    owner: createForm.owner || undefined,
    notes: createForm.notes || undefined,
    framework: createForm.framework || undefined,
    repositoryUri: createForm.repositoryUri || undefined,
    icon: createForm.icon || undefined,
    tagIds: createForm.tagIds.length ? [...createForm.tagIds] : undefined
  })
  createApplicationMutation.mutate(payload)
}

function confirmApplicationDelete(app: Application) {
  if (!app.id) return
  Dialog.create({
    title: 'Delete application',
    message: `Are you sure you want to delete "${app.name ?? 'this application'}"?`,
    cancel: true,
    persistent: true
  }).onOk(() => {
    deleteApplicationMutation.mutate(app.id!)
  })
}

const createDraft = useDialogDraft(createForm, isCreateDialogOpen)
</script>

<style scoped>
@import '../styles/pages.css';

.form-dialog {
  min-width: 500px;
  max-width: 700px;
}
</style>
