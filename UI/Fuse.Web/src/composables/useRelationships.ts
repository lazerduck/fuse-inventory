import { computed } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import { useFuseClient } from './useFuseClient'
import { useFuseStore } from '../stores/FuseStore'

export function useRelationships() {
  const client = useFuseClient()
  const store = useFuseStore()
  return useQuery({
    queryKey: computed(() => ['relationships', store.currentUser?.id, store.isAdmin, store.userPermissions, store.posturePermissions]),
    queryFn: async ({ signal }) => {
      const map = await client.inventoryRelationships(signal)
      if (!map?.resources || !map.links || !map.readableKinds) throw new Error('Inventory relationships are unavailable.')
      return map
    },
    gcTime: 0,
    retry: 1
  })
}
