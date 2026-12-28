import { RelationshipType, ResourceType, type ApplicationInstanceDependency, type IRelationshipMap } from '../api/client'
import { dependencyKey } from './dependencyIntent'

export type GraphResourceKind = 'Application' | 'DataStore' | 'External' | 'MessageBroker'
export interface GraphResourceNode {
  id: string
  entityId: string
  kind: GraphResourceKind
  name: string
  environmentId?: string
  environmentName?: string
  applicationId?: string
  owner?: string
  version?: string
  description?: string
  platformId?: string
  platformName?: string
  boundary?: boolean
}
export interface GraphDependencyEdge {
  id: string
  dependencyId: string
  source: string
  target: string
  applicationId: string
  instanceId: string
  dependency: ApplicationInstanceDependency
  channelName?: string
  channelKey?: string
  resolvedFromApplication?: boolean
}
export interface GraphModel { nodes: GraphResourceNode[]; edges: GraphDependencyEdge[]; warnings: string[] }
export interface GraphFocus { nodeIds: Set<string>; edgeIds: Set<string> }
export type GraphDirection = 'dependencies' | 'dependents' | 'both'
export type GraphDepth = 1 | 2 | 'full'
export interface GraphTraversalOptions { direction: GraphDirection; depth: GraphDepth }

// Only the four dependency targets belong on this canvas. The explorer uses the full map.
const graphKinds: Partial<Record<ResourceType, GraphResourceKind>> = {
  Instance: 'Application', DataStore: 'DataStore', MessageBroker: 'MessageBroker', External: 'External'
}
export function buildInventoryGraph(input?: IRelationshipMap): GraphModel {
  const resources = new Map((input?.resources ?? []).map(node => [node.key, node]))
  const hosts = new Map((input?.links ?? []).filter(l => l.type === RelationshipType.HostedOn)
    .map(l => [l.source, resources.get(l.target)]))
  const subscriptions = new Map((input?.links ?? []).filter(l => l.type === RelationshipType.ConsumesVia && resources.has(l.target))
    .map(l => [dependencyKey(l), l.target]))
  const nodes: GraphResourceNode[] = []
  const edges: GraphDependencyEdge[] = []
  for (const n of resources.values()) {
    const kind = n.kind && graphKinds[n.kind]
    if (!kind || !n.id || !n.key) continue
    const platform = hosts.get(n.key)
    nodes.push({ id: n.key, entityId: n.id, applicationId: n.parentId, kind, name: n.name || n.id,
      owner: n.owner, version: n.version, description: n.description, environmentId: n.environmentId,
      environmentName: n.environmentName, platformId: platform?.id, platformName: platform?.name })
  }
  for (const link of input?.links ?? []) {
    const { source, target, dependencyId, dependency } = link
    if (link.type !== RelationshipType.DependsOn || !source || !target || !dependencyId || !dependency) continue
    const from = resources.get(source)
    const to = resources.get(target)
    if (!from?.id || !from.parentId || !to?.id) continue
    const channel = dependency.channelId && resources.get(`channel-${to.id}-${dependency.channelId}`)
    edges.push({ id: `edge-${from.id}-${dependencyId}`, dependencyId, source, target, applicationId: from.parentId,
      instanceId: from.id, dependency, resolvedFromApplication: link.resolvedFromApplication,
      channelKey: subscriptions.get(dependencyKey(link)) ?? (channel ? channel.key : undefined),
      channelName: channel ? [channel.kind, channel.name, dependency.subscription].filter(Boolean).join(' · ') : undefined })
  }
  return { nodes, edges, warnings: input?.warnings ?? [] }
}

/** Retain adjacent resources outside the filter as labelled boundary nodes. */
export function projectGraph(model: GraphModel, environmentIds: readonly string[]): GraphModel {
  if (!environmentIds.length) return { ...model, nodes: model.nodes.map(node => ({ ...node, boundary: false })) }
  const selected = new Set(environmentIds)
  const included = new Set(model.nodes.filter(node => !node.environmentId || selected.has(node.environmentId)).map(node => node.id))
  // Shared external endpoints do not make every client in excluded environments a boundary.
  const boundarySources = new Set(model.nodes.filter(node => included.has(node.id) && node.kind !== 'External').map(node => node.id))
  const retained = new Set(included)
  for (const edge of model.edges) if (boundarySources.has(edge.source) || boundarySources.has(edge.target)) {
    retained.add(edge.source)
    retained.add(edge.target)
  }
  const nodes = model.nodes.filter(node => retained.has(node.id)).map(node => ({ ...node, boundary: !included.has(node.id) }))
  const realIds = new Set(nodes.map(node => node.id))
  return { nodes, edges: model.edges.filter(edge => realIds.has(edge.source) && realIds.has(edge.target)), warnings: [...model.warnings] }
}

function directions(direction: GraphDirection): ('dependencies' | 'dependents')[] {
  return direction === 'both' ? ['dependencies', 'dependents'] : [direction]
}
function adjacency(model: GraphModel, direction: 'dependencies' | 'dependents') {
  const index = new Map<string, { nodeId: string; edge: GraphDependencyEdge }[]>()
  for (const edge of model.edges) {
    const from = direction === 'dependencies' ? edge.source : edge.target
    const nodeId = direction === 'dependencies' ? edge.target : edge.source
    const entries = index.get(from) ?? []
    entries.push({ nodeId, edge })
    index.set(from, entries)
  }
  return index
}

/** 'Both' follows upstream and downstream independently, never switching direction mid-path. */
export function focusInventoryGraph(model: GraphModel, startId: string, options: GraphTraversalOptions): GraphFocus {
  const result: GraphFocus = { nodeIds: new Set(), edgeIds: new Set() }
  if (!model.nodes.some(node => node.id === startId)) return result
  result.nodeIds.add(startId)
  const limit = options.depth === 'full' ? Infinity : options.depth
  for (const direction of directions(options.direction)) {
    const index = adjacency(model, direction)
    const distance = new Map([[startId, 0]])
    const queue = [startId]
    for (let cursor = 0; cursor < queue.length; cursor++) {
      const current = queue[cursor]!
      const depth = distance.get(current)!
      if (depth >= limit) continue
      for (const { nodeId, edge } of index.get(current) ?? []) {
        result.nodeIds.add(nodeId)
        result.edgeIds.add(edge.id)
        if (!distance.has(nodeId)) { distance.set(nodeId, depth + 1); queue.push(nodeId) }
      }
    }
  }
  return result
}

/** Return one shortest directed route to each reachable high/critical-risk resource. */
export function focusRiskPaths(model: GraphModel, startId: string, riskLevels: ReadonlyMap<string, string>, options: GraphTraversalOptions): GraphFocus {
  const result: GraphFocus = { nodeIds: new Set(), edgeIds: new Set() }
  if (!model.nodes.some(node => node.id === startId)) return result
  result.nodeIds.add(startId)
  const limit = options.depth === 'full' ? Infinity : options.depth
  for (const direction of directions(options.direction)) {
    const index = adjacency(model, direction)
    const distance = new Map([[startId, 0]])
    const previous = new Map<string, { nodeId: string; edgeId: string }>()
    const queue = [startId]
    for (let cursor = 0; cursor < queue.length; cursor++) {
      const current = queue[cursor]!
      const depth = distance.get(current)!
      if (depth >= limit) continue
      for (const { nodeId, edge } of index.get(current) ?? []) {
        if (distance.has(nodeId)) continue
        distance.set(nodeId, depth + 1)
        previous.set(nodeId, { nodeId: current, edgeId: edge.id })
        queue.push(nodeId)
        if (['high', 'critical'].includes((riskLevels.get(nodeId) ?? '').toLowerCase())) {
          let pathNode = nodeId
          while (pathNode !== startId) {
            result.nodeIds.add(pathNode)
            const predecessor = previous.get(pathNode)!
            result.edgeIds.add(predecessor.edgeId)
            pathNode = predecessor.nodeId
          }
        }
      }
    }
  }
  return result
}
