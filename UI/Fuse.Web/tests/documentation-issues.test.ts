import { expect, it } from 'vitest'
import { ApplicationHealth } from '../src/api/client'
import { deploymentLabels, documentationIssues, documentationSummary } from '../src/utils/documentationIssues'

it('groups fields by record and keeps counts separate from record totals', () => {
  const assessment = ApplicationHealth.fromJS({
    documentationGaps: [
      { scope: 'application', field: 'owner', severity: 'recommended' },
      { scope: 'instance', instanceId: 'west', field: 'version', severity: 'required' },
      { scope: 'instance', instanceId: 'east', field: 'baseUri', severity: 'required' },
      { scope: 'instance', instanceId: 'west', field: 'platformId', severity: 'required' }
    ]
  })
  expect(documentationSummary(assessment)).toBe('3 required · 1 recommended')
  expect(documentationIssues(assessment)).toEqual({
    application: { required: [], recommended: ['owner'] },
    instances: [
      { instanceId: 'west', required: ['version', 'platformId'], recommended: [] },
      { instanceId: 'east', required: ['baseUri'], recommended: [] }
    ]
  })
  expect(documentationSummary()).toBe('Unavailable')
  expect(documentationSummary({ documentationGaps: [] })).toBe('Complete')
})

it('uses environment and platform names with short IDs only on ties or missing names', () => {
  const labels = deploymentLabels([
    { id: '11111111-long', environmentId: 'live', platformId: 'k' },
    { id: '22222222-long', environmentId: 'live', platformId: 'k' },
    { id: '33333333-long', environmentId: 'dev', platformId: 'k' },
    { id: '44444444-long', environmentId: 'unknown' }
  ], { live: 'Production', dev: 'Development' }, { k: 'Cluster' })
  expect([...labels.values()]).toEqual([
    'Production · Cluster · 11111111', 'Production · Cluster · 22222222',
    'Development · Cluster', 'Instance · 44444444'
  ])
})
