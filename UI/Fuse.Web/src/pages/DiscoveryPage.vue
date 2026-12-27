<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Discovery</h1>
        <p class="subtitle">Compare live observations with inventory and review changes before saving.</p>
      </div>
      <q-btn v-if="canInspect" flat no-caps icon="cloud_sync" label="Manage connections" :to="{ name: 'integrations' }" />
    </div>
    <ConnectionDiscovery v-if="canInspect" :key="viewer" />
    <p v-else role="status">You need permission to read and import integration reviews to inspect connections.</p>
  </div>
</template>
<script setup lang="ts">
import { computed } from 'vue'
import { useFuseStore } from '../stores/FuseStore'
import ConnectionDiscovery from '../components/discovery/ConnectionDiscovery.vue'

const store = useFuseStore()
const canInspect = computed(() => store.hasPermission('integrationreviews:read') && store.hasPermission('integrationreviews:import'))
const viewer = computed(() => JSON.stringify([store.currentUser?.id, store.isAdmin, store.userPermissions, store.posturePermissions]))
</script>
<style scoped>
@import '../styles/pages.css';
</style>
