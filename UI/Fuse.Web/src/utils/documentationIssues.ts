import type { IApplicationHealth } from 'api/client'

export function documentationIssues(assessment?: IApplicationHealth) {
  const required: string[] = []
  const recommended: string[] = []
  const instances: { instanceId?: string; issues: string[] }[] = []

  if (!assessment) {
    required.push('Completeness data is unavailable for this application')
    return { required, recommended, instances }
  }

  if (!assessment.descriptionSet) required.push('Description is not set')
  if (!assessment.versionSet) recommended.push('Version is not set')
  if (!assessment.frameworkSet) recommended.push('Framework is not set')
  if (!assessment.ownerSet) recommended.push('Owner is not set')

  for (const instance of assessment.instanceHealths ?? []) {
    const issues: string[] = []
    if (!instance.platformSet) issues.push('Platform is not set')
    if (!instance.baseUriSet) issues.push('Base URI is not set')
    if (!instance.healthUriSet) issues.push('Health URI is not set')
    if (!instance.openApiUriSet) issues.push('OpenAPI URI is not set')
    if (!instance.versionSet) issues.push('Instance version is not set')
    if (issues.length) instances.push({ instanceId: instance.instanceId, issues })
  }

  return { required, recommended, instances }
}
