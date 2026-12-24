import { expect, it } from 'vitest'
import { filterInventory, matchesSearch, searchTerms, tagNames } from '../src/utils/inventorySearch'

it('matches all words across displayed fields without depending on order, case or accents', () => {
  expect(matchesSearch(searchTerms('   SQL  PRODUCCIÓN '), ['Produccion', 'Live SQL'])).toBe(true)
  expect(matchesSearch(searchTerms('SQL PreProd'), ['Production', 'Live SQL'])).toBe(false)
  expect(matchesSearch(searchTerms('null'), [null, undefined])).toBe(false)
  expect(searchTerms(null)).toEqual([])
  expect(tagNames(['1', '2'], { 1: { name: 'Harness', color: undefined } })).toBe('Harness')
})

it('uses formatted cells, excluding actions, identifiers, hidden data and object values', () => {
  const rows = [{ name: 'Orders', id: 'internal', secret: 'private', tagId: 'id1', grants: [{}] }]
  const cols = ['name', 'id', 'tagId', 'grants', 'actions'].map(field => ({ name: field, field }))
  function find(q: string) {
    return filterInventory(rows, q, cols, (col, row) =>
      col.name === 'tagId' ? 'Finance' : col.name === 'actions' ? 'delete' : row[col.field])
  }
  expect(find('finance Orders')).toEqual(rows)
  for (const q of ['private', 'internal', 'id1', 'object', 'delete']) expect(find(q)).toEqual([])
})
