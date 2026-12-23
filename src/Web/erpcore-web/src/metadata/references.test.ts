import { describe, expect, it, vi } from 'vitest'
import type { ListQuery } from './api'
import { loadRecordNames, loadRecords, loadReferenceLabels } from './references'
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

/** The product as shipped: its code is the first text field, its name comes later (GH #967). */
function product(hidden: string[] = []): EntityDefinition {
  const field = (name: string, type: 'string' | 'enum') => ({ name, type, label: { en: name }, hidden: hidden.includes(name) })
  return {
    name: 'product',
    label: { en: 'Product' },
    fields: [field('code', 'string'), field('article', 'string'), field('name', 'string'), field('unit', 'enum')],
  }
}

function catalog(data: Record<string, unknown>) {
  return vi.fn(async (_entity: string, query: ListQuery = {}): Promise<RecordPage> => ({
    items: idsOf(query).map((id) => row(id, data)),
    nextCursor: null,
  }))
}

const tea = { code: 'NM-01', article: 'A-7', name: 'Sample tea', unit: 'C62' }

describe('product lookup (GH #967)', () => {
  const lookUp = (tenant: string, definition: EntityDefinition, data: Record<string, unknown>, list = catalog(data)) =>
    loadRecords(tenant, 'product', ['p1'], async () => definition, list)

  it('gives the name, the code and the unit from one request', async () => {
    const list = catalog(tea)
    expect(await lookUp('g1', product(), tea, list)).toEqual({ p1: { name: 'Sample tea', code: 'NM-01', unit: 'C62' } })
    expect(list).toHaveBeenCalledTimes(1)
  })

  it('leaves the code out where Studio hides it', async () => {
    expect(await lookUp('g2', product(['code']), tea)).toEqual({ p1: { name: 'Sample tea', code: null, unit: 'C62' } })
  })

  it('names by the first text field, once, where the name is hidden or empty', async () => {
    const byCode = { p1: { name: 'NM-01', code: null, unit: 'C62' } }
    expect(await lookUp('g3', product(['name']), tea)).toEqual(byCode)
    expect(await lookUp('g4', product(), { ...tea, name: '' })).toEqual(byCode)
  })

  it('names a picker value and a reference cell by the name too', async () => {
    const names = await loadRecordNames('g5', 'product', ['p1'], async () => product(), catalog(tea))
    expect(names).toEqual({ p1: 'Sample tea' })
  })

  it('leaves every other entity named by its first text field, with no code or unit', async () => {
    const other: EntityDefinition = { ...product(), name: 'machine' }
    const found = await loadRecords('g6', 'machine', ['m1'], async () => other, catalog(tea))
    expect(found).toEqual({ m1: { name: 'NM-01', code: null, unit: null } })
  })
})
