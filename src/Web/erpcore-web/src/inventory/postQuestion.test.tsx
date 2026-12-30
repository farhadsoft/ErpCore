import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { mediaBlock } from '../testingCss'
import { resetUnsavedChanges } from '../unsaved'
import type { PostingKind } from './api'
import { CountForm } from './CountForm'
import { StockPostingForm } from './StockPostingForm'

/* GH #968: the question before posting a stock document shows what is being posted. */

// The first test of a file loads the whole form: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const products = vi.hoisted(() => ({
  'p-filter': { name: 'Filtr YF-104', code: 'FL-1', unit: 'C62' },
  'p-oil': { name: 'Yağ 5W-30', code: 'YG-1', unit: 'LTR' },
  'p-washer': { name: 'Şayba', code: null, unit: 'C62' },
  'p-bare': { name: 'Vahidsiz mal', code: null, unit: null },
  's-1': { name: 'Alfa MMC', code: null, unit: null },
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

const stored = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  documentId: null,
  lines: [
    { id: 'l-1', productId: 'p-filter', countedQuantity: '114.0000', expectedQuantity: null, difference: null },
    { id: 'l-2', productId: 'p-oil', countedQuantity: '0.0000', expectedQuantity: null, difference: null },
  ],
}

beforeEach(() => {
  resetUnsavedChanges()
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/inventory/counts/c-1') return json(200, stored)
      if (pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 }])
      // The count's question reads the warehouse (ERPCO-805): 116 filters and no oil.
      if (pathname === '/api/metadata/records/product') {
        return json(200, { items: [{ id: 'p-filter', version: 1, data: { code: 'FL-1', name: 'Filtr YF-104', unit: 'C62' } }], nextCursor: null })
      }
      if (pathname === '/api/inventory/stock') return json(200, [{ productId: 'p-filter', warehouseId: 'w-1', quantity: '116.0000' }])
      return json(404, { title: 'Not stubbed' })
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
const plain = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim()
const question = () => within(screen.getByRole('alertdialog'))
const list = () => screen.getByRole('group', { name: az['confirm.post.list'] })
const rows = () => [...list().querySelectorAll('tbody tr')].map((row) => [...row.children].map(plain))
const headings = () => [...list().querySelectorAll('thead th')].map(plain)
const totals = () =>
  [...screen.getByRole('alertdialog').querySelectorAll('.confirm-totals > div')].map((row) => [...row.children].map(plain))
const facts = () =>
  [...screen.getByRole('alertdialog').querySelectorAll('.confirm-details:not(.confirm-totals) > div')].map((row) => [...row.children].map(plain))

/** One line of a stock document: product id, quantity as typed, and for a receipt the unit cost. */
type Typed = [product: string, quantity: string, unitCost?: string]

async function ask(kind: PostingKind, ...lines: Typed[]) {
  show(<StockPostingForm kind={kind} onClose={() => {}} />)
  type(kind === 'transfer' ? az['posting.from'] : az['form.field.warehouse'], 'w-1')
  if (kind === 'transfer') type(az['posting.to'], 'w-2')
  if (kind === 'receipt') type(az['form.field.supplier'], 's-1')
  lines.forEach(([product, quantity, unitCost], index) => {
    // A phone makes the line by the choice of its product; the desk has it, or adds it, first.
    const onPhone = screen.queryByLabelText(az['count.find.add'])
    if (!onPhone && index > 0) fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    const at = `(sətir ${index + 1})`
    type(onPhone ? az['count.find.add'] : `${az['form.line.product']} ${at}`, product)
    type(`${az['posting.quantity']} ${at}`, quantity)
    if (unitCost !== undefined) type(`${az['posting.unitCost']} ${at}`, unitCost)
  })
  fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
  // A receipt's money is in the company's currency, which is read when the form opens: its cost total says it has arrived.
  if (kind === 'receipt') await waitFor(() => expect(totals()[2][1]).toContain('₼'))
}

describe('asking before a receipt is posted (GH #990)', () => {
  it('has the company currency even when it answers after the question is up', async () => {
    const asked = new Promise<void>((resolve) => {
      const seen = new MutationObserver(() => {
        if (!document.querySelector('[role="alertdialog"]')) return
        seen.disconnect()
        setTimeout(resolve, 50)
      })
      seen.observe(document.body, { childList: true, subtree: true })
    })
    const answer = vi.mocked(fetch).getMockImplementation()!
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      if (String(input).includes('/api/identity/company')) await asked
      return answer(input, init)
    })

    await ask('receipt', ['p-filter', '1', '1'])

    expect(rows()[0][5]).toBe('1,00 ₼')
  })
})

describe('the question before a receipt is posted (GH #968)', () => {
  it('lists each line with its unit cost and amount, and totals one unit', async () => {
    await ask('receipt', ['p-filter', '120', '3,2'], ['p-washer', '40', '4.75'])

    expect(facts()).toEqual([
      [az['confirm.detail.document'], az['nav.item.goodsReceipt']],
      [az['form.field.warehouse'], 'Əsas anbar'],
      [az['form.field.supplier'], 'Alfa MMC'],
    ])
    expect(headings()).toEqual([
      az['form.line.no'],
      az['form.line.product'],
      az['posting.quantity'],
      az['form.line.unit'],
      az['posting.unitCost'],
      az['confirm.detail.amount'],
    ])
    await waitFor(() =>
      expect(rows()).toEqual([
        ['1', 'Filtr YF-104 FL-1', '120', 'Ədəd', '3,20', '384,00 ₼'],
        ['2', 'Şayba', '40', 'Ədəd', '4,75', '190,00 ₼'],
      ]),
    )
    expect(totals()).toEqual([
      [az['confirm.post.lines'], '2'],
      [az['confirm.post.quantity'], '160 Ədəd'],
      [az['confirm.post.cost'], '574,00 ₼'],
    ])
  })

  it('never adds two units together: one figure per unit, in the order they appear', async () => {
    await ask('receipt', ['p-oil', '45,5', '1'], ['p-filter', '2', '1'], ['p-oil', '0,25', '1'])

    expect(totals()[1]).toEqual([az['confirm.post.quantity'], '45,75 Litr · 2 Ədəd'])
  })

  it('rounds each line to 2 places and then adds, as the server does: two lines of 0.5 x 0.01 are 0.02', async () => {
    await ask('receipt', ['p-filter', '0,5', '0,01'], ['p-washer', '0,5', '0,01'])

    await waitFor(() => expect(totals()[2]).toEqual([az['confirm.post.cost'], '0,02 ₼']))
    expect(rows().map((row) => row[5])).toEqual(['0,01 ₼', '0,01 ₼'])
  })

  it('keeps every decimal of a unit cost', async () => {
    await ask('receipt', ['p-filter', '10', '0,1255'])

    expect(rows()[0][4]).toBe('0,1255')
  })

  it('gives no quantity total rather than a wrong one when a unit is not known', async () => {
    await ask('receipt', ['p-filter', '1', '1'], ['p-bare', '1', '1'])

    expect(totals()[1]).toEqual([az['confirm.post.quantity'], '—'])
  })

  it('keeps the list out of the description, lets Tab reach it, and leaves the focus on No', async () => {
    await ask('receipt', ['p-filter', '1', '1'])

    const dialog = screen.getByRole('alertdialog')
    const described = dialog
      .getAttribute('aria-describedby')!
      .split(' ')
      .map((id) => document.getElementById(id)!)
    expect(described.map((element) => element.className || element.tagName)).toEqual(['confirm-details', 'confirm-details confirm-totals', 'P'])
    expect(described.some((element) => element.contains(list()) || list().contains(element))).toBe(false)
    expect(list().getAttribute('tabindex')).toBe('0')
    await waitFor(() => expect(document.activeElement).toBe(question().getByRole('button', { name: new RegExp(`^${az['journal.confirm.no']}`) })))
    expect(dialog.closest('.modal')!.classList.contains('posting')).toBe(true)
    const violations = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })
    expect(violations.violations.map((v) => v.id)).toEqual([])
  })
})

describe('the question before an issue or a transfer is posted (GH #968)', () => {
  it.each([
    ['issue', ['p-filter', 'p-washer'], '12,5 Ədəd'],
    ['issue', ['p-filter', 'p-oil'], '10 Ədəd · 2,5 Litr'],
    ['transfer', ['p-filter', 'p-washer'], '12,5 Ədəd'],
    ['transfer', ['p-filter', 'p-oil'], '10 Ədəd · 2,5 Litr'],
  ] as const)('%s of %j shows quantities and no money', async (kind, [first, second], total) => {
    await ask(kind, [first, '10'], [second, '2,5'])

    expect(headings()).toEqual([az['form.line.no'], az['form.line.product'], az['posting.quantity'], az['form.line.unit']])
    expect(rows().map((row) => row[2])).toEqual(['10', '2,5'])
    expect(totals()).toEqual([
      [az['confirm.post.lines'], '2'],
      [az['confirm.post.quantity'], total],
    ])
    expect(screen.getByRole('alertdialog').textContent).not.toContain('₼')
  })

  it('names both warehouses of a transfer', async () => {
    await ask('transfer', ['p-filter', '1'])

    expect(facts().slice(1)).toEqual([
      [az['posting.from'], 'Əsas anbar'],
      [az['posting.to'], 'Mağaza'],
    ])
  })
})

describe('the question before a count is posted (GH #968)', () => {
  const askCount = () => fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))

  it('keeps the line table of a count in the box that scrolls it (GH #1003)', () => {
    show(<CountForm id={null} onClose={() => {}} />)

    const lines = document.querySelector('.document-lines')!
    expect(lines.parentElement!.className).toBe('line-panel')
    expect(lines.closest('section')!.className).toBe('records document count-document')
  })

  it('shows only the lines that differ, with what was expected, and says how many match (ERPCO-805)', async () => {
    show(<CountForm id={null} onClose={() => {}} />)
    type(az['form.field.warehouse'], 'w-1')
    type(`${az['form.line.product']} (sətir 1)`, 'p-oil')
    type(`${az['count.counted']} (sətir 1)`, '0')
    askCount()

    // Counted 0 of goods the books do not have: a match, so no table.
    expect(await screen.findByText(az['count.ask.same'])).toBeTruthy()
    expect(list().querySelector('table')).toBeNull()
  })

  it('looks the name and unit of a reopened count up from the product', async () => {
    show(<CountForm id="c-1" onClose={() => {}} />)
    await screen.findByRole('toolbar')
    askCount()

    await screen.findByRole('group', { name: az['confirm.post.list'] })
    expect(headings()).toEqual([az['form.line.product'], az['count.expected'], az['count.counted'], az['count.difference']])
    expect(rows()).toEqual([['Filtr YF-104FL-1', '116', '114', '−2 Ədəd']])
  })
})

describe('the question on a short screen (GH #990)', () => {
  it('scrolls its lines, and only then what is above the answers, so the totals stay in view', () => {
    const css = readFileSync(fileURLToPath(new URL(['..', 'styles', 'components.css'].join('/'), import.meta.url)), 'utf8')

    // No screen height turns the question into one block that scrolls whole.
    expect(css).not.toMatch(/\.modal\.confirm\.posting\s*\{[^}]*display: block/)
    expect(css).toMatch(/\.confirm\.posting \.confirm-body\s*\{[^}]*overflow: auto;/)
  })
})

describe('the question on a phone (GH #968)', () => {
  const phone = () =>
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: query.includes('600px'), addEventListener() {}, removeEventListener() {} }))
  const blocks = () => [...list().querySelectorAll('li')].map((item) => [...item.children].map(plain))

  it('draws each receipt line as a small block', async () => {
    phone()
    await ask('receipt', ['p-filter', '120', '3,2'])

    expect(list().querySelector('table')).toBeNull()
    await waitFor(() => expect(blocks()).toEqual([['1. Filtr YF-104 FL-1', '120 Ədəd × 3,20', '384,00 ₼']]))
  })

  it('draws an issue line as one row', async () => {
    phone()
    await ask('issue', ['p-oil', '8'])

    expect(blocks()).toEqual([['1. Yağ 5W-30 YG-1', '8 Litr']])
  })

  it('says what the figure of a count line is', async () => {
    phone()
    show(<CountForm id={null} onClose={() => {}} />)
    type(az['form.field.warehouse'], 'w-1')
    type(`${az['form.line.product']} (sətir 1)`, 'p-filter')
    type(`${az['count.counted']} (sətir 1)`, '114')
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))

    await screen.findByRole('group', { name: az['confirm.post.list'] })
    const figures = [...list().querySelectorAll('li dl > div')].map((pair) => [...pair.children].map(plain))
    expect(figures).toEqual([
      [az['count.expected'], '116'],
      [az['count.counted'], '114'],
      [az['count.difference'], '−2 Ədəd'],
    ])
  })

  it('shares the width between the two answers, 44 px high', () => {
    const rules = mediaBlock(readFileSync(fileURLToPath(new URL(['..', 'styles', 'phone.css'].join('/'), import.meta.url)), 'utf8'))

    expect(rules).toMatch(/\.confirm\.posting \.modal-actions button\s*\{[^}]*flex: 1 1 0;[^}]*min-height: 44px;/)
  })
})
