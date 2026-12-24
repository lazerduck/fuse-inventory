import { computed, toValue, type MaybeRefOrGetter } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import { useFuseClient } from './useFuseClient'

export function useIdentities(enabled: MaybeRefOrGetter<boolean> = true) {
  const client = useFuseClient()

  return useQuery({
    queryKey: ['identities'],
    enabled: computed(() => toValue(enabled)),
    queryFn: () => client.identityAll()
  })
}
