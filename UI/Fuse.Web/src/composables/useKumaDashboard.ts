import { computed, type Ref } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import { Permission } from 'permissions'
import { ApiException, type HealthStatusResponse, MonitorStatus } from 'api/client'
import { useFuseStore } from '../stores/FuseStore'
import { useFuseClient } from './useFuseClient'

export interface ServiceHealthEntry {
  applicationId: string
  applicationName: string
  instanceId: string
  environmentId: string | null
  platformId: string | null
  healthUri: string
  health: HealthStatusResponse | null
  unavailable: boolean
}

export interface UseKumaDashboardOptions {
  environmentIds?: Ref<string[]>
  platformIds?: Ref<string[]>
}

export function useKumaDashboard(options?: UseKumaDashboardOptions) {
  const client = useFuseClient()
  const store = useFuseStore()
  const canRead = computed(() => store.hasPermission(Permission.ApplicationsRead))
  const canReadIntegrations = computed(() => store.hasPermission('kumaintegrations:read'))

  const query = useQuery({
    queryKey: computed(() => [
      'kumaDashboard', canReadIntegrations.value,
      options?.environmentIds?.value ?? [], options?.platformIds?.value ?? []
    ]),
    enabled: canRead,
    queryFn: async ({ signal }) => {
      // Refresh the inventory along with its observations. A failed source must
      // not be interpreted as an empty set of integrations or applications.
      const environments = options?.environmentIds?.value ?? []
      const platforms = options?.platformIds?.value ?? []
      const entries: ServiceHealthEntry[] = []
      if (canReadIntegrations.value && (await client.kumaIntegrationAll(signal)).length === 0)
        return { unconfigured: true, entries }

      for (const app of await client.applicationAll(signal)) {
        for (const instance of app.instances ?? []) {
          if (!app.id || !instance.id || !instance.healthUri) continue
          if (environments.length && (!instance.environmentId || !environments.includes(instance.environmentId))) continue
          if (platforms.length && (!instance.platformId || !platforms.includes(instance.platformId))) continue
          entries.push({
            applicationId: app.id,
            applicationName: app.name ?? '',
            instanceId: instance.id,
            environmentId: instance.environmentId ?? null,
            platformId: instance.platformId ?? null,
            healthUri: instance.healthUri,
            health: null,
            unavailable: false
          })
        }
      }

      // Retain inventory order while bounding concurrent requests on large installations.
      const batchSize = 6
      for (let i = 0; i < entries.length; i += batchSize) {
        signal.throwIfAborted()
        await Promise.all(entries.slice(i, i + batchSize).map(async entry => {
          try {
            entry.health = await client.health(entry.applicationId, entry.instanceId, signal)
          } catch (error) {
            if (signal.aborted) throw error
            // The API uses 404 when no observation has arrived for this instance.
            entry.unavailable = !(error instanceof ApiException && error.status === 404)
          }
        }))
      }
      return { unconfigured: false, entries }
    },
    refetchInterval: 20_000,
    retry: false
  })

  const current = computed(() => canRead.value && query.isSuccess.value ? query.data.value : undefined)
  const services = computed(() => current.value?.entries ?? [])
  const statusCounts = computed(() => {
    const entries = services.value
    const up = entries.filter(e => e.health?.status === MonitorStatus.Up).length
    const down = entries.filter(e => e.health?.status === MonitorStatus.Down).length
    const pending = entries.filter(e => e.health?.status === MonitorStatus.Pending).length
    const maintenance = entries.filter(e => e.health?.status === MonitorStatus.Maintenance).length
    return { up, down, pending, maintenance, unknown: entries.length - up - down - pending - maintenance }
  })

  return {
    services,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    isError: query.isError,
    refetch: query.refetch,
    unconfigured: computed(() => current.value?.unconfigured),
    partialFailure: computed(() => services.value.some(entry => entry.unavailable)),
    statusCounts
  }
}
