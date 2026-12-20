import { Permission } from 'permissions'
import { computed } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import { HealthCheckProvider } from 'api/client'
import { useFuseClient } from './useFuseClient'
import { useFuseStore } from '../stores/FuseStore'

export function useHealthMonitoring() {
  const client = useFuseClient()
  const store = useFuseStore()
  const provider = computed(() => store.appSettings?.healthCheckProvider ?? HealthCheckProvider.None)
  const enabled = computed(() => provider.value !== HealthCheckProvider.None && store.hasPermission(Permission.ApplicationsRead))
  const query = useQuery({
    queryKey: computed(() => ['health-monitoring', provider.value]),
    queryFn: ({ signal }) => client.healthMonitoringOverview(signal),
    enabled,
    refetchInterval: 60_000,
    retry: false
  })

  // Vue Query retains prior data on refetch failure. Do not advertise that observation as current.
  const current = computed(() => {
    const result = query.data.value
    return enabled.value && query.isSuccess.value && result?.providerAvailable && result.provider === provider.value
      ? result : undefined
  })
  return { ...query, current }
}
