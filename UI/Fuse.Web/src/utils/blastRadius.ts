import type { Application, ApplicationInstance, DataStore } from 'api/client'

export type ResourceKind = 'Application' | 'DataStore' | 'External' | 'MessageBroker' | 'Platform'

interface Failure {
  kind: ResourceKind
  id: string
  name: string
}

type Reasons = Map<string, Set<string>>

function addReason(reasons: Reasons, id: string, reason: string) {
  const list = reasons.get(id) ?? new Set<string>()
  list.add(reason)
  reasons.set(id, list)
}

export function calculateBlastRadius(
  failure: Failure,
  applications: Application[],
  stores: DataStore[],
  environments: Record<string, string>
) {
  const instances = new Map<string, { app: Application; instance: ApplicationInstance }>()
  const hostedStores = new Map<string, string>()
  const dependents = new Map<string, Set<string>>()
  const direct: Reasons = new Map()
  const indirect: Reasons = new Map()

  if (failure.kind === 'Platform') {
    for (const store of stores) {
      if (store.id && store.platformId === failure.id) hostedStores.set(store.id, store.name ?? store.id)
    }
  }

  for (const app of applications) {
    for (const instance of app.instances ?? []) {
      const id = instance.id
      // Never report the failure origin itself, even through a dependency cycle.
      if (!id || (failure.kind === 'Application' && id === failure.id)) continue
      instances.set(id, { app, instance })
      if (failure.kind === 'Platform' && instance.platformId === failure.id) {
        addReason(direct, id, 'Hosted on platform "' + failure.name + '"')
      }
      for (const dep of instance.dependencies ?? []) {
        if (!dep.targetId) continue
        if (dep.targetKind === failure.kind && dep.targetId === failure.id) {
          addReason(direct, id, 'Relies on ' + failure.name)
        }
        if (dep.targetKind === 'DataStore' && hostedStores.has(dep.targetId)) {
          addReason(indirect, id, 'Relies on ' + hostedStores.get(dep.targetId) + ', hosted on ' + failure.name)
        }
        if (dep.targetKind === 'Application') {
          const children = dependents.get(dep.targetId) ?? new Set<string>()
          children.add(id)
          dependents.set(dep.targetId, children)
        }
      }
    }
  }

  // Keep both explanations for an instance hosted on the failed platform
  // that also consumes one of its stores. Count the instance only once.
  for (const id of direct.keys()) {
    for (const reason of indirect.get(id) ?? []) addReason(direct, id, reason)
    indirect.delete(id)
  }
  const queue = [...direct.keys(), ...indirect.keys()]
  for (let index = 0; index < queue.length; index++) {
    const current = queue[index]!
    const parent = instances.get(current)!
    for (const id of dependents.get(current) ?? []) {
      if (direct.has(id) || indirect.has(id)) continue
      const env = environments[parent.instance.environmentId ?? ''] ?? '?'
      addReason(indirect, id, 'Relies on ' + (parent.app.name ?? current) + ' — ' + env + ', which is affected')
      queue.push(id)
    }
  }

  function items(affected: Reasons) {
    return Array.from(affected, ([instanceId, reasons]) => {
      const { app, instance } = instances.get(instanceId)!
      return {
        instanceId, appId: app.id ?? '', appName: app.name ?? instanceId,
        envName: environments[instance.environmentId ?? ''] ?? '—',
        reasons: [...reasons]
      }
    }).sort((a, b) => a.appName.localeCompare(b.appName))
  }

  return {
    failedResourceName: failure.name,
    directlyAffected: items(direct),
    indirectlyAffected: items(indirect),
    total: direct.size + indirect.size
  }
}
