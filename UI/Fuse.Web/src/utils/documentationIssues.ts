import type { IApplicationHealth, IApplicationInstance } from 'api/client'

export interface IssueGroup {
  instanceId?: string
  required: string[]
  recommended: string[]
}

const labels: Record<string, string> = {
  description: 'Description', version: 'Version', framework: 'Framework', owner: 'Owner',
  platformId: 'Platform', baseUri: 'Base URI', healthUri: 'Health URI', openApiUri: 'OpenAPI URI'
}

export function fieldLabel(field: string) {
  return labels[field] ?? field
}

export function issueText(field: string) {
  return fieldLabel(field) + ' is not set'
}

// Keep field keys until rendering. The same keys point to the matching form controls.
export function documentationIssues(assessment?: IApplicationHealth) {
  const application: IssueGroup = { required: [], recommended: [] }
  const instances = new Map<string, IssueGroup>()
  for (const { scope, instanceId, field, severity } of assessment?.documentationGaps ?? []) {
    if (!field || (severity !== 'required' && severity !== 'recommended')) continue
    let group = application
    if (scope === 'instance' && instanceId) {
      group = instances.get(instanceId) ?? { instanceId, required: [], recommended: [] }
      instances.set(instanceId, group)
    }
    group[severity].push(field)
  }
  return { application, instances: [...instances.values()] }
}

export function documentationSummary(assessment?: IApplicationHealth) {
  if (!assessment?.documentationGaps) return 'Unavailable'
  const gaps = assessment.documentationGaps
  const required = gaps.filter(g => g.severity === 'required').length
  const recommended = gaps.filter(g => g.severity === 'recommended').length
  return [required && required + ' required', recommended && recommended + ' recommended'].filter(Boolean).join(' · ') || 'Complete'
}

export function deploymentLabels(instances: IApplicationInstance[] = [], environments: Record<string, string>, platforms: Record<string, string>) {
  const names = new Map<string, string>()
  const seen = new Set<string>()
  const duplicates = new Set<string>()
  for (const instance of instances) {
    if (!instance.id) continue
    const name = [environments[instance.environmentId ?? ''], platforms[instance.platformId ?? '']].filter(Boolean).join(' · ')
    if (seen.has(name)) duplicates.add(name)
    seen.add(name)
    names.set(instance.id, name)
  }
  for (const [id, name] of names) {
    if (!name || duplicates.has(name)) names.set(id, (name || 'Instance') + ' · ' + id.slice(0, 8))
  }
  return names
}
