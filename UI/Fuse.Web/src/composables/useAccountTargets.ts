import { computed } from 'vue'
import { Permission } from 'permissions'
import { useFuseStore } from '../stores/FuseStore'
import { TargetKind, type IAccount } from 'api/client'
import { useApplications } from './useApplications'
import { useDataStores } from './useDataStores'
import { useMessageBrokers } from './useMessageBrokers'
import { useExternalResources } from './useExternalResources'
import { useEnvironments } from './useEnvironments'

export interface AccountTarget {
  id: string
  label: string
  kind: TargetKind
  description: string
  storeKind?: string
}

// Use the same names in the account table, the target picker and the final review.
export function useAccountTargets() {
  const store = useFuseStore()
  const apps = useApplications(() => store.hasPermission(Permission.ApplicationsRead))
  const stores = useDataStores(() => store.hasPermission(Permission.DataStoresRead))
  const brokers = useMessageBrokers(() => store.hasPermission(Permission.MessageBrokersRead))
  const external = useExternalResources(() => store.hasPermission(Permission.ExternalResourcesRead))
  const envs = useEnvironments(() => store.hasPermission(Permission.EnvironmentsRead))
  const targets = computed<AccountTarget[]>(() => {
    function name(resource: string | undefined, id?: string) {
      return [resource, id && (envs.lookup.value[id] ?? 'Unknown environment')].filter(Boolean).join(' — ')
    }
    return [
      ...(apps.data.value ?? []).flatMap(app => (app.instances ?? []).map(i => ({
        id: i.id!, kind: TargetKind.Application, label: name(app.name, i.environmentId), description: 'Application'
      }))),
      ...(stores.data.value ?? []).map(d => ({
        id: d.id!, kind: TargetKind.DataStore, label: name(d.name, d.environmentId), description: d.kind || 'Data store', storeKind: d.kind
      })),
      ...(brokers.data.value ?? []).map(b => ({
        id: b.id!, kind: TargetKind.MessageBroker, label: name(b.name, b.environmentId), description: b.kind || 'Message broker'
      })),
      ...(external.data.value ?? []).map(e => ({
        id: e.id!, kind: TargetKind.External, label: e.name ?? 'External resource', description: 'External resource'
      }))
    ].filter(t => !!t.id).sort((a, b) => a.label.localeCompare(b.label))
  })
  const lookup = computed(() => new Map(targets.value.map(t => [t.id, t])))
  function resolveTargetName(account: IAccount) {
    if (!account.targetId) return '—'
    const legacy = account.targetKind === TargetKind.Application
      ? apps.data.value?.find(a => a.id === account.targetId)?.name : undefined
    return lookup.value.get(account.targetId)?.label ?? legacy ?? 'Unavailable target'
  }
  return { targets, lookup, resolveTargetName, queries: [apps, stores, brokers, external, envs] }
}
