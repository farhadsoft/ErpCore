import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { CountForm } from './CountForm'
import { StockPostingForm } from './StockPostingForm'

/* GH #967 PR 2: while a stock document is being entered, each line shows its product's code and unit. */

// The first test of a file loads the whole form: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const products = vi.hoisted(() => ({
  'p-tea': { name: 'Çay', code: 'CAY', unit: 'C62' },
  'p-flour': { name: 'Un', code: 'UN', unit: 'KGM' },
  'p-washer': { name: 'Şayba', code: null, unit: 'C62' },
  's-1': { name: 'Alfa MMC', code: null, unit: '' },
}))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

vi.mock('../metadata/useRecordNames', () => ({ useRecordSummaries: () => products }))

// The picker has its own tests; here it is a list, and like the real one it says a unit and a code only for a document line.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    value,
    forLine,
    onChange,
  }: {
    ariaLabel: string
    value: string
    forLine?: boolean
    onChange: (id: string, label: string, row?: { unitCode?: string; code?: string }) => void
  }) => (
    <select
      aria-label={ariaLabel}
      value={value}
      onChange={(event) => {
        const id = event.target.value as keyof typeof products
        const product = products[id]
        onChange(id, product.name, forLine ? { unitCode: product.unit, code: product.code ?? undefined } : undefined)
      }}
    >
      <option value="">-</option>
      {Object.entries(products).map(([id, product]) => (
        <option key={id} value={id}>
          {product.name}
        </option>
      ))}
    </select>
  ),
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
  }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, 'Əsas anbar')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const stored = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  documentId: null,
  lines: [{ id: 'l-1', productId: 'p-flour', countedQuantity: '249.0000', expectedQuantity: null, difference: null }],
}

let answer: () => Response

beforeEach(() => {
  resetUnsavedChanges()
  answer = () => json(404, { title: 'Not stubbed' })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (pathname === '/api/inventory/counts/unposted-documents') return json(200, { total: 0, documents: [] })
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/inventory/counts/c-1' || pathname === '/api/inventory/counts/c-1/lines') return json(200, stored)
      if (pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 }])
      // The question before a count is posted reads the warehouse (ERPCO-805): it holds nothing here.
      if (pathname === '/api/metadata/records/product') return json(200, { items: [], nextCursor: null })
      if (pathname === '/api/inventory/stock') return json(200, [])
      if (pathname === '/api/inventory/stock/goods') return json(200, [])
      return init?.method === 'POST' ? answer() : json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = (node: ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>{node}</main>
    </IntlProvider>,
  )

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const at = (label: string, line = 1) => `${label} (sətir ${line})`
const codes = () => [...document.querySelectorAll('.document-lines .line-code')].map((code) => code.textContent)
// A stored count's line says its product as text, with the code under the name (ERPCO-805).
const storedCodes = () => [...document.querySelectorAll('.document-lines .count-sub')].map((code) => code.textContent)
const units = () => [...document.querySelectorAll('.document-lines .quantity-unit')].map((unit) => unit.textContent)
/** What a screen reader says about the quantity box beside its name. */
const described = (label: string) =>
  document.getElementById(screen.getByLabelText(label).getAttribute('aria-describedby') ?? '')?.textContent
const post = async () => {
  fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
  const confirm = screen.getByRole<HTMLButtonElement>('button', { name: new RegExp(`^${az['journal.confirm.yes']}`) })
  await vi.waitFor(() => expect(confirm.disabled).toBe(false))
  fireEvent.click(confirm)
}

describe('a stock document being entered (GH #967)', () => {
  it.each(['receipt', 'issue', 'transfer'] as const)('shows the code under the product and the unit beside the quantity: %s', (kind) => {
    show(<StockPostingForm kind={kind} onClose={() => {}} />)
    expect(codes()).toEqual([])
    expect(units()).toEqual([''])

    type(at(az['form.line.product']), 'p-tea')
    expect(codes()).toEqual(['CAY'])
    expect(units()).toEqual(['Ədəd'])
    expect(described(at(az['posting.quantity']))).toBe('Ədəd')

    type(at(az['form.line.product']), 'p-washer')
    expect(codes()).toEqual([])
    expect(units()).toEqual(['Ədəd'])
  })

  it('says a zero cost with the product name and code', async () => {
    answer = () =>
      json(200, {
        documentId: 'd-1',
        number: 'MD/2026/0001',
        documentDate: '2026-12-23',
        movements: [{ productId: 'p-tea', quantity: '5.0000', unitCost: '0.0000', totalCost: null }],
        warnings: ['unit_cost_zero'],
      })
    show(<StockPostingForm kind="receipt" onClose={() => {}} />)
    type(az['form.field.supplier'], 's-1')
    type(az['form.field.warehouse'], 'w-1')
    type(at(az['form.line.product']), 'p-tea')
    type(at(az['posting.quantity']), '5')
    type(at(az['posting.unitCost']), '0')
    await post()

    const warning = await screen.findByText((text) => text.includes('Çay, CAY'))
    expect(warning.textContent).toBe(az['stockDoc.zeroCost.receipt'].replace('{line}', '1').replace('{product}', 'Çay, CAY'))
  })

  it('says a shortage with the name, the code and the unit of the line that is short', async () => {
    answer = () =>
      json(409, {
        title: 'Only 100 of UN Un in stock; 130 requested.',
        code: 'inventory.insufficient_stock',
        productId: 'p-flour',
        productCode: 'UN',
        productName: 'Un',
        available: '100',
        requested: '130',
      })
    show(<StockPostingForm kind="issue" onClose={() => {}} />)
    type(az['form.field.warehouse'], 'w-1')
    type(at(az['form.line.product']), 'p-tea')
    type(at(az['posting.quantity']), '1')
    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    type(at(az['form.line.product'], 2), 'p-flour')
    type(at(az['posting.quantity'], 2), '130')
    await post()

    await waitFor(() =>
      expect(screen.getByRole('alert').textContent).toContain(
        'Un (UN): anbarda kifayət qədər yoxdur. Mövcud: 100 Kiloqram, tələb olunan: 130 Kiloqram.',
      ),
    )
  })
})

describe('a stock count being entered (GH #967)', () => {
  it('shows the code and unit of a product just chosen', () => {
    show(<CountForm id={null} onClose={() => {}} />)

    type(at(az['form.line.product']), 'p-tea')

    expect(codes()).toEqual(['CAY'])
    expect(units()).toEqual(['Ədəd'])
    expect(described(at(az['count.counted']))).toBe('Ədəd')
  })

  it('says a refused posting with the unit of the line that is short', async () => {
    answer = () =>
      json(409, {
        title: 'Only 100 of UN Un in stock; 130 requested.',
        code: 'inventory.insufficient_stock',
        productId: 'p-flour',
        productCode: 'UN',
        productName: 'Un',
        available: '100',
        requested: '130',
      })
    show(<CountForm id="c-1" onClose={() => {}} />)
    await waitFor(() => expect(storedCodes()).toEqual(['UN']))

    await post()

    await waitFor(() =>
      expect(screen.getByRole('alert').textContent).toContain(
        'Un (UN): anbarda kifayət qədər yoxdur. Mövcud: 100 Kiloqram, tələb olunan: 130 Kiloqram.',
      ),
    )
  })

  it('shows them for a saved draft, read from the product', async () => {
    show(<CountForm id="c-1" onClose={() => {}} />)

    await waitFor(() => expect(storedCodes()).toEqual(['UN']))
    expect(units()).toEqual(['Kiloqram'])
  })
})
