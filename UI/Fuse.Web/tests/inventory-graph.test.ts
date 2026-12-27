import { ApplicationInstanceDependency, RelationshipMap, TargetKind } from '../src/api/client'
import { describe, expect, it } from 'vitest'
import { buildInventoryGraph, focusInventoryGraph, focusRiskPaths, projectGraph, type GraphDependencyEdge, type GraphModel, type GraphResourceNode } from '../src/utils/inventoryGraph'

const node = (id: string, environmentId = 'prod'): GraphResourceNode => ({ id, entityId: id, kind: 'Application', name: id, environmentId, environmentName: environmentId })
const edge = (source: string, target: string): GraphDependencyEdge => ({ id: `${source}-${target}`, source, target, dependencyId: `${source}-${target}`, instanceId: source, applicationId: source, dependency: new ApplicationInstanceDependency({ targetId: target, targetKind: TargetKind.Application }) })
const graph = (nodes: GraphResourceNode[], edges: GraphDependencyEdge[]): GraphModel => ({ nodes, edges, warnings: [] })

describe('inventory graph projection', () => {
  it('uses resolved endpoints and hosting from the shared map and preserves warnings and legacy references', () => {
    const result = buildInventoryGraph(RelationshipMap.fromJS({
      resources: [
        { key: 'appi-source', id: 'source', parentId: 'app', kind: 'Instance', name: 'API' },
        { key: 'appi-prod', id: 'prod', parentId: 'legacy-app', kind: 'Instance', name: 'Worker' },
        { key: 'ds-unused', id: 'unused', name: 'Archive', kind: 'DataStore' },
        { key: 'platform-host', id: 'host', name: 'Cluster', kind: 'Platform' }
      ],
      links: [
        { source: 'appi-source', target: 'appi-prod', type: 'DependsOn', dependencyId: 'd',
          dependency: { id: 'd', targetId: 'legacy-app', targetKind: 'Application' }, resolvedFromApplication: true },
        { source: 'appi-prod', target: 'platform-host', type: 'HostedOn' }
      ],
      warnings: ['A different link is missing.']
    }))
    expect(result.nodes.map(n => n.id)).toEqual(['appi-source', 'appi-prod', 'ds-unused'])
    expect(result.nodes[1]?.platformName).toBe('Cluster')
    expect(result.edges[0]?.target).toBe('appi-prod')
    expect(result.edges[0]?.dependency.targetId).toBe('legacy-app')
    expect(result.warnings).toEqual(['A different link is missing.'])
  })

  it('retains incoming and outgoing cross-environment endpoints as boundary resources', () => {
    const model = graph([node('a'), node('b', 'dev'), node('c', 'dev'), node('unrelated', 'dev')], [edge('a', 'b'), edge('c', 'a')])
    const projected = projectGraph(model, ['prod'])
    expect(projected.nodes.map(n => [n.id, n.boundary])).toEqual([['a', false], ['b', true], ['c', true]])
    expect(projected.nodes.find(n => n.id === 'b')?.environmentName).toBe('dev')
    const ids = new Set(projected.nodes.map(n => n.id))
    expect(projected.edges.every(e => ids.has(e.source) && ids.has(e.target))).toBe(true)
    expect(projectGraph(model, []).nodes).toHaveLength(4)
    expect(model.nodes.every(n => n.boundary === undefined)).toBe(true)
  })

  it('does not pull excluded environments back merely because they share an external service', () => {
    const external: GraphResourceNode = { id: 'external', entityId: 'external', kind: 'External', name: 'Shared endpoint' }
    const model = graph([node('prod-client'), node('dev-client', 'dev'), external], [edge('prod-client', 'external'), edge('dev-client', 'external')])
    const projected = projectGraph(model, ['prod'])
    expect(projected.nodes.map(n => n.id)).toEqual(['prod-client', 'external'])
    expect(projected.edges.map(e => e.id)).toEqual(['prod-client-external'])
  })
})

describe('inventory graph traversal', () => {
  it('distinguishes dependencies and dependents and never changes direction mid-path', () => {
    const model = graph(['a', 'b', 'c', 'd'].map(id => node(id)), [edge('a', 'b'), edge('c', 'b'), edge('d', 'a')])
    expect([...focusInventoryGraph(model, 'a', { direction: 'dependencies', depth: 'full' }).nodeIds]).toEqual(['a', 'b'])
    expect([...focusInventoryGraph(model, 'a', { direction: 'dependents', depth: 'full' }).nodeIds]).toEqual(['a', 'd'])
    const both = focusInventoryGraph(model, 'a', { direction: 'both', depth: 'full' })
    expect([...both.nodeIds]).toEqual(['a', 'b', 'd'])
    expect(both.edgeIds.has('c-b')).toBe(false)
  })

  it('respects depth limits and terminates in cycles while retaining traversed edges', () => {
    const model = graph(['a', 'b', 'c', 'd'].map(id => node(id)), [edge('a', 'b'), edge('b', 'c'), edge('c', 'a'), edge('c', 'd')])
    expect([...focusInventoryGraph(model, 'a', { direction: 'dependencies', depth: 1 }).nodeIds]).toEqual(['a', 'b'])
    expect([...focusInventoryGraph(model, 'a', { direction: 'dependencies', depth: 2 }).nodeIds]).toEqual(['a', 'b', 'c'])
    const full = focusInventoryGraph(model, 'a', { direction: 'dependencies', depth: 'full' })
    expect(full.nodeIds.size).toBe(4)
    expect(full.edgeIds.size).toBe(4)
    expect(focusInventoryGraph(model, 'missing', { direction: 'both', depth: 'full' }).nodeIds.size).toBe(0)
  })

  it('shows shortest risk routes and does not fall back to the entire chain when none match', () => {
    const model = graph(['a', 'b', 'c', 'd'].map(id => node(id)), [edge('a', 'b'), edge('b', 'c'), edge('a', 'c'), edge('c', 'd'), edge('d', 'a')])
    const focus = focusRiskPaths(model, 'a', new Map([['c', 'high']]), { direction: 'dependencies', depth: 'full' })
    expect([...focus.nodeIds]).toEqual(['a', 'c'])
    expect([...focus.edgeIds]).toEqual(['a-c'])
    const none = focusRiskPaths(model, 'a', new Map([['c', 'low']]), { direction: 'both', depth: 'full' })
    expect([...none.nodeIds]).toEqual(['a'])
    expect(none.edgeIds.size).toBe(0)
  })
})
