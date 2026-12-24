import { computed, toValue, type MaybeRefOrGetter } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import { useFuseClient } from './useFuseClient'

export function useMessageBrokers(enabled: MaybeRefOrGetter<boolean> = true) {
  const client = useFuseClient()

  return useQuery({
    queryKey: ['messageBrokers'],
    enabled: computed(() => toValue(enabled)),
    queryFn: () => client.messageBrokerAll()
  })
}
