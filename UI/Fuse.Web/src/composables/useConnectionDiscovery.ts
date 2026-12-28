import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue'
import { useQuery } from '@tanstack/vue-query'
import type { ReviewSource } from 'api/client'
import { canInspect, discoveryRows, sourceName, type ScanResult } from '../utils/discovery'
import { useFuseStore } from '../stores/FuseStore'
import { useFuseClient } from './useFuseClient'

export function useConnectionDiscovery() {
  const store = useFuseStore()
  const client = useFuseClient()
  const catalog = useQuery({
    queryKey: computed(() => ['discovery', store.currentUser?.id, store.isAdmin, store.userPermissions, store.posturePermissions]),
    queryFn: ({ signal }) => client.reviewsCatalog(signal),
    gcTime: 0, retry: 1, refetchOnWindowFocus: false
  })
  const sources = computed(() => (catalog.data.value ?? []).flatMap(c => c.sources ?? [])
    .filter(source => canInspect(source, store.hasPermission))
    .sort((a, b) => sourceName(a).localeCompare(sourceName(b))))
  const selected = ref<string>('')
  const targets = computed(() => sources.value.filter(s => !selected.value || s.id === selected.value))
  const results = shallowRef<ScanResult[]>([])
  const rows = computed(() => discoveryRows(results.value))
  const progress = ref('')
  const cancelled = ref(false)
  let controller: AbortController | undefined
  function cancel() {
    controller?.abort()
    controller = undefined
    progress.value = ''
    cancelled.value = true
  }
  function reset() {
    cancel()
    cancelled.value = false
    results.value = []
  }
  onBeforeUnmount(cancel)
  watch([selected, sources], reset)

  async function inspect(single?: ReviewSource) {
    if (controller) return
    const batch = single ? [single] : targets.value
    if (!single) results.value = []
    cancelled.value = false
    controller = new AbortController()
    const signal = controller.signal
    for (const [index, source] of batch.entries()) {
      progress.value = 'Inspecting ' + source.name + ' · ' + (index + 1) + ' of ' + batch.length
      const result: ScanResult = { source }
      try {
        const report = await client.discoveryCompare(source.provider!, source.id!, signal)
        if (!report?.coverage) throw new Error()
        result.report = report
      } catch (e) {
        result.error = (e as { status?: number })?.status === 403 ? 'Access changed. Refresh connections.' : 'Inspection failed.'
      }
      if (signal.aborted) return
      // Replace just one source after an import. Do not silently mix stale results with a failed retry.
      results.value = [...results.value.filter(r => r.source.id !== source.id), result]
        .sort((a, b) => sourceName(a.source).localeCompare(sourceName(b.source)))
    }
    progress.value = ''
    controller = undefined
  }
  return { loading: catalog.isPending, failed: catalog.isError, refresh: catalog.refetch, selected,
    sources, targets, results, rows, progress, cancelled, inspect, cancel }
}
