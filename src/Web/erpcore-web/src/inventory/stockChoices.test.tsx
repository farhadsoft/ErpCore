import { cleanup, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, wrap } from '../documents/testing'
import az from '../locales/az.json'
import { StockPostingForm } from './StockPostingForm'

/* What the three stock forms offer. The pickers are the real ones; only the server is stubbed. */

// An admin is signed in: what each right offers is rights.test.tsx.
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('../metadata/references', () => ({
  getDefinitionCached: async () => ({
    name: 'product',
    label: { en: 'Product' },
    fields: [
      { name: 'code', type: 'string', required: true, label: { en: 'Code', az: 'Kod' } },
      { name: 'name', type: 'string', required: true, label: { en: 'Name', az: 'Ad' } },
      {
        name: 'kind',
        type: 'enum',
        required: true,
        label: { en: 'Kind', az: 'Növ' },
        options: [
          { value: 'goods', label: { en: 'Goods', az: 'Mal' } },
          { value: 'service', label: { en: 'Service', az: 'Xidmət' } },
        ],
      },
      { name: 'isActive', type: 'boolean', label: { en: 'Active', az: 'Aktiv' } },
    ],
  }),
}))

const products = [
  { id: 'p-1', version: 1, data: { code: 'A-1', name: 'Alma', kind: 'goods' } },
  { id: 'p-2', version: 1, data: { code: 'S-1', name: 'Çatdırılma', kind: 'service' } },
]

const warehouses = [
  { id: 'w-1', name: 'Əsas anbar', isActive: true },
  { id: 'w-2', name: 'Bağlı anbar', isActive: false },
]

type Product = (typeof products)[number]

/** How the list is refused: `kind` made not filterable by the company, or any other failure of the filtered request. */
type Refusal = { status: number; title: string; code?: string }

const NOT_FILTERABLE = { status: 400, title: "'kind' is not filterable.", code: 'metadata.filter_not_allowed' }

/** Lists records the way the host does: every `where` condition must hold, at most 100 rows a page. */
function stubServer(records: Product[] = products, refusal?: Refusal) {
  const fetch = vi.fn(async (input: RequestInfo | URL) => {
    const url = new URL(String(input), window.location.origin)
    if (url.pathname === '/api/inventory/warehouses') return json(200, warehouses)
    const where = JSON.parse(url.searchParams.get('where') ?? '[]') as { field: 'kind'; op: string; value: string }[]
    if (refusal && where.some((c) => c.field === 'kind')) return json(refusal.status, refusal)
    const limit = Number(url.searchParams.get('limit'))
    if (limit > 100) return json(400, { title: 'limit is 1 to 100', code: 'metadata.filter_invalid' })
    const start = Number(url.searchParams.get('cursor') ?? 0)
    const matched = records.filter((record) => where.every((c) => c.op === 'eq' && record.data[c.field] === c.value))
    const next = start + limit < matched.length ? String(start + limit) : null
    return json(200, { items: matched.slice(start, start + limit), nextCursor: next })
  })
  vi.stubGlobal('fetch', fetch)
  return fetch
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function offered(label: string): Promise<(string | null)[]> {
  const field = screen.getByRole('combobox', { name: label })
  fireEvent.change(field, { target: { value: 'a' } })
  const list = await screen.findByRole('listbox', { name: label })
  return within(list)
    .getAllByRole('option')
    .map((option) => option.textContent)
}

const product = 'Məhsul (sətir 1)'

/** A line's list shows a product's code before its name (GH #821, on the stock forms since GH #968). */
const ALMA = 'A-1Alma'

/** The selection window of the first line's product. */
async function openProducts() {
  fireEvent.keyDown(screen.getByRole('combobox', { name: product }), { key: 'F4' })
  const dialog = await screen.findByRole('dialog')
  await within(dialog).findByRole('row', { name: /Alma/ })
  return dialog
}

describe.each([
  ['receipt', [az['form.field.warehouse']]],
  ['issue', [az['form.field.warehouse']]],
  ['transfer', [az['posting.from'], az['posting.to']]],
] as const)('the %s form', (kind, warehouseFields) => {
  // The list and the window are two tests: one that did both came close to the time limit on a loaded machine (GH #809).
  it('offers stocked products only in the list', async () => {
    stubServer()
    wrap(<StockPostingForm kind={kind} onClose={() => {}} />)

    // "a" is in both names: the stub does not search, so only the kind filter can leave the service out.
    expect(await offered(product)).toEqual([ALMA])
  })

  it('offers stocked products only in the selection window', async () => {
    stubServer()
    wrap(<StockPostingForm kind={kind} onClose={() => {}} />)

    const dialog = await openProducts()
    expect(within(dialog).queryByRole('row', { name: /Çatdırılma/ })).toBeNull()
  })

  it('still offers stocked products only when the company made kind not filterable', async () => {
    stubServer(products, NOT_FILTERABLE)
    wrap(<StockPostingForm kind={kind} onClose={() => {}} />)

    expect(await offered(product)).toEqual([ALMA])
    const dialog = await openProducts()
    expect(within(dialog).queryByRole('row', { name: /Çatdırılma/ })).toBeNull()
  })

  it('creates goods only from the selection window', async () => {
    stubServer()
    wrap(<StockPostingForm kind={kind} onClose={() => {}} />)
    const dialog = await openProducts()

    fireEvent.click(within(dialog).getByRole('button', { name: az['select.create'] }))

    expect(within(dialog).queryByRole('option', { name: 'Xidmət' })).toBeNull()
    expect((within(dialog).getByRole('combobox', { name: /Növ/ }) as HTMLSelectElement).value).toBe('goods')
  })

  it('does not offer an inactive warehouse', async () => {
    stubServer()
    wrap(<StockPostingForm kind={kind} onClose={() => {}} />)

    for (const label of warehouseFields) expect(await offered(label)).toEqual(['Əsas anbar'])
  })
})

describe('the product list when kind is not filterable', () => {
  const services: Product[] = Array.from({ length: 250 }, (_, n) => ({
    id: `s-${n}`,
    version: 1,
    data: { code: `S-${n}`, name: `Xidmət ${n}`, kind: 'service' },
  }))

  it('reads past pages that hold services only', async () => {
    stubServer([...services, products[0]], NOT_FILTERABLE)
    wrap(<StockPostingForm kind="receipt" onClose={() => {}} />)

    expect(await offered(product)).toEqual([ALMA])
  })

  it('does not ask without the filter after another failure', async () => {
    const fetch = stubServer(products, { status: 500, title: 'Server error', code: 'server.error' })
    wrap(<StockPostingForm kind="receipt" onClose={() => {}} />)

    fireEvent.keyDown(screen.getByRole('combobox', { name: product }), { key: 'F4' })
    const dialog = await screen.findByRole('dialog')

    expect(await within(dialog).findByText('Server error (server.error)')).toBeTruthy()
    const listed = fetch.mock.calls.map(([input]) => String(input)).filter((url) => url.includes('/records/product'))
    expect(listed.every((url) => url.includes('where='))).toBe(true)
  })
})
