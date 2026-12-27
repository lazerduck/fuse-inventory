<template>
  <div class="page-container">
    <div class="page-header">
      <div>
        <h1>Relationships</h1>
        <p class="subtitle">Follow a resource to its callers, infrastructure, access and owners.</p>
      </div>
    </div>
    <RelationshipExplorer />
  </div>
</template>
<script setup lang="ts">
import RelationshipExplorer from '../components/relationships/RelationshipExplorer.vue'
</script>
<style scoped>
@import '../styles/pages.css';
</style>
