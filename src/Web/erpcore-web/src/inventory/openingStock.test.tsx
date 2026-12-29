import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InWindows } from '../documents/testingWindows'
import az from '../locales/az.json'
import { visibleNavigation } from '../navigation'
import { resetUnsavedChanges } from '../unsaved'
import { StockDocuments } from './StockDocuments'
import { StockPostingForm } from './StockPostingForm'

/* ERPCO-509: opening stock. */

vi.setConfig({ testTimeout: 15_000 })

const auth = vi.hoisted(() => ({ permissions: ['*'] as string[] }))

const products = vi.hoisted(() => ({
  'p-detail': { name: 'Detal', code: 'DT-1', unit: 'C62' },
  'p-oil': { name: 'Yağ filtri', code: 'YF-1', unit: 'C62' },
}))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: auth.permissions } }),
}))

vi.mock('../metadata/useRecordNames', () => ({ useRecordSummaries: () => products }))

vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    value,
    onChange,
  }: {
    ariaLabel: string
    value: string
    onChange: (id: string, label: string, row?: { unitCode?: string; code?: string }) => void
  }) => (
    <select
      aria-label={ariaLabel}
      value={value}
      onChange={(event) => {
        const id = event.target.value as keyof typeof products
        onChange(id, products[id].name, { unitCode: products[id].unit, code: products[id].code })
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
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

// The company's today is deliberately far from the device's: a date taken from the device cannot match.
const TODAY = '2025-03-17'

const money = (amount: string) => ({ amount, currency: 'AZN' })
const posted = {
  id: 'd-1',
  kind: 'opening',
  number: 'IQ/2026/0001',
  documentDate: '2026-12-01',
  status: 'posted',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  lines: [
    { lineNo: 1, productId: 'p-detail', quantity: '100.0000', unitCost: '2.0000', totalCost: money('200.00') },
    { lineNo: 2, productId: 'p-oil', quantity: '24.0000', unitCost: '6.5000', totalCost: money('156.00') },
  ],
}
const cancelled = {
  ...posted,
  cancelledAt: '2026-12-22T09:00:00Z',
  cancelledBy: 'u-1',
  reversalDocumentId: 'd-2',
  reversalLines: [
    { lineNo: 1, productId: 'p-detail', quantity: '-100.0000', unitCost: '2.0000', totalCost: money('-200.00') },
    { lineNo: 2, productId: 'p-oil', quantity: '-24.0000', unitCost: '6.5000', totalCost: money('-156.00') },
  ],
}

type Sent = { path: string; body: unknown; key: string | null }
let sent: Sent[] = []
let document_: object = posted
// Null: the list is not stubbed, so the forms name nobody and ask for no name.
let people: object[] | null = null
let answer: (path: string) => Response

beforeEach(() => {
  resetUnsavedChanges()
  auth.permissions = ['*']
  sent = []
  document_ = posted
  people = null
  localStorage.clear()
  answer = () => json(200, { number: 'IQ/2026/0001', documentDate: '2025-03-01', movements: [] })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (init?.method === 'POST') {
        sent.push({
          path: pathname,
          body: init.body ? JSON.parse(String(init.body)) : null,
          key: new Headers(init.headers).get('Idempotency-Key'),
        })
        return answer(pathname)
      }
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/identity/employees') return people ? json(200, people) : json(404, { title: 'Not stubbed' })
      if (pathname === '/api/identity/company/calendar') return json(200, { today: TODAY })
      if (pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 }])
      if (pathname === '/api/inventory/documents/d-1') return json(200, document_)
      if (pathname === '/api/inventory/documents') {
        return json(200, {
          items: [
            { ...posted, id: 'd-1', lineCount: 2 },
            { ...posted, id: 'd-3', number: 'IQ/2026/0002', lineCount: 1, cancelledAt: '2026-12-22T09:00:00Z' },
          ],
          nextCursor: null,
        })
      }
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
const press = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }))
const plain = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim()

const product = (line: number) => `${az['form.line.product']} (sətir ${line})`
const quantity = (line: number) => `${az['posting.quantity']} (sətir ${line})`
const unitCost = (line: number) => `${az['posting.unitCost']} (sətir ${line})`
const dateBox = () => screen.getByLabelText(az['journal.column.date']) as HTMLInputElement

/** Fills the form; the date is the shop's first day as typed, and `null` leaves it as it starts. */
async function fill(rows: [id: string, quantity: string, unitCost: string][], date: string | null = '2025-03-01') {
  // The company's today has arrived once the box has its bound.
  await waitFor(() => expect(dateBox().max).toBe(TODAY))
  if (date) fireEvent.change(dateBox(), { target: { value: date } })
  type(az['form.field.warehouse'], 'w-1')
  rows.forEach(([id, amount, cost], index) => {
    if (index > 0) press(new RegExp(`^${az['form.line.add']}`))
    type(product(index + 1), id)
    type(quantity(index + 1), amount)
    type(unitCost(index + 1), cost)
  })
}

const post = () => press(az['journal.action.post'])
const yes = () => press(az['journal.confirm.yes'])

describe('opening stock form', () => {
  it('starts with no date and posts nothing until one is typed, then sends it to the opening route', async () => {
    show(<StockPostingForm kind="opening" onClose={() => {}} />)
    await fill([['p-detail', '100', '2']], null)
    expect(dateBox().value).toBe('')
    post()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(plain(screen.getByRole('alert'))).toContain(az['journal.column.date'])
    expect(sent).toHaveLength(0)

    type(az['journal.column.date'], '2025-03-01')
    post()
    yes()

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].path).toBe('/api/inventory/opening-stock')
    expect(sent[0].key).toBeTruthy()
    expect(sent[0].body).toEqual({
      warehouseId: 'w-1',
      asOf: '2025-03-01',
      lines: [{ productId: 'p-detail', quantity: '100', unitCost: '2' }],
      sourceKey: expect.stringMatching(/^web:opening:/),
    })
  })

  it('refuses a later date, a free line and a repeated product before anything is sent', async () => {
    show(<StockPostingForm kind="opening" onClose={() => {}} />)
    await fill([
      ['p-detail', '100', '2'],
      ['p-oil', '24', '0'],
      ['p-detail', '12', '2'],
    ])
    fireEvent.change(dateBox(), { target: { value: '2025-03-18' } })
    post()

    const said = plain(screen.getByRole('alert'))
    expect(said).toContain(az['openingStock.fault.dateLate'])
    expect(said).toContain('Sətir 2, Yağ filtri, YF-1: vahidin maya dəyəri «0». Sıfırdan böyük')
    expect(said).toContain('Sətir 3: «Detal» təkrarlanır (sətir 1)')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(sent).toHaveLength(0)
  })

  it('says under the box whether a number is not above zero or has too many decimals', async () => {
    show(<StockPostingForm kind="opening" onClose={() => {}} />)
    await fill([
      ['p-detail', ' 1,00001 ', '2'],
      ['p-oil', '24', '0'],
    ])
    post()

    const words = az as Record<string, string>
    const notes = () => [...document.querySelectorAll('td .field-note')].map(plain)
    expect(words['openingStock.note.decimals']).toBeTruthy()
    expect(notes()).toEqual([words['openingStock.note.decimals'], words['openingStock.note.positive']])
    expect(sent).toHaveLength(0)
  })

  it('shows each line’s cost and the total', async () => {
    show(<StockPostingForm kind="opening" onClose={() => {}} />)
    await fill([
      ['p-detail', '100', '2'],
      ['p-oil', '24', '6.5'],
    ])
    await waitFor(() => expect(plain(screen.getByRole('table'))).toContain('156'))
    expect(plain(document.querySelector('.document-totals')!)).toContain('356')
  })

  it('says in the bar of a phone what the totals block says, not the sum of the finished lines (ERPCO-810)', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    show(<StockPostingForm kind="opening" onClose={() => {}} />)
    await fill([
      ['p-detail', '100', '2'],
      ['p-oil', '24', ''],
    ])
    const bar = () => plain(document.querySelector('.document-primary > .bar-sum b')!)
    expect(plain(document.querySelector('.document-totals dd')!)).toBe('—')
    expect(bar()).toBe('—')

    type(unitCost(2), '6.5')
    expect(bar()).toContain('356')
  })

  it('names every line whose product has already moved in the warehouse', async () => {
    answer = () =>
      json(409, {
        title: 'Stock has moved',
        code: 'inventory.opening_stock_moved',
        errors: { '/lines/0/productId': ['moved'], '/lines/1/productId': ['moved'] },
        products: [
          { productId: 'p-detail', documents: [{ kind: 'issue', number: 'MX/2026/0007' }], documentCount: 1 },
          {
            productId: 'p-oil',
            documents: [{ kind: 'invoice', number: 'FV/2026/0003' }, { kind: 'legacy', number: 'OLD-1' }],
            documentCount: 6,
          },
        ],
      })
    show(<StockPostingForm kind="opening" onClose={() => {}} />)
    await fill([
      ['p-detail', '100', '2'],
      ['p-oil', '24', '6.5'],
    ])
    post()
    yes()

    await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())
    const said = plain(screen.getByRole('alert'))
    expect(said).toContain('Sətir 1: «Detal», «Əsas anbar»')
    expect(said).toContain('Sətir 2: «Yağ filtri», «Əsas anbar»')
    expect(said).toContain(`Sənədlər: ${az['nav.document.kind.issue']} MX/2026/0007.`)
    expect(said).toContain(`Sənədlər: ${az['nav.document.kind.invoice']} FV/2026/0003, OLD-1 və daha 4.`)
    expect(screen.getAllByText(az['openingStock.note.moved'])).toHaveLength(2)
  })

  it('names the line whose product has goods on the way, in its own words', async () => {
    answer = () =>
      json(409, {
        title: 'Goods on the way',
        code: 'inventory.opening_stock_not_received',
        errors: { '/lines/1/productId': ['not received'] },
      })
    show(<StockPostingForm kind="opening" onClose={() => {}} />)
    await fill([
      ['p-detail', '100', '2'],
      ['p-oil', '24', '6.5'],
    ])
    post()
    yes()

    await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())
    const said = plain(screen.getByRole('alert'))
    expect(said).toContain(az['openingStock.notReceived.intro'])
    expect(said).toContain('Sətir 2: «Yağ filtri», «Əsas anbar»')
    expect(said).not.toContain('Sətir 1:')
    expect(said).toContain(az['openingStock.notReceived.next'])
    expect(screen.getAllByText(az['openingStock.note.notReceived'])).toHaveLength(1)
  })
})

describe('the hint on a receipt', () => {
  const hint = () => document.querySelector('.form-hint')!

  it('links to opening stock for who may enter it, and only names the administrator for who may not', () => {
    const openItem = vi.fn()
    show(<StockPostingForm kind="receipt" onClose={() => {}} openItem={openItem} />)
    fireEvent.click(within(hint() as HTMLElement).getByRole('button', { name: az['nav.item.openingStock'] }))
    expect(openItem).toHaveBeenCalledWith('warehouse', 'warehouse.opening')
    cleanup()

    auth.permissions = ['inventory.read', 'inventory.write']
    show(<StockPostingForm kind="receipt" onClose={() => {}} openItem={openItem} />)
    expect(plain(hint())).toBe(az['openingStock.hint.receiptNoRight'])
    expect(within(hint() as HTMLElement).queryByRole('button')).toBeNull()
  })

  it('is not on the issue form', () => {
    show(<StockPostingForm kind="issue" onClose={() => {}} />)
    expect(hint()).toBeNull()
  })
})

describe('the opening stock menu item', () => {
  const items = (...permissions: string[]) =>
    visibleNavigation({ userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions })
      .flatMap((section) => section.groups.flatMap((group) => group.items.map((item) => item.id)))

  it('needs the right to enter opening stock, not just to write stock', () => {
    expect(items('inventory.read', 'inventory.write')).not.toContain('warehouse.opening')
    expect(items('inventory.read', 'inventory.opening')).toContain('warehouse.opening')
  })

  it('leaves a member without it at a page that says who may', () => {
    auth.permissions = ['inventory.read', 'inventory.write']
    show(<InWindows><StockDocuments kind="opening" /></InWindows>)
    expect(screen.getByRole('alert').textContent).toBe(az['openingStock.forbidden'])
    expect(screen.queryByRole('table')).toBeNull()
  })
})

describe('opening stock journal and document', () => {
  const openFirst = async () => {
    show(<InWindows><StockDocuments kind="opening" /></InWindows>)
    fireEvent.click(await screen.findByRole('button', { name: 'IQ/2026/0001' }))
    await screen.findByRole('heading', { name: `${az['nav.item.openingStock']} IQ/2026/0001` })
  }
  const cancelButton = () => screen.queryByRole('button', { name: az['openingStock.cancel'] })
  /** The window in front: the list stays mounted under a document's window, with states of its own. */
  const front = () => within(document.querySelector<HTMLElement>('.window-pane:not([hidden])')!)

  it('says in the journal which document is cancelled', async () => {
    show(<InWindows><StockDocuments kind="opening" /></InWindows>)
    const second = (await screen.findByRole('button', { name: 'IQ/2026/0002' })).closest('tr')!
    expect(plain(second)).toContain(az['journal.status.cancelled'])
  })

  it('cancels after a question, then shows it cancelled with the reversing movements', async () => {
    answer = () => json(200, cancelled)
    await openFirst()
    fireEvent.click(cancelButton()!)
    expect(sent).toHaveLength(0)
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['openingStock.cancel'] }))

    await waitFor(() => expect(front().getByText(az['journal.status.cancelled'])).toBeTruthy())
    expect(sent).toEqual([{ path: '/api/inventory/opening-stock/d-1/cancel', body: null, key: expect.any(String) }])

    press(az['form.action.more'])
    const movements = plain(within(screen.getByRole('dialog')).getByRole('table'))
    expect(movements).toContain(az['journal.movement.opening'])
    expect(movements).toContain(az['journal.movement.openingCancel'])
  })

  const person = (id: string, name: string, userId: string | null, isActive = true) => ({ id, name, warehouseId: 'w-1', userId, isActive })
  const confirmCancel = async (name: string) => {
    fireEvent.click(cancelButton()!)
    const question = within(screen.getByRole('alertdialog'))
    await question.findByText(name)
    fireEvent.click(question.getByRole('button', { name: az['openingStock.cancel'] }))
  }

  it('asks about and sends the name of who takes it back', async () => {
    people = [person('e-1', 'Aysel Məmmədova', 'u-1')]
    answer = () => json(200, cancelled)
    await openFirst()
    await confirmCancel('Aysel Məmmədova')

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].body).toEqual({ employeeId: 'e-1' })
  })

  it('opens the list when the name is refused, and takes it back under the one chosen there', async () => {
    const orxan = person('e-2', 'Orxan Quliyev', null)
    people = [person('e-1', 'Aysel Məmmədova', 'u-1'), orxan]
    // Switched off after the list was read: the server knows first.
    answer = () => {
      if (sent.length > 1) return json(200, cancelled)
      people = [person('e-1', 'Aysel Məmmədova', 'u-1', false), orxan]
      return json(409, { title: 'Switched off', code: 'identity.employee_inactive' })
    }
    await openFirst()
    await confirmCancel('Aysel Məmmədova')

    const list = within(await screen.findByRole('dialog'))
    expect(list.getByRole('alert').textContent).toContain('Aysel Məmmədova')
    await waitFor(() => expect(list.queryByRole('button', { name: 'Aysel Məmmədova' })).toBeNull())
    fireEvent.click(list.getByRole('button', { name: 'Orxan Quliyev' }))
    await confirmCancel('Orxan Quliyev')

    await waitFor(() => expect(sent).toHaveLength(2))
    expect(sent[1].body).toEqual({ employeeId: 'e-2' })
  })

  it('names the products that moved since, and stays posted', async () => {
    answer = () =>
      json(409, {
        title: 'Stock has moved',
        code: 'inventory.opening_cancel_moved',
        errors: { '/lines/1/productId': ['moved'] },
        products: [{ productId: 'p-oil', documents: [{ kind: 'count', number: 'IV/2026/0002' }], documentCount: 1 }],
      })
    await openFirst()
    fireEvent.click(cancelButton()!)
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['openingStock.cancel'] }))

    await waitFor(() => expect(plain(screen.getByRole('alert'))).toContain('Sətir 2: «Yağ filtri», «Əsas anbar»'))
    expect(plain(screen.getByRole('alert'))).toContain(`Sənədlər: ${az['nav.document.kind.count']} IV/2026/0002.`)
    expect(front().getByText(az['sales.status.posted'])).toBeTruthy()
  })

  it('offers no cancel without the right', async () => {
    await openFirst()
    expect(cancelButton()).not.toBeNull()
    cleanup()

    auth.permissions = ['inventory.read']
    show(<InWindows><StockDocuments kind="opening" /></InWindows>)
    expect(screen.queryByRole('button', { name: 'IQ/2026/0001' })).toBeNull()
  })
})
