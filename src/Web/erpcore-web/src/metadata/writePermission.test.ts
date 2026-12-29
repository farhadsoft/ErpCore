import { describe, expect, it } from 'vitest'
import { canAddRecord, definitionToAdd, recordWritePermission } from './writePermission'

describe('the right that adding a record asks for (GH #919)', () => {
  it("is the owning module's for a module's records, the metadata one for the company's own", () => {
    expect(recordWritePermission('product')).toBe('catalog.write')
    expect(recordWritePermission('customer')).toBe('parties.write')
    expect(recordWritePermission('supplier')).toBe('parties.write')
    expect(recordWritePermission('vehicle')).toBe('metadata.records.write')
    // Not a key of the lookup's own prototype.
    expect(recordWritePermission('constructor')).toBe('metadata.records.write')
  })
})

describe('the narrower right that only adds a customer (ERPCO-787)', () => {
  const user = (permissions: string[]) => ({ userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions })
  const form = (name: string) => ({
    name,
    label: { en: name },
    fields: ['name', 'creditLimit', 'group'].map((field) => ({ name: field, type: 'string' as const, label: { en: field } })),
  })
  const hidden = (name: string, permissions: string[]) =>
    definitionToAdd(form(name), user(permissions)).fields.filter((field) => field.hidden).map((field) => field.name)

  it('adds a customer and no other record', () => {
    expect(canAddRecord(user(['parties.add_customer']), 'customer')).toBe(true)
    for (const entity of ['supplier', 'product', 'vehicle', 'constructor'])
      expect(canAddRecord(user(['parties.add_customer']), entity), entity).toBe(false)
    expect(canAddRecord(user(['parties.write']), 'customer')).toBe(true)
    expect(canAddRecord(user(['parties.read']), 'customer')).toBe(false)
  })

  it('closes the credit limit and the group, unless the member may write parties', () => {
    expect(hidden('customer', ['parties.add_customer'])).toEqual(['creditLimit', 'group'])
    expect(hidden('customer', ['parties.add_customer', 'parties.write'])).toEqual([])
    expect(hidden('product', ['parties.add_customer'])).toEqual([])
  })
})
