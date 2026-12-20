import type { IApplicationHealth } from 'api/client'

interface IssueGroup {
  instanceId?: string
  required: string[]
  recommended: string[]
}

const labels: Record<string, string> = {
  description: 'Description', version: 'Version', framework: 'Framework', owner: 'Owner',
  platformId: 'Platform', baseUri: 'Base URI', healthUri: 'Health URI', openApiUri: 'OpenAPI URI'
}

export function documentationIssues(assessment?: IApplicationHealth) {
  const application: IssueGroup = { required: [], recommended: [] }
  const instances = new Map<string, IssueGroup>()
  if (!assessment?.documentationGaps) {
    application.required.push('Completeness data is unavailable for this application')
  }
  for (const { scope, instanceId, field, severity } of assessment?.documentationGaps ?? []) {
    if (!field || (severity !== 'required' && severity !== 'recommended')) continue
    let group = application
    if (scope === 'instance' && instanceId) {
      group = instances.get(instanceId) ?? { instanceId, required: [], recommended: [] }
      instances.set(instanceId, group)
    }
    const label = scope === 'instance' && field === 'version' ? 'Instance version' : labels[field] ?? field
    group[severity].push(`${label} is not set`)
  }
  return { application, instances: [...instances.values()] }
}
