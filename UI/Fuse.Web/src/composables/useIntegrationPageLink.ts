import { computed, useTemplateRef, watch, type Ref } from 'vue'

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
  return computed(() => link.connectionId
    ? rows.value.filter(row => row.id === link.connectionId)
    : rows.value)
}

/** A long list can push new inspection results several screens below the action. */
export function useInspectionHeading() {
  const heading = useTemplateRef<HTMLElement>('inspectionHeading')
  watch(heading, element => {
    if (!element) return
    element.focus({ preventScroll: true })
    const bounds = element.getBoundingClientRect()
    if (bounds.top < 80 || bounds.bottom > window.innerHeight) {
      element.scrollIntoView({ block: 'center' })
    }
  }, { flush: 'post' })
}
