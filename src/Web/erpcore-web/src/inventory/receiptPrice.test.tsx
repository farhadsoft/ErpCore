import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { priceGap } from './averageCost'
import { StockPostingForm } from './StockPostingForm'

/* ERPCO-945, decision 209: the price of a receipt line is held against the average cost of the warehouse's stock. */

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

/** What the balances read answers. */
let balance: () => Response
let asked: string[]

beforeEach(() => {
  resetUnsavedChanges()
  member.permissions = ['*']
  asked = []
  balance = () => json(200, { quantity: '12.0000', totalCost: '300.00', averageCost: '25.0000', currency: 'AZN' })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const { pathname, search } = new URL(String(input), window.location.origin)
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/inventory/balances') {
        asked.push(search)
        return balance()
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
const priceBox = () => screen.getByLabelText(`${az['posting.unitCost']} (sətir 1)`)
const plain = (text: string) => text.replace(/\s+/g, ' ').trim()
const note = () => {
  const found = document.querySelector('.document-lines .line-stock')
  return found ? plain(found.textContent!) : null
}
const settled = () => new Promise((resolve) => setTimeout(resolve, 30))

function fill(price: string, warehouse = 'w-1') {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockPostingForm kind="receipt" onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
  if (warehouse) type(az['form.field.warehouse'], warehouse)
  if (member.permissions.includes('*')) type(az['form.field.supplier'], 's-1')
  // A phone makes the line by the choice of its product; the desk has one waiting.
  type(screen.queryByLabelText(az['count.find.add']) ? az['count.find.add'] : `${az['form.line.product']} (sətir 1)`, 'p-filter')
  type(`${az['posting.quantity']} (sətir 1)`, '10')
  type(`${az['posting.unitCost']} (sətir 1)`, price)
}

const post = () => fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))

describe('the price of a receipt against the average cost', () => {
  it('says the average under an ordinary price, and reads it for the warehouse and the product', async () => {
    fill('26')

    await waitFor(() => expect(note()).toBe('Orta maya dəyəri: 25,00 ₼'))
    expect(priceBox().getAttribute('aria-describedby')).toBe(document.querySelector('.line-stock')!.id)
    expect(priceBox().closest('td')!.hasAttribute('data-price-far')).toBe(false)
    expect(asked).toEqual(['?warehouseId=w-1&productId=p-filter'])
  })

  it('warns of a price ten times too high, under the line and in the question, and blocks nothing', async () => {
    fill('250')

    await waitFor(() => expect(note()).toBe('Orta maya dəyərindən (25,00 ₼) 10 dəfə bahadır'))
    expect(priceBox().closest('td')!.hasAttribute('data-price-far')).toBe(true)

    post()
    const question = within(screen.getByRole('alertdialog'))
    expect(screen.getByRole('alertdialog').querySelector('.post-line-warning')!.textContent).toContain('10 dəfə bahadır')
    expect(question.getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] }).disabled).toBe(false)
  })

  it('warns of a price far too low, and of none at all', async () => {
    fill('2,5')

    await waitFor(() => expect(note()).toBe('Orta maya dəyərindən (25,00 ₼) 10 dəfə ucuzdur'))
    type(`${az['posting.unitCost']} (sətir 1)`, '0')
    expect(note()).toBe('Qiymət 0-dır, orta maya dəyəri isə 25,00 ₼')
    type(`${az['posting.unitCost']} (sətir 1)`, '')
    expect(note()).toBe('Orta maya dəyəri: 25,00 ₼')
  })

  it('has no warning in the question for an ordinary price', async () => {
    fill('50')

    await waitFor(() => expect(note()).toBe('Orta maya dəyəri: 25,00 ₼'))
    post()
    expect(screen.getByRole('alertdialog').querySelector('.post-line-warning')).toBeNull()
  })

  it('has its own cell across the card on a phone', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: query.includes('600px'), addEventListener() {}, removeEventListener() {} }))
    fill('250')

    await waitFor(() => expect(note()).toContain('10 dəfə'))
    expect(document.querySelector('.line-stock')!.parentElement!.getAttribute('data-card')).toBe('entry')
    post()
    expect(screen.getByRole('alertdialog').querySelector('li .post-line-warning')).not.toBeNull()
  })

  it('asks nothing and says nothing to who may not see costs', async () => {
    member.permissions = ['inventory.read', 'inventory.write']
    fill('250')
    await settled()

    expect(note()).toBeNull()
    expect(asked).toEqual([])
  })

  it('asks nothing until a warehouse is chosen', async () => {
    fill('250', '')
    await settled()

    expect(note()).toBeNull()
    expect(asked).toEqual([])
  })

  it.each([
    ['nothing is in stock there', () => json(200, { quantity: '0.0000', totalCost: '0.00', averageCost: '25.0000', currency: 'AZN' })],
    ['the server tells no cost', () => json(200, { quantity: '12.0000', currency: 'AZN' })],
    ['the read fails', () => json(500, { title: 'Broken' })],
  ])('says nothing when %s', async (_, answer) => {
    balance = answer
    fill('250')
    await waitFor(() => expect(asked).toHaveLength(1))
    await settled()

    expect(note()).toBeNull()
    expect(priceBox().closest('td')!.hasAttribute('data-price-far')).toBe(false)
  })
})

describe('how far a price is', () => {
  it('is more than twice the average, or under half of it', () => {
    expect(priceGap('50', '25')).toBeNull()
    expect(priceGap('12,5', '25')).toBeNull()
    expect(priceGap('60', '25')).toEqual({ kind: 'dearer', times: '2.4' })
    expect(priceGap('12', '25')).toEqual({ kind: 'cheaper', times: '2.1' })
    expect(priceGap('0', '25')).toEqual({ kind: 'free' })
    expect(priceGap('', '25')).toBeNull()
    expect(priceGap('abc', '25')).toBeNull()
  })
})
