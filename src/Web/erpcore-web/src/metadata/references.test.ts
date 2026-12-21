import { describe, expect, it, vi } from 'vitest'
import type { ListQuery } from './api'
import { loadReferenceLabels } from './references'
import type { EntityDefinition, RecordPage, RecordView } from './types'

function target(name: string): EntityDefinition {
  return {
    name,
    label: { en: name },
    fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }],
  }
}

function invoice(buyer: string, seller: string): EntityDefinition {
  return {
    name: 'invoice',
    label: { en: 'Invoice' },
    fields: [
      { name: 'buyer', type: 'reference', reference: buyer, label: { en: 'Buyer' } },
      { name: 'seller', type: 'reference', reference: seller, label: { en: 'Seller' } },
    ],
  }
}

function row(id: string, data: Record<string, unknown>): RecordView {
  return { id, version: 1, data }
}

/** The ids an `in` condition carries; the fake list only ever receives the conditions loadReferenceLabels builds. */
function idsOf(query: ListQuery): string[] {
  const condition = query.where?.[0]
  if (condition === null || typeof condition !== 'object' || !('value' in condition)) return []
  const value = condition.value
  return Array.isArray(value) ? value.filter((id): id is string => typeof id === 'string') : []
}

function fakeList() {
  return vi.fn(async (entity: string, query: ListQuery = {}): Promise<RecordPage> => ({
    items: idsOf(query).map((id) => row(id, { name: `${entity}:${id}` })),
    nextCursor: null,
  }))
}

describe('reference labels', () => {
  it('asks each referenced entity once for the ids the page names', async () => {
    const definition = invoice('customer-a', 'supplier-a')
    const items = Array.from({ length: 25 }, (_, index) =>
      row(`r${index}`, { buyer: index % 2 === 0 ? 'c2' : 'c1', seller: 's1' }),
    )
    const list = fakeList()
    const fetchDefinition = vi.fn(async (name: string) => target(name))

    const labels = await loadReferenceLabels('t1', definition, items, fetchDefinition, list)

    expect(list).toHaveBeenCalledTimes(2)
    expect(list.mock.calls.map(([entity, query]) => [entity, idsOf(query ?? {})])).toEqual([
      ['customer-a', ['c2', 'c1']],
      ['supplier-a', ['s1']],
    ])
    expect(labels['customer-a']['c2']).toBe('customer-a:c2')
    expect(labels['supplier-a']['s1']).toBe('supplier-a:s1')
  })

  it('keeps one definition per company, so a tenant switch loads its own', async () => {
    const definition = invoice('customer-b', 'supplier-b')
    const items = [row('r1', { buyer: 'c1', seller: 's1' })]
    const fetchDefinition = vi.fn(async (name: string) => target(name))

    await loadReferenceLabels('t1', definition, items, fetchDefinition, fakeList())
    expect(fetchDefinition).toHaveBeenCalledTimes(2)

    await loadReferenceLabels('t1', definition, items, fetchDefinition, fakeList())
    expect(fetchDefinition).toHaveBeenCalledTimes(2)

    await loadReferenceLabels('t2', definition, items, fetchDefinition, fakeList())
    expect(fetchDefinition).toHaveBeenCalledTimes(4)
  })
})
