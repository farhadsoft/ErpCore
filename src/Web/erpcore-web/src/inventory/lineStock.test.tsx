import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { StockAt } from '../documents/stockColumn'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import type { PostingKind } from './api'
import { StockPostingForm } from './StockPostingForm'

/* ERPCO-926: a transfer and a write-off always say what the sending warehouse holds (decision 206). */

// The first test of a file loads the whole form: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({ permissions: ['*'] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

/** What the last product field was told about stock. */
const told = vi.hoisted(() => ({ stockAt: undefined as unknown }))

// The picker has its own tests; here each field offers three products.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    value,
    stockAt,
    onChange,
  }: {
    ariaLabel: string
    value: string
    stockAt?: StockAt
    onChange: (id: string, label: string, row?: { unitCode?: string }) => void
  }) => {
    told.stockAt = stockAt
    return (
      <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, '', { unitCode: 'C62' })}>
        <option value="">-</option>
        <option value="p-1">Çay</option>
        <option value="p-2">Şəkər</option>
        <option value="p-3">Yağ</option>
      </select>
    )
  },
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({
    ariaLabel,
    value,
    onChange,
  }: {
    ariaLabel: string
    value: string
    onChange: (id: string, label: string) => void
  }) => {
    const names: Record<string, string> = { 'w-1': 'Əsas anbar', 'w-2': 'Mağaza' }
    return (
      <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, names[event.target.value] ?? '')}>
        <option value="">-</option>
        <option value="w-1">Əsas anbar</option>
        <option value="w-2">Mağaza</option>
      </select>
    )
  },
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const STOCK = [
  { productId: 'p-1', warehouseId: 'w-1', quantity: '24' },
  { productId: 'p-2', warehouseId: 'w-1', quantity: '3' },
  { productId: 'p-2', warehouseId: 'w-2', quantity: '50' },
]

let stockReads: string[] = []
let stockStatus = 200

beforeEach(() => {
  resetUnsavedChanges()
  session.permissions = ['*']
  stockReads = []
  stockStatus = 200
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), window.location.origin)
      if (url.pathname === '/api/inventory/stock') {
        stockReads.push(url.search)
        const asked = url.searchParams.getAll('productId')
        return stockStatus === 200 ? json(200, STOCK.filter((row) => asked.includes(row.productId))) : json(stockStatus, {})
      }
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function show(kind: PostingKind) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockPostingForm kind={kind} onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
}

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const from = (kind: PostingKind, id: string) => type(kind === 'transfer' ? az['posting.from'] : az['form.field.warehouse'], id)
const product = (n: number, id: string) => type(`${az['form.line.product']} (sətir ${n})`, id)
const quantity = (n: number, value: string) => type(`${az['posting.quantity']} (sətir ${n})`, value)
const addLine = () => fireEvent.click(screen.getByRole('button', { name: new RegExp(az['form.line.add']) }))
const lineStock = (n: number) =>
  within(screen.getByLabelText(`${az['posting.quantity']} (sətir ${n})`).closest('td')!).queryByText(/anbar:|Mağaza:/)
    ?.closest('.line-stock') ?? null

describe.each(['transfer', 'issue'] as const)('the stock under the lines of a %s (ERPCO-926)', (kind) => {
  it('counts two lines of one product together', async () => {
    show(kind)
    from(kind, 'w-1')
    product(1, 'p-1')
    quantity(1, '15')
    addLine()
    product(2, 'p-1')
    quantity(2, '9')

    await waitFor(() => expect(lineStock(2)?.textContent).toBe('Əsas anbar: 24 Ədəd'))
    expect(lineStock(1)?.querySelector('.stock-warn')).toBeNull()

    quantity(2, '9,5')
    expect(lineStock(1)?.textContent).toBe('Əsas anbar: 24 Ədəd · çatmır')
    expect(lineStock(2)?.textContent).toBe('Əsas anbar: 24 Ədəd · çatmır')
  })

  it('says what the sending warehouse holds, and warns where the line asks for more or there is none', async () => {
    show(kind)
    from(kind, 'w-1')
    product(1, 'p-1')
    quantity(1, '5')
    addLine()
    product(2, 'p-2')
    quantity(2, '10')
    addLine()
    product(3, 'p-3')
    quantity(3, '2')

    await waitFor(() => expect(lineStock(3)?.textContent).toBe('Əsas anbar: yoxdur'))
    expect(lineStock(1)?.textContent).toBe('Əsas anbar: 24 Ədəd')
    expect(lineStock(1)?.querySelector('.stock-warn')).toBeNull()
    expect(lineStock(2)?.textContent).toBe('Əsas anbar: 3 Ədəd · çatmır')
    expect(lineStock(2)?.querySelector('.stock-warn')).not.toBeNull()
    expect(lineStock(3)?.querySelector('.stock-warn')).not.toBeNull()

    // As typed, with a comma.
    quantity(2, '2,5')
    expect(lineStock(2)?.textContent).toBe('Əsas anbar: 3 Ədəd')

    // The other warehouse.
    from(kind, 'w-2')
    expect(lineStock(2)?.textContent).toBe('Mağaza: 50 Ədəd')
    expect(lineStock(1)?.textContent).toBe('Mağaza: yoxdur')
  })

  it('tells the product choice to show the stock with no tick', () => {
    show(kind)
    from(kind, 'w-1')

    expect(told.stockAt).toMatchObject({ warehouseId: 'w-1', always: true })
  })
})

describe('where there is no line', () => {
  it('has none on a receipt, which keeps the tick', async () => {
    show('receipt')
    from('receipt', 'w-1')
    product(1, 'p-1')

    expect(told.stockAt).toMatchObject({ always: false })
    expect(document.querySelector('.line-stock')).toBeNull()
    expect(stockReads).toEqual([])
  })

  it('has none before a warehouse is chosen', () => {
    show('transfer')
    product(1, 'p-1')

    expect(document.querySelector('.line-stock')).toBeNull()
    expect(stockReads).toEqual([])
  })

  it('has none without the right to see stock', () => {
    session.permissions = ['inventory.write']
    show('transfer')
    from('transfer', 'w-1')
    product(1, 'p-1')

    expect(document.querySelector('.line-stock')).toBeNull()
    expect(stockReads).toEqual([])
  })

  it('has none when the read fails', async () => {
    stockStatus = 500
    show('transfer')
    from('transfer', 'w-1')
    product(1, 'p-1')

    await waitFor(() => expect(stockReads).toHaveLength(1))
    expect(document.querySelector('.line-stock')).toBeNull()
  })
})
