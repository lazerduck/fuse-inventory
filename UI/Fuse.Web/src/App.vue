<template>
  <q-layout view="hHh lpR fFf">
    <q-header class="app-header">
      <q-toolbar>
        <q-btn ref="navigationToggle" aria-label="Toggle navigation" aria-controls="primary-navigation"
          :aria-expanded="leftDrawerOpen" dense flat round icon="menu"
          @keydown.tab="keepDrawerFocus" @click="leftDrawerOpen = !leftDrawerOpen" />
        <router-link :to="{ name: 'home' }" class="app-brand" aria-label="Fuse Inventory home">
          <img :src="$q.dark.isActive ? '/brand/fuse-inventory-logo-reverse.svg' : '/brand/fuse-inventory-logo-colour.svg'" alt="Fuse Inventory" width="142" height="60" />
        </router-link>

        <q-space />

        <q-btn v-if="!fuseStore.requireSetup && route.name !== 'viewHome'" flat dense no-caps no-wrap
          icon="search" aria-label="Find in inventory" :label="$q.screen.gt.sm ? 'Find in inventory' : undefined"
          :to="{ name: 'viewHome', hash: '#search' }" />
        <InventoryNavigator
          v-if="showInventoryNavigator"
          :kind="navigatorKind"
          :show-environment="route.name === 'instanceEdit'"
          :application-id="route.params.applicationId as string"
          :instance-id="route.params.instanceId as string"
          :account-id="route.params.id as string"
          class="app-inventory-nav q-mr-md"
        />

        <q-btn :aria-label="$q.dark.isActive ? 'Switch to light theme' : 'Switch to dark theme'" dense flat round :icon="$q.dark.isActive ? 'light_mode' : 'dark_mode'" @click="toggleTheme" />

        <LicenseChip />

        <q-btn dense flat round icon="info_outline" :aria-label="aboutLabel" @click="aboutDialogOpen = true">
          <q-badge v-if="availableVersion" floating rounded color="primary" aria-hidden="true">
            <q-icon name="arrow_upward" size="10px" />
          </q-badge>
          <q-tooltip>{{ aboutLabel }}</q-tooltip>
        </q-btn>

        <q-btn aria-label="Help" dense flat round icon="help_outline">
          <q-menu anchor="bottom right" self="top right" auto-close>
            <q-list style="min-width: 220px">
              <q-item clickable @click="handleStartTour">
                <q-item-section avatar>
                  <q-icon name="school" />
                </q-item-section>
                <q-item-section>
                  <q-item-label>Getting started</q-item-label>
                  <q-item-label caption>Build your first application inventory</q-item-label>
                </q-item-section>
              </q-item>
              <q-item clickable @click="handleOpenCheatSheet">
                <q-item-section avatar>
                  <q-icon name="menu_book" />
                </q-item-section>
                <q-item-section>
                  <q-item-label>Guides</q-item-label>
                  <q-item-label caption>Choose a task to work through</q-item-label>
                </q-item-section>
              </q-item>
              <q-separator />
              <q-item clickable @click="handleResetOnboarding">
                <q-item-section avatar>
                  <q-icon name="restart_alt" />
                </q-item-section>
                <q-item-section>
                  <q-item-label>Reset onboarding</q-item-label>
                  <q-item-label caption>Clear progress and start over</q-item-label>
                </q-item-section>
              </q-item>
            </q-list>
          </q-menu>
        </q-btn>

        <q-btn :aria-label="fuseStore.isLoggedIn ? 'Log out' : 'Log in'" data-testid="auth-button" dense flat round :icon="fuseStore.isLoggedIn ? 'lock' : 'lock_open'" @click="handleAuthClick">
          <q-tooltip>{{ fuseStore.isLoggedIn ? `Logged in as ${fuseStore.userName}` : 'Login' }}</q-tooltip>
        </q-btn>
      </q-toolbar>
    </q-header>

    <q-drawer v-model="leftDrawerOpen" show-if-above :width="250" :behavior="drawerBehavior"
      :persistent="firstPagePending" bordered class="app-nav">
      <q-scroll-area class="fit">
        <nav id="primary-navigation" ref="primaryNavigation" aria-label="Primary" class="nav-list"
          :inert="!leftDrawerOpen" @keydown.tab="keepDrawerFocus" @keydown.esc="dismissNavigation">
          <q-item clickable v-ripple :to="{ name: 'home' }" exact-active-class="nav-active"
            data-tour-id="nav-home" class="nav-home">
            <q-item-section avatar>
              <q-icon name="home" />
            </q-item-section>
            <q-item-section>
              Home
            </q-item-section>
          </q-item>

          <q-separator class="q-my-md" />

          <q-expansion-item label="Inventory" icon="inventory_2" default-opened dense expand-separator class="nav-group nav-group--inventory">
            <q-item clickable v-ripple :to="{ name: 'applications' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.ApplicationsRead)"
              data-tour-id="nav-applications">
              <q-item-section avatar>
                <q-icon name="apps" />
              </q-item-section>
              <q-item-section>
                Applications
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'accounts' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.AccountsRead)"
              data-tour-id="nav-accounts">
              <q-item-section avatar>
                <q-icon name="vpn_key" />
              </q-item-section>
              <q-item-section>
                Accounts
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'identities' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.IdentitiesRead)"
              data-tour-id="nav-identities">
              <q-item-section avatar>
                <q-icon name="badge" />
              </q-item-section>
              <q-item-section>
                Identities
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'dataStores' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.DataStoresRead)"
              data-tour-id="nav-data-stores">
              <q-item-section avatar>
                <q-icon name="storage" />
              </q-item-section>
              <q-item-section>
                Data Stores
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'platforms' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.PlatformsRead)"
              data-tour-id="nav-platforms">
              <q-item-section avatar>
                <q-icon name="dns" />
              </q-item-section>
              <q-item-section>
                Platforms
              </q-item-section>
            </q-item>

            <q-item v-if="fuseStore.hasPermission(Permission.PlatformsRead)" clickable v-ripple
              :to="{ name: 'registeredDevices' }" active-class="nav-active">
              <q-item-section avatar><q-icon name="devices" /></q-item-section>
              <q-item-section>Registered devices</q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'environments' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.EnvironmentsRead)"
              data-tour-id="nav-environments">
              <q-item-section avatar>
                <q-icon name="cloud" />
              </q-item-section>
              <q-item-section>
                Environments
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'externalResources' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.ExternalResourcesRead)"
              data-tour-id="nav-external-resources">
              <q-item-section avatar>
                <q-icon name="link" />
              </q-item-section>
              <q-item-section>
                External Resources
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'messageBrokers' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.MessageBrokersRead)"
              data-tour-id="nav-message-brokers">
              <q-item-section avatar>
                <q-icon name="swap_horiz" />
              </q-item-section>
              <q-item-section>
                Message Brokers
              </q-item-section>
            </q-item>
          </q-expansion-item>

          <q-expansion-item label="Classification" icon="category" dense expand-separator class="nav-group nav-group--classification">
            <q-item clickable v-ripple :to="{ name: 'tags' }" active-class="nav-active"
              data-tour-id="nav-tags">
              <q-item-section avatar>
                <q-icon name="label" />
              </q-item-section>
              <q-item-section>
                Tags
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'positions' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.PositionsRead)">
              <q-item-section avatar>
                <q-icon name="people" />
              </q-item-section>
              <q-item-section>Positions</q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'responsibilityTypes' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.ResponsibilitiesRead)">
              <q-item-section avatar>
                <q-icon name="assignment_ind" />
              </q-item-section>
              <q-item-section>Responsibility Types</q-item-section>
            </q-item>
          </q-expansion-item>

          <q-expansion-item label="Insights" icon="insights" dense expand-separator class="nav-group nav-group--insights">
            <q-item clickable v-ripple :to="{ name: 'healthOverview' }" active-class="nav-active"
              v-if="healthMonitoringEnabled && fuseStore.hasPermission(Permission.ApplicationsRead)">
              <q-item-section avatar><q-icon name="monitor_heart" /></q-item-section>
              <q-item-section>Service Health</q-item-section>
            </q-item>
            <q-item clickable v-ripple :to="{ name: 'risks' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.RisksRead)">
              <q-item-section avatar>
                <q-icon name="warning" />
              </q-item-section>
              <q-item-section>
                Risks
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'activities' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.ActivityRead)">
              <q-item-section avatar>
                <q-icon name="timeline" />
              </q-item-section>
              <q-item-section>
                Activities
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'documentationCompleteness' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.ApplicationsRead) && isIncompleteDataWarningEnabled">
              <q-item-section avatar>
                <q-icon name="fact_check" />
              </q-item-section>
              <q-item-section>
                Documentation Gaps
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'viewHome' }" active-class="nav-active"
              data-tour-id="nav-view">
              <q-item-section avatar>
                <q-icon name="menu_book" />
              </q-item-section>
              <q-item-section>
                Documentation Mode
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'relationships' }" active-class="nav-active" v-if="canExplore">
              <q-item-section avatar><q-icon name="account_tree" /></q-item-section>
              <q-item-section>Relationships</q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'graph' }" active-class="nav-active"
              data-tour-id="nav-tags">
              <q-item-section avatar>
                <q-icon name="insights" />
              </q-item-section>
              <q-item-section>
                Graph
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'blastRadius' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.ApplicationsRead)"
              data-tour-id="nav-blast-radius">
              <q-item-section avatar>
                <q-icon name="crisis_alert" />
              </q-item-section>
              <q-item-section>
                Blast Radius
              </q-item-section>
            </q-item>
            <q-item v-if="fuseStore.appSettings?.scrumPokerEnabled" clickable v-ripple :to="{ name: 'scrumPoker' }" active-class="nav-active">
              <q-item-section avatar><q-icon name="style" /></q-item-section>
              <q-item-section>Scrum Poker</q-item-section>
            </q-item>
          </q-expansion-item>

          <q-item v-if="canSeeDiscovery" clickable v-ripple :to="{ name: 'discovery' }" active-class="nav-active">
            <q-item-section avatar><q-icon name="radar" /></q-item-section>
            <q-item-section>Discovery</q-item-section>
          </q-item>
          <q-item v-if="canSeeIntegrations" clickable v-ripple :to="{ name: 'integrations' }"
            :active="integrationRoutes.has(String(route.name))" active-class="nav-active" data-tour-id="nav-integrations">
            <q-item-section avatar><q-icon name="cloud_sync" /></q-item-section>
            <q-item-section>Integrations</q-item-section>
          </q-item>

          <q-expansion-item label="Administration" icon="settings" dense expand-separator class="nav-group nav-group--administration">
            <q-item clickable v-ripple :to="{ name: 'appSettings' }" active-class="nav-active"
              data-tour-id="nav-app-settings">
              <q-item-section avatar>
                <q-icon name="settings" />
              </q-item-section>
              <q-item-section>
                Settings
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'config' }" active-class="nav-active"
              data-tour-id="nav-config">
              <q-item-section avatar>
                <q-icon name="notes" />
              </q-item-section>
              <q-item-section>
                Config Export
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'passwordGenerator' }" active-class="nav-active">
              <q-item-section avatar>
                <q-icon name="password" />
              </q-item-section>
              <q-item-section>
                Password Generator
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'security' }" active-class="nav-active"
              data-tour-id="nav-security">
              <q-item-section avatar>
                <q-icon name="security" />
              </q-item-section>
              <q-item-section>
                Security
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'roles' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.RolesRead)"
              data-tour-id="nav-roles">
              <q-item-section avatar>
                <q-icon name="admin_panel_settings" />
              </q-item-section>
              <q-item-section>
                Roles
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'auditLogs' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.AuditLogsView)"
              data-tour-id="nav-audit-logs">
              <q-item-section avatar>
                <q-icon name="history" />
              </q-item-section>
              <q-item-section>
                Audit Logs
              </q-item-section>
            </q-item>

            <q-item clickable v-ripple :to="{ name: 'systemLogs' }" active-class="nav-active"
              v-if="fuseStore.hasPermission(Permission.LoggingRead)">
              <q-item-section avatar>
                <q-icon name="receipt_long" />
              </q-item-section>
              <q-item-section>
                Logs
              </q-item-section>
            </q-item>
          </q-expansion-item>
        </nav>
      </q-scroll-area>
    </q-drawer>

    <q-drawer
      v-model="cheatSheetDialog"
      side="right"
      :width="400"
      :behavior="drawerBehavior"
      :class="$q.dark.isActive ? 'bg-dark text-white' : 'bg-white text-dark'"
      bordered
    >
      <CheatSheetDialog v-model="cheatSheetDialog" />
    </q-drawer>

    <q-page-container :inert="navigationOverlay">
      <div v-if="focusedProvider" class="integration-list-back">
        <q-btn flat dense no-caps icon="arrow_back" color="primary" :label="'All ' + focusedProvider.name + ' connections'"
          :to="{ name: focusedProvider.route, query: { kind: focusedProvider.key } }" />
      </div>
      <router-view :key="pageKey" />
    </q-page-container>

    <LoginDialog v-model="showLoginDialog" :loading="loginLoading" :error="loginError" @submit="handleLogin" />

    <InitialSetupWizard :model-value="showSetupWizard" @created="handleEnvironmentCreated" />

    <q-dialog v-model="aboutDialogOpen">
      <q-card class="about-dialog">
        <q-card-section class="about-header">
          <div>
            <div class="text-h6">Fuse Inventory</div>
            <div class="text-caption text-grey-6">Build information</div>
          </div>
          <q-btn v-close-popup flat round dense icon="close" aria-label="Close" />
        </q-card-section>

        <q-card-section v-if="!aboutQuery.data.value && aboutQuery.isFetching.value" class="about-state">
          <q-spinner color="primary" size="28px" />
          <span>Loading build details…</span>
        </q-card-section>
        <q-card-section v-else-if="!aboutQuery.data.value && aboutQuery.error.value" class="about-state text-negative">
          <q-icon name="error_outline" size="28px" />
          <span>{{ getErrorMessage(aboutQuery.error.value, 'Unable to load build details.') }}</span>
          <q-btn flat dense color="primary" label="Retry" @click="aboutQuery.refetch()" />
        </q-card-section>
        <q-card-section v-else-if="aboutQuery.data.value" class="about-details">
          <div v-for="detail in aboutDetails" :key="detail.label" class="about-detail">
            <span class="about-label">{{ detail.label }}</span>
            <span :class="{ 'about-monospace': detail.monospace }">{{ detail.value }}</span>
          </div>
        </q-card-section>
        <q-card-section v-if="availableVersion" class="about-update">
          <div class="text-subtitle1 text-weight-medium">Update available · {{ availableVersion }}</div>
          <div class="row q-gutter-x-md q-mt-xs">
            <a v-if="releaseNotesUrl" :href="releaseNotesUrl" target="_blank" rel="noopener noreferrer">Release notes</a>
            <a v-if="compareUrl" :href="compareUrl" target="_blank" rel="noopener noreferrer">Compare changes on GitHub</a>
          </div>
          <p class="q-mt-xs q-mb-none">Redeploy the updated image from your container host.</p>
        </q-card-section>
        <q-card-section v-if="aboutStatusMessage" class="q-pt-none text-caption">
          {{ aboutStatusMessage }}
        </q-card-section>
      </q-card>
    </q-dialog>

    <q-dialog v-model="showOnboardingPrompt">
      <q-card style="min-width: 320px; max-width: 480px">
        <q-card-section class="row items-center">
          <q-icon name="lightbulb" color="primary" size="36px" class="q-mr-md" />
          <div>
            <div class="text-h6">Welcome to Fuse Inventory</div>
            <div class="text-subtitle2 text-grey-7">Let us guide you through the first setup tasks.</div>
          </div>
        </q-card-section>
        <q-card-section>
          Your foundation is ready. Follow the interactive guide to create an application, add its
          first deployed instance, and inspect the resulting inventory.
        </q-card-section>
        <q-card-actions align="right">
          <q-btn flat label="Maybe later" color="primary" @click="onboardingStore.dismissBanner()" />
          <q-btn flat label="Open guide" color="primary" @click="handlePromptStart" />
        </q-card-actions>
      </q-card>
    </q-dialog>

  </q-layout>
</template>

<script setup lang="ts">
import { ref, nextTick, onMounted, onBeforeUnmount, computed, watch, useTemplateRef } from 'vue'
import { useQuery, useQueryClient } from '@tanstack/vue-query'
import { useRouter, useRoute } from 'vue-router'
import { integrationProviders, integrationRoutes } from './components/integrations/integrationProviders'
import { Notify, Dialog, useQuasar } from 'quasar'
import { useFuseStore } from './stores/FuseStore'
import LoginDialog from './components/security/LoginDialog.vue'
import { HealthCheckProvider, LoginSecurityUser, UpdateCheckStatus } from 'api/client'
import { Permission } from 'permissions'
import { getErrorMessage } from './utils/error'
import { useOnboardingStore } from './stores/OnboardingStore'
import { useOnboardingTour } from './composables/useOnboardingTour'
import CheatSheetDialog from './components/onboarding/CheatSheetDialog.vue'
import InitialSetupWizard from './components/onboarding/InitialSetupWizard.vue'
import InventoryNavigator from './components/InventoryNavigator.vue'
import LicenseChip from './components/license/LicenseChip.vue'
import { saveThemePreference } from './utils/themePreference'
import { useApplications } from './composables/useApplications'
import { useEnvironments } from './composables/useEnvironments'
import { useDataStores } from './composables/useDataStores'
import { useFuseClient } from './composables/useFuseClient'

const leftDrawerOpen = ref(false)
const quasar = useQuasar()
// A dialog locks body scrolling, during which QDrawer skips layout width changes.
const drawerBehavior = computed(() => quasar.screen.width <= 900 ? 'mobile' : 'desktop')
const navigationOverlay = computed(() => drawerBehavior.value === 'mobile' && leftDrawerOpen.value)
const primaryNavigation = useTemplateRef<HTMLElement>('primaryNavigation')
const navigationToggle = useTemplateRef('navigationToggle')

watch(navigationOverlay, open => {
  if (open) primaryNavigation.value?.querySelector<HTMLElement>('a[href]')?.focus()
  else if (!leftDrawerOpen.value) navigationToggle.value?.$el.focus({ preventScroll: true })
}, { flush: 'post' })

function keepDrawerFocus(event: KeyboardEvent) {
  const nav = primaryNavigation.value
  if (!navigationOverlay.value || !nav) return
  const stops = [...nav.querySelectorAll<HTMLElement>('a[href],button,[tabindex]')]
    .filter(el => el.tabIndex >= 0 && !el.matches(':disabled,[aria-disabled="true"]') && el.getClientRects().length)
  const first = stops[0]
  const last = stops.at(-1)
  if (!first || !last) return
  if (!nav.contains(document.activeElement) || document.activeElement === (event.shiftKey ? first : last)) {
    event.preventDefault()
    const target = event.shiftKey ? last : first
    target.focus()
  }
}

function dismissNavigation(event: KeyboardEvent) {
  if (!navigationOverlay.value) return
  event.preventDefault()
  leftDrawerOpen.value = false
}
const fuseStore = useFuseStore()
const router = useRouter()
const route = useRoute()
// QDrawer treats the lazy initial route resolving as a navigation. Keep an
// already open menu in place unless the user chose a different destination.
const firstPagePending = ref(!route.name)
if (firstPagePending.value) {
  const entry = router.options.history.location
  watch(() => route.name, () => {
    if (navigationOverlay.value && route.fullPath !== entry) leftDrawerOpen.value = false
    firstPagePending.value = false
  }, { once: true, flush: 'post' })
}

const editorRoutes = new Set(['applicationEdit', 'instanceEdit', 'accountEdit', 'accountCreate',
  'identityEdit', 'identityCreate', 'riskEdit', 'riskCreate'])
const pageKey = computed(() => {
  const name = String(route.name)
  // These pages keep local entries and polling state that belong to one viewer.
  if (['activities', 'auditLogs', 'systemLogs', 'home'].includes(name)) {
    return JSON.stringify([name, fuseStore.currentUser?.id])
  }
  // Provider pages own both their inspection state and request cancellation.
  // Dispose of both when switching connections, including browser Back and Forward.
  if (integrationProviders.some(provider => provider.route === name)) {
    return JSON.stringify([route.path, route.query?.connection, route.query?.kind])
  }
  if (editorRoutes.has(name) || integrationRoutes.has(name)) return route.path
  return undefined
})
const canExplore = computed(() => ['application', 'datastores', 'platforms', 'messagebrokers', 'externalresources',
  'accounts', 'identities', 'positions', 'risks', 'secretproviders'].some(key => fuseStore.hasPermission(key + ':read')))
const canSeeDiscovery = computed(() =>
  (fuseStore.hasPermission('integrationreviews:read') && fuseStore.hasPermission('integrationreviews:import')) ||
  (fuseStore.hasPermission('platforms:read') && fuseStore.hasPermission('application:read')))
const canSeeIntegrations = computed(() => fuseStore.hasPermission('integrationreviews:read') ||
  integrationProviders.some(p => fuseStore.hasPermission(p.permission + ':read')))
const focusedProvider = computed(() => route.query?.connection ?
  integrationProviders.find(p => p.route === route.name && p.key === route.query.kind) : undefined)
const onboardingStore = useOnboardingStore()
const { startTour } = useOnboardingTour()
const client = useFuseClient()

// Onboarding uses the page's query keys and retry policy. Fetch only after checking access.
const environmentsQuery = useEnvironments(false)
const dataStoresQuery = useDataStores(false)
const applicationsQuery = useApplications(false)
const queryCache = useQueryClient().getQueryCache()

function onboardingRead(key: string, load: () => Promise<unknown>) {
  // Active pages own their retry behaviour. Join an in-flight read or use
  // its settled result, including a failure the page is already showing.
  const current = queryCache.find({ queryKey: [key], exact: true })
  return current?.isActive() ? current.promise : load()
}

const canCheckInitialSetup = computed(() =>
  fuseStore.hasPermission(Permission.EnvironmentsCreate) &&
  fuseStore.hasPermission(Permission.EnvironmentsRead) &&
  fuseStore.hasPermission(Permission.DataStoresRead) &&
  fuseStore.hasPermission(Permission.ApplicationsRead)
)
const canSuggestFirstApplication = computed(() =>
  fuseStore.hasPermission(Permission.ApplicationsCreate) &&
  fuseStore.hasPermission(Permission.ApplicationsRead) &&
  !onboardingStore.hasCompletedTour && !onboardingStore.lastCompletedAt && !onboardingStore.dismissedBanner
)
const aboutDialogOpen = ref(false)
const aboutQuery = useQuery({
  queryKey: ['about'],
  queryFn: ({ signal }) => client.aboutGet(signal),
  staleTime: 60_000,
  refetchInterval: query => query.state.data?.updateStatus === UpdateCheckStatus.Checking ? 5_000 : 5 * 60_000
})
const availableVersion = computed(() => aboutQuery.data.value?.availableVersion)
const aboutLabel = computed(() => availableVersion.value
  ? `About Fuse Inventory, update available: ${availableVersion.value}`
  : 'About Fuse Inventory')
const repositoryUrl = 'https://github.com/lazerduck/fuse-inventory'
const releaseNotesUrl = computed(() => aboutQuery.data.value?.channel === 'release' && availableVersion.value
  ? `${repositoryUrl}/releases/tag/v${encodeURIComponent(availableVersion.value)}`
  : undefined)
const compareUrl = computed(() => {
  const build = aboutQuery.data.value
  if (!build?.availableVersion) return
  if (build.channel === 'release' && build.version) {
    return `${repositoryUrl}/compare/v${encodeURIComponent(build.version)}...v${encodeURIComponent(build.availableVersion)}`
  }
  const nextCommit = /-pre\.([0-9a-f]{7,40})$/i.exec(build.availableVersion)?.[1]
  if (build.channel === 'pre-release' && nextCommit && build.gitCommitId && /^[0-9a-f]{7,40}$/i.test(build.gitCommitId)) {
    return `${repositoryUrl}/compare/${build.gitCommitId}...${nextCommit}`
  }
})
const aboutStatusMessage = computed(() => {
  switch (aboutQuery.data.value?.updateStatus) {
    case UpdateCheckStatus.Current: return 'You’re up to date on this channel.'
    case UpdateCheckStatus.Checking: return 'Checking this channel for updates…'
    case UpdateCheckStatus.Unavailable: return 'The latest update check failed. Fuse will try again automatically.'
    default: return ''
  }
})
const aboutDetails = computed(() => {
  const about = aboutQuery.data.value
  if (!about) return []
  return [
    { label: 'Version', value: about.version || 'Unknown' },
    { label: 'Channel', value: about.channel || 'Unknown' },
    { label: 'Built', value: about.buildDate || 'Unknown' },
    { label: 'Commit', value: about.gitCommitIdShort || about.gitCommitId || 'Unknown', monospace: true }
  ]
})

const isIncompleteDataWarningEnabled = computed(() => fuseStore.appSettings?.incompleteDataWarningEnabled ?? false)

const healthMonitoringEnabled = computed(() =>
  !!fuseStore.appSettings && fuseStore.appSettings.healthCheckProvider !== HealthCheckProvider.None
)

function toggleTheme() {
  const useDarkTheme = !quasar.dark.isActive
  quasar.dark.set(useDarkTheme)
  saveThemePreference(useDarkTheme ? 'dark' : 'light')
}

watch(healthMonitoringEnabled, enabled => {
  if (!enabled && route.name === 'healthOverview') void router.replace({ name: 'home' })
})

const showInventoryNavigator = computed(() =>
  route.name === 'instanceEdit' || route.name === 'accountEdit'
)

const navigatorKind = computed(() => {
  if (route.name === 'instanceEdit') return 'applications'
  if (route.name === 'accountEdit') return 'accounts'
  return 'applications'
})

const showLoginDialog = ref(false)
const loginLoading = ref(false)
const loginError = ref<string | null>(null)
const showOnboardingPrompt = ref(false)
const showSetupWizard = ref(false)

function handleAuthInvalid() {
  fuseStore.invalidateAuth()
}

const cheatSheetDialog = computed({
  get: () => onboardingStore.showCheatSheet,
  set: (value: boolean) => onboardingStore.setCheatSheetVisible(value)
})

watch(
  () => onboardingStore.isTourActive,
  (isActive) => {
    if (isActive) {
      leftDrawerOpen.value = true
    }
    if (!isActive) {
      showOnboardingPrompt.value = false
    }
  }
)

watch(
  () => onboardingStore.dismissedBanner,
  (dismissed) => {
    if (dismissed) {
      showOnboardingPrompt.value = false
    }
  }
)

watch(
  () => onboardingStore.hasCompletedTour,
  (completed) => {
    if (completed) {
      showOnboardingPrompt.value = false
    }
  }
)

onMounted(async () => {
  window.addEventListener('fuse-auth-invalid', handleAuthInvalid)
  const onEntraError = () => { Notify.create({ type: 'negative', message: 'Microsoft sign-in could not be completed. Check the Entra configuration and account access, then try again.' }) }
  window.addEventListener('fuse-entra-error', onEntraError, { once: true })
  await fuseStore.initializeAuth()
  window.removeEventListener('fuse-entra-error', onEntraError)
  await onboardingStore.connectProgressUser(fuseStore.currentUser?.id ?? null)

  if (fuseStore.requireSetup) {
    await router.push({ name: 'security' })
    return
  }

  await evaluateOnboardingPrompt()
})

watch(
  () => fuseStore.requireSetup,
  (requiresSetup, previouslyRequired) => {
    if (previouslyRequired && !requiresSetup) {
      void evaluateOnboardingPrompt()
    }
  }
)

watch(
  () => fuseStore.isLoggedIn,
  (isLoggedIn) => {
    if (isLoggedIn && !fuseStore.requireSetup) {
      void evaluateOnboardingPrompt()
    }
  }
)

watch(
  () => fuseStore.currentUser?.id ?? null,
  (userId) => {
    void onboardingStore.connectProgressUser(userId)
  }
)

onBeforeUnmount(() => {
  window.removeEventListener('fuse-auth-invalid', handleAuthInvalid)
})

async function evaluateOnboardingPrompt() {
  showSetupWizard.value = false
  showOnboardingPrompt.value = false
  // Let the lazy route subscribe first. A shared request can fail before
  // the dashboard mounts, leaving it unaware that a retry is in progress.
  await router.isReady()
  await nextTick()
  if (fuseStore.requireSetup || (!canCheckInitialSetup.value && !canSuggestFirstApplication.value)) return

  const requests = [onboardingRead('applications', applicationsQuery.refetch)]
  if (canCheckInitialSetup.value) {
    requests.push(
      onboardingRead('environments', environmentsQuery.refetch),
      onboardingRead('dataStores', dataStoresQuery.refetch)
    )
  }
  await Promise.allSettled(requests)

  const environmentCount = environmentsQuery.data.value?.length ?? 0
  const dataStoreCount = dataStoresQuery.data.value?.length ?? 0
  const applicationCount = applicationsQuery.data.value?.length ?? 0
  const totalResources = environmentCount + dataStoreCount + applicationCount

  if (
    canCheckInitialSetup.value &&
    environmentsQuery.isSuccess.value && dataStoresQuery.isSuccess.value && applicationsQuery.isSuccess.value &&
    environmentCount === 0 &&
    totalResources === 0
  ) {
    showSetupWizard.value = true
    showOnboardingPrompt.value = false
    return
  }

  showSetupWizard.value = false
  if (
    canSuggestFirstApplication.value && applicationsQuery.isSuccess.value && applicationCount === 0
  ) {
    showOnboardingPrompt.value = true
  }
}

function handleEnvironmentCreated() {
  showSetupWizard.value = false
  onboardingStore.setGuideStepCompleted('first-app-environment', true)
  onboardingStore.selectGuide('first-application')
}

function handleAuthClick() {
  if (fuseStore.isLoggedIn) {
    // Show logout confirmation
    Dialog.create({
      title: 'Logout',
      message: `Are you sure you want to logout?`,
      cancel: true,
      persistent: true
    }).onOk(async () => {
      try {
        await fuseStore.logout()
        Notify.create({ type: 'positive', message: 'Logged out successfully' })
      } catch (err) {
        Notify.create({ type: 'negative', message: getErrorMessage(err, 'Failed to logout') })
      }
    })
  } else {
    // Show login dialog
    loginError.value = null
    showLoginDialog.value = true
  }
}

async function handleLogin(credentials: { userName: string; password: string }) {
  loginLoading.value = true
  loginError.value = null

  try {
    const payload = Object.assign(new LoginSecurityUser(), {
      userName: credentials.userName,
      password: credentials.password
    })
    await fuseStore.login(payload)
    showLoginDialog.value = false
    Notify.create({ type: 'positive', message: `Welcome back, ${fuseStore.userName}!` })
    await evaluateOnboardingPrompt()
  } catch (err) {
    loginError.value = getErrorMessage(err, 'Login failed')
  } finally {
    loginLoading.value = false
  }
}

async function handleStartTour() {
  try {
    leftDrawerOpen.value = true
    const started = await startTour()

    if (!started) {
      Notify.create({ type: 'info', message: 'All onboarding steps are already complete.' })
    }
  } catch (error) {
    Notify.create({ type: 'negative', message: getErrorMessage(error, 'Unable to start tour') })
  }
}

function handlePromptStart() {
  showOnboardingPrompt.value = false
  void handleStartTour()
}

function handleOpenCheatSheet() {
  onboardingStore.selectGuide(null)
}

function handleResetOnboarding() {
  Dialog.create({
    title: 'Reset onboarding',
    message: 'This will clear your onboarding progress. Continue?',
    cancel: true,
    persistent: true
  }).onOk(() => {
    onboardingStore.reset()
    Notify.create({ type: 'positive', message: 'Onboarding progress reset' })
    void evaluateOnboardingPrompt()
  })
}
</script>

<style>
body {
  margin: 0;
  font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Oxygen, Ubuntu, Cantarell, sans-serif;
}

* {
  box-sizing: border-box;
}

h1 {
  margin-top: 0.15rem;
  margin-bottom: 0.15rem;
}

.app-nav {
  background: var(--fuse-card-bg);
}

.about-dialog {
  width: min(460px, calc(100vw - 32px));
}

.about-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  padding: 16px 16px 8px 20px;
}

.about-details {
  display: grid;
  gap: 8px;
  padding: 8px 20px 20px;
}

.about-detail {
  display: grid;
  grid-template-columns: 72px minmax(0, 1fr);
  gap: 12px;
  align-items: baseline;
  min-width: 0;
}

.about-update {
  border-top: 1px solid var(--fuse-panel-border);
  overflow-wrap: anywhere;
}

.about-update a { color: var(--q-primary); }

.about-label {
  color: var(--fuse-text-muted);
  font-size: 0.8rem;
}

.about-state {
  min-height: 130px;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  text-align: center;
}

.about-monospace {
  font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
  overflow-wrap: anywhere;
}

/* Navigation shares a single accent; status colours belong to the content. */
.app-header { background: var(--fuse-card-bg); color: var(--fuse-text); border-bottom: 1px solid var(--fuse-panel-border); }
.app-header .q-toolbar { min-height: 68px; gap: 8px; padding: 0 20px; }
.app-header .app-inventory-nav { min-width: 0; flex-wrap: nowrap; }
.app-header .app-inventory-nav .navigator-select { min-width: 0; width: clamp(150px, 15vw, 260px); }
.app-brand { display: flex; align-items: center; flex-shrink: 0; }
.app-brand img { display: block; object-fit: contain; }
.nav-list { padding: 16px 12px; }
.nav-list .q-item { border-radius: 4px; min-height: 42px; }
.nav-list .q-item__section--avatar { min-width: 34px; color: var(--fuse-text-muted); }
.integration-list-back { padding: 1rem clamp(1rem, 3vw, 2.5rem) 0; }
.nav-group { margin-bottom: 8px; }
.nav-group > .q-expansion-item__container > .q-item { font-size: 12px; font-weight: 700; letter-spacing: .04em; }
.nav-group .q-expansion-item__content .q-item { margin-top: 2px; font-size: 13px; padding-left: 20px; }
.nav-list .nav-active { color: var(--fuse-text); background: var(--fuse-accent-soft); box-shadow: inset 3px 0 var(--q-primary); font-weight: 600; }
.nav-list .nav-active .q-item__section--avatar { color: var(--q-primary); }
@media (min-width: 961px) and (max-width: 1120px) {
  .app-header .q-toolbar { padding-inline: 12px; gap: 4px; }
  .app-header .app-inventory-nav { margin-right: 4px; }
}
@media (max-width: 960px) {
  .app-header .q-toolbar { flex-wrap: wrap; }
  .app-inventory-nav { order: 2; flex-basis: 100%; margin: 0 0 8px; }
  .app-inventory-nav .navigator-select { flex: 1; }
}
@media (max-width: 600px) {
  .app-header .q-toolbar { padding: 0 8px; gap: 2px; }
  /* Reserve room for the six toolbar buttons and license chip on narrow phones. */
  .app-brand img { width: clamp(72px, 100vw - 282px, 104px); height: 52px; }
  .app-header .license-status-label { display: none; }
  .app-header .license-chip { padding: 0 6px; margin: 0 2px; }
  .app-header .license-chip .q-chip__icon { margin: 0; }
}
@media (max-width: 354px) {
  .app-header .q-toolbar { padding-inline: 4px; gap: 0; }
  .app-brand img { width: 62px; }
}
</style>
