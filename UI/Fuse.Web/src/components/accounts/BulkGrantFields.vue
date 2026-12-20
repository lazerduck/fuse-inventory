<template>
  <div class="grant-fields">
    <q-input v-model="fields.databases" outlined type="textarea" rows="3" label="Databases"
      placeholder="Orders&#10;Reporting" hide-bottom-space />
    <div class="muted">One database per line. Match each name exactly.{{ sql ? ' Grants cover the whole database.' : '' }}</div>
    <q-input v-if="!sql || fields.schema" v-model="fields.schema" dense outlined label="Schema (optional)"
      :error="sql && !!fields.schema" error-message="Clear the schema to add whole-database SQL Server grants." hide-bottom-space />
    <div>
      <div id="privileges-label" class="text-weight-medium">Privileges for each database</div>
      <div class="privileges" role="group" aria-labelledby="privileges-label">
        <q-checkbox v-for="p in Object.values(Privilege)" :key="p" v-model="fields.privileges" :val="p" :label="p" />
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { Privilege } from 'api/client'
import type { GrantFields } from './bulkAccounts'

defineProps<{ sql: boolean }>()
const fields = defineModel<GrantFields>({ required: true })
</script>

<style scoped>
.grant-fields { display: grid; gap: 16px; }
.muted { color: var(--fuse-text-muted); font-size: 13px; margin-top: -8px; }
.privileges { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(140px, 100%), 1fr)); margin: 4px 0 0 -8px; }
@media (max-width: 480px) { .privileges { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
</style>
