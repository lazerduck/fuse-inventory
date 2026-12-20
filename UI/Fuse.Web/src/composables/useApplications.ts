import { computed, toValue, type MaybeRefOrGetter } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import { useFuseClient } from './useFuseClient'

export function useApplications(enabled: MaybeRefOrGetter<boolean> = true) {
  const client = useFuseClient()

  return useQuery({
    queryKey: ['applications'],
    enabled: computed(() => toValue(enabled)),
    queryFn: () => client.applicationAll()
  })
}
