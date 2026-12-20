import { computed, onBeforeUnmount, ref, toValue, watch, type MaybeRefOrGetter } from 'vue'
import type { InstanceAccessRow } from '../api/client'
import { reviewError } from '../components/integrations/reviewDisplay'
import { useFuseStore } from '../stores/FuseStore'
import { useFuseClient } from './useFuseClient'

export function useInstanceAccess(applicationId: MaybeRefOrGetter<string | undefined>, instanceId: MaybeRefOrGetter<string | undefined>,
  hasDependencies: MaybeRefOrGetter<boolean>) {
  const client = useFuseClient()
  const store = useFuseStore()
  const rows = ref<InstanceAccessRow[]>([])
  const loading = ref(false)
  const loaded = ref(false)
  const error = ref('')
  const refreshing = ref<string>()
  const failedReview = ref<string>()
  const canRead = computed(() => store.hasPermission('application:read'))
  const visible = computed(() => canRead.value && (rows.value.length > 0 || !!error.value))
  let pending: AbortController | undefined

  async function load(reviewId?: string) {
    pending?.abort()
    const app = toValue(applicationId)
    const instance = toValue(instanceId)
    if (!canRead.value || !app || !instance) return
    if (!toValue(hasDependencies)) {
      loaded.value = true
      return
    }
    pending = new AbortController()
    const { signal } = pending
    error.value = ''
    failedReview.value = undefined
    loading.value = !reviewId
    refreshing.value = reviewId
    let retryReview = reviewId
    try {
      if (reviewId) {
        await client.reviewsRefresh(reviewId, signal)
        retryReview = undefined
      }
      if (signal.aborted) return
      const result = await client.instanceAccessGet(app, instance, signal)
      if (!signal.aborted) {
        rows.value = result.rows ?? []
        loaded.value = true
      }
    } catch (e) {
      if (!signal.aborted) {
        error.value = reviewError(e)
        failedReview.value = retryReview
      }
    } finally {
      if (!signal.aborted) {
        loading.value = false
        refreshing.value = undefined
      }
    }
  }

  watch(() => [toValue(applicationId), toValue(instanceId), toValue(hasDependencies), canRead.value, store.currentUser,
    store.userPermissions, store.posturePermissions], () => {
    pending?.abort()
    rows.value = []
    error.value = ''
    loaded.value = false
    loading.value = false
    refreshing.value = undefined
    failedReview.value = undefined
    void load()
  }, { immediate: true, deep: true })
  onBeforeUnmount(() => pending?.abort())
  return { rows, loading, loaded, error, refreshing, failedReview, visible, load }
}
