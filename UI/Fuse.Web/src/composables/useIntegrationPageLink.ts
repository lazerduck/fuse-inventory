import { computed, watch, type Ref } from 'vue'

export interface IntegrationPageLink {
  setupProvider?: string
  connectionId?: string
  connectionKind?: string
  initialBrokerId?: string
}

/** Direct links from the Integrations page reuse each provider's connection list and create form. */
export function useIntegrationPageLink<T extends { id?: string }>(link: IntegrationPageLink,
  rows: Readonly<Ref<T[]>>, canCreate: () => boolean, open: (provider: string) => void) {
  watch(() => canCreate() && link.setupProvider, provider => {
    if (provider) open(provider)
  }, { immediate: true })
  return computed(() => {
    const selected = link.connectionId && rows.value.find(row => row.id === link.connectionId)
    return selected ? [selected] : rows.value
  })
}
