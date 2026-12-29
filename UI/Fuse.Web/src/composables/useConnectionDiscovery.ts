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
  const checks = useInspections()
  watch([selected, sources], checks.reset)
  const inspect = (single?: ReviewSource) => checks.inspect(single ? [single] : targets.value, !!single)
  return { ...checks, loading: catalog.isPending, failed: catalog.isError, refresh: catalog.refetch, selected,
    sources, targets, inspect }
}

// Keep the results local to the open view and discard outstanding reads on navigation.
export function useInspections() {
  const client = useFuseClient()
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

  async function inspect(batch: ReviewSource[], keepOthers = false) {
    if (controller) return
    if (!keepOthers) results.value = []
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
      results.value = [...results.value.filter(r => r.source.id !== source.id || r.source.provider !== source.provider), result]
        .sort((a, b) => sourceName(a.source).localeCompare(sourceName(b.source)))
    }
    progress.value = ''
    controller = undefined
  }
  return { results, rows, progress, cancelled, inspect, cancel, reset }
}
