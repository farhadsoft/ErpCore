import { describe, expect, it } from 'vitest'
import type { EntityDefinition } from '../metadata/types'
import type { Group } from './api'
import { withGroupField } from './form'

// The shipped layouts (`Definitions/*.json`, pinned by `TemplateSchemaTests.cs`): the web build sees only this folder.
const field = (name: string, extra: object = {}) => ({ name, type: 'string', label: { en: name }, ...extra })

const definition = (name: string, fields: string[], layout: string[][]): EntityDefinition =>
  ({
    name,
    label: { en: name },
    fields: [...fields.map((candidate) => field(candidate)), field('group', { hidden: true, filterable: true })],
    form: { layout: layout.map((fields) => ({ fields })) },
  }) as EntityDefinition

const customer = definition('customer', ['name', 'kind', 'taxId', 'country', 'email', 'phone', 'creditLimit', 'isActive'], [
  ['name', 'kind', 'taxId', 'country'],
  ['group', 'email', 'phone', 'creditLimit', 'isActive'],
])
const supplier = definition('supplier', ['name', 'kind', 'taxId', 'country', 'email', 'phone', 'isActive'], [
  ['name', 'kind', 'taxId', 'country'],
  ['group', 'email', 'phone', 'isActive'],
])
const product = definition('product', ['code', 'article', 'name', 'kind', 'unit', 'vatRate', 'isActive'], [
  ['name', 'article', 'code'],
  ['kind', 'unit', 'vatRate', 'isActive'],
])

const groups: Group[] = [{ id: 'g-1', parentId: null, name: 'Wholesale', version: 1 }]

const placements = (definition: EntityDefinition) =>
  (definition.form?.layout ?? []).flatMap((section) => section.fields).filter((name) => name === 'group').length

describe('withGroupField', () => {
  it.each([
    ['customer', customer],
    ['supplier', supplier],
  ])('places the group once when the %s layout already puts it in another column', (_, shipped) => {
    const shown = withGroupField(shipped, groups, 'None')

    expect(placements(shown)).toBe(1)
    expect(shown.form?.layout?.[1].fields[0]).toBe('group')
  })

  it('leaves a layout without the group as it is, so the card puts the group first in its extra column', () => {
    const shown = withGroupField(product, groups, 'None')

    expect(shown.form?.layout).toEqual(product.form?.layout)
    expect(placements(shown)).toBe(0)
  })

  it('turns the hidden group into a choice over the tree', () => {
    const shown = withGroupField(product, groups, 'None')
    const field = shown.fields.find((candidate) => candidate.name === 'group')

    expect(field).toMatchObject({ type: 'enum', hidden: false, emptyLabel: 'None' })
    expect(field?.options).toEqual([{ value: 'g-1', label: { en: 'Wholesale' } }])
  })
})
