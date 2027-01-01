import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { isAbove } from './salePrice'
import { StockDocumentView } from './StockDocumentView'
import { StockPostingForm } from './StockPostingForm'

/* ERPCO-1036, decision 222: a delivery price above the sale price is marked, and the product card is one click away. */

vi.setConfig({ testTimeout: 15_000 })

const products = vi.hoisted(() => ({
  'p-filter': { name: 'Filtr YF-104', code: 'FL-1', unit: 'C62' },
  's-1': { name: 'Alfa MMC', code: null, unit: null },
}))

const member = vi.hoisted(() => ({ permissions: ['*'] }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: member.permissions } }),
}))

vi.mock('../metadata/useRecordNames', () => ({ useRecordSummaries: () => products }))

// The picker has its own tests; here it is a list, and like the real one it says a unit and a code only for a document line.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    value,
    forLine,
    opener,
    onChange,
  }: {
    ariaLabel: string
    value: string
    forLine?: boolean
    opener?: { text: string }
    onChange: (id: string, label: string, row?: { unitCode?: string; code?: string }) => void
  }) => (
    <select
      aria-label={opener?.text ?? ariaLabel}
      value={value}
      onChange={(event) => {
        const id = event.target.value as keyof typeof products
        const product = products[id]
        onChange(id, product.name, forLine ? { unitCode: product.unit ?? undefined, code: product.code ?? undefined } : undefined)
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
    <select
      aria-label={ariaLabel}
      value={value}
      onChange={(event) => onChange(event.target.value, event.target.selectedOptions[0].textContent ?? '')}
    >
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const posted = {
  id: 'd-1',
  kind: 'receipt',
  number: 'MQ/2026/0007',
  documentDate: '2026-12-21',
  status: 'posted',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  lines: [{ lineNo: 1, productId: 'p-filter', quantity: '10.0000', unitCost: '10.2000', totalCost: { amount: '102.00', currency: 'AZN' } }],
}

let asked: string[]
let payer: boolean
let document_: object
const opened = vi.fn()

beforeEach(() => {
  resetUnsavedChanges()
  member.permissions = ['*']
  asked = []
  payer = false
  document_ = posted
  opened.mockClear()
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const { pathname, search } = new URL(String(input), window.location.origin)
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/identity/company/calendar') return json(200, { today: '2026-12-31' })
      if (pathname === '/api/inventory/documents/d-1') return json(200, document_)
      if (pathname === '/api/sales/vat-status') return json(200, { isVatPayer: payer })
      if (pathname === '/api/catalog/price-lists')
        return json(200, [{ id: 'l-1', name: 'Pərakəndə', isDefault: true, currency: 'AZN' }])
      if (pathname === '/api/catalog/price-setting/current-prices') {
        asked.push(search)
        return json(200, { products: [{ productId: 'p-filter', prices: [{ priceListId: 'l-1', unitPrice: '9.5000' }] }] })
      }
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
// A company that pays no VAT has the box under another name, once that is known (decision 195).
const priceBox = () => screen.getByLabelText(`${az[payer ? 'posting.unitCost' : 'posting.unitCost.noVat']} (sətir 1)`)
const plain = (text: string) => text.replace(/\s+/g, ' ').trim()
const note = () => {
  const found = document.querySelector('.document-lines .line-stock.price-far')
  return found ? plain(found.textContent!) : null
}
const button = () => screen.queryByRole('button', { name: az['posting.setSalePrice'] })
const settled = () => new Promise((resolve) => setTimeout(resolve, 30))
const inAzerbaijani = (children: ReactNode) => (
  <IntlProvider locale="az" messages={az} defaultLocale="en">
    <main>{children}</main>
  </IntlProvider>
)
const MARK = 'Satış qiymətindən baha (9,50 ₼)'

function fill(price: string) {
  render(inAzerbaijani(<StockPostingForm kind="receipt" onClose={() => {}} openItem={opened} />))
  type(az['form.field.warehouse'], 'w-1')
  // A receipt is not posted without a supplier by a member who has the list.
  if (member.permissions.includes('*')) type(az['form.field.supplier'], 's-1')
  type(`${az['form.line.product']} (sətir 1)`, 'p-filter')
  type(`${az['posting.quantity']} (sətir 1)`, '10')
  type(`${az['posting.unitCost']} (sətir 1)`, price)
}

describe('a delivery price above the sale price', () => {
  it('is marked under the line and in the question, and the product card opens for a new price', async () => {
    fill('10,20')

    await waitFor(() => expect(note()).toBe(MARK))
    expect(priceBox().closest('td')!.hasAttribute('data-price-far')).toBe(true)
    expect(asked).toEqual(['?on=2026-12-31&productId=p-filter&priceListId=l-1'])

    fireEvent.click(button()!)
    expect(opened).toHaveBeenCalledWith('warehouse', 'warehouse.products', 'p-filter')

    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
    expect(plain(screen.getByRole('alertdialog').querySelector('.post-line-warning')!.textContent!)).toBe(MARK)
  })

  it('tells a VAT payer that the sale price is without VAT', async () => {
    payer = true
    fill('10,20')

    await waitFor(() => expect(note()).toBe('Satış qiymətindən baha (9,50 ₼, ƏDV-siz)'))
  })

  it('is not said of a price equal to the sale price or below it', async () => {
    fill('9,50')
    await waitFor(() => expect(asked).toHaveLength(1))
    await settled()

    expect(note()).toBeNull()
    expect(priceBox().closest('td')!.hasAttribute('data-price-far')).toBe(false)
  })

  it('offers no new price to who may not set one', async () => {
    member.permissions = ['inventory.read', 'inventory.write', 'catalog.read']
    fill('10,20')

    await waitFor(() => expect(note()).toBe(MARK))
    expect(button()).toBeNull()
  })

  it('asks for no sale price for who may not read the catalog', async () => {
    member.permissions = ['inventory.read', 'inventory.write']
    fill('10,20')
    await settled()

    expect(note()).toBeNull()
    expect(asked).toEqual([])
  })

  it('is marked on the posted delivery', async () => {
    render(inAzerbaijani(<StockDocumentView kind="receipt" id="d-1" onClose={() => {}} openItem={opened} />))

    await waitFor(() => expect(note()).toBe(MARK))
    expect(button()).not.toBeNull()
  })

  it.each([
    ['a cancelled delivery', { ...posted, cancelledAt: '2026-12-22T09:00:00Z', cancelReason: 'Səhv' }],
    ['a delivery that shows no cost', { ...posted, lines: [{ lineNo: 1, productId: 'p-filter', quantity: '10.0000' }] }],
  ])('asks for no sale price on %s', async (_, stored) => {
    document_ = stored
    render(inAzerbaijani(<StockDocumentView kind="receipt" id="d-1" onClose={() => {}} />))
    await screen.findByRole('table')
    await settled()

    expect(note()).toBeNull()
    expect(asked).toEqual([])
  })
})

describe('above the sale price', () => {
  it('is compared digit by digit', () => {
    expect(isAbove('10,20', '9.5000')).toBe(true)
    expect(isAbove('9.5001', '9.5000')).toBe(true)
    expect(isAbove('9,5', '9.5000')).toBe(false)
    expect(isAbove('9', '9.5000')).toBe(false)
    expect(isAbove('', '9.5000')).toBe(false)
    expect(isAbove('abc', '9.5000')).toBe(false)
  })
})
