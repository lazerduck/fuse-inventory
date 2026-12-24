import { useRoute, useRouter, type HistoryState } from 'vue-router'

export type GapTarget = { applicationId: string; instanceId?: string; fields: string[] }

// Keep only identifiers and field keys in this history entry. Direct links still open
// ordinary editors, without inheriting a previous search or any values from a draft.
export function gapEditor(queue: GapTarget[], index: number, origin: 'applications' | 'documentationCompleteness' = 'documentationCompleteness') {
  const { applicationId, instanceId } = queue[index]!
  const state = { gapQueue: queue, gapIndex: index, gapOrigin: origin }
  return instanceId
    ? { name: 'instanceEdit', params: { applicationId, instanceId }, state }
    : { name: 'applicationEdit', params: { id: applicationId }, state }
}

export function useGapWorklist() {
  const router = useRouter()
  const route = useRoute()
  const { gapQueue, gapIndex, gapOrigin }: HistoryState = window.history.state ?? {}
  if (!Array.isArray(gapQueue) || typeof gapIndex !== 'number') return
  const queue = gapQueue as GapTarget[]
  const current = queue[gapIndex]
  if (!current || current.applicationId !== (route.params.applicationId ?? route.params.id) ||
      current.instanceId !== route.params.instanceId || !Array.isArray(current.fields)) return
  const next = queue[gapIndex + 1]
  const origin = gapOrigin === 'applications' ? 'applications' : 'documentationCompleteness'

  function returnToList(advance = false) {
    const target = advance && next ? next : current!
    void router.push({
      name: origin,
      state: origin === 'applications' ? { focusWarning: target.applicationId } :
        { focusGap: target.instanceId ?? target.applicationId, gapPosition: gapIndex }
    })
  }
  return {
    backLabel: origin === 'applications' ? 'Back to applications' : 'Back to documentation gaps',
    fields: current.fields,
    position: (gapIndex + 1) + ' of ' + queue.length,
    hasNext: !!next,
    returnToList,
    advance: () => next ? router.push(gapEditor(queue, gapIndex + 1, origin)) : returnToList(true)
  }
}
