import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { SalesDocuments } from './SalesDocuments'
import { SalesOrders } from './SalesOrders'
import { json, preview, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

/*
 * Without sales.write the server refuses every create, save and deletion mark of a sales invoice or order, so the screens
 * offer none, by button or by key (GH #1178). Posting is a right of its own (sales.post), which sales.write does not carry
 * (GH #1182), and posting a credit note draft asks for sales.credit too (GH #1204).
 */

const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: session.permissions } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

const READER = ['sales.read', 'catalog.read', 'inventory.read']
const WRITER = [...READER, 'sales.write', 'sales.post']
/** Saves drafts and cannot post them. No starter role is like this; the two rights are separate all the same. */
const UNPOSTING = [...READER, 'sales.write']

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.useRealTimers()
})

const invoiceRow = {
  id: 'i-1',
  kind: 'invoice',
  status: 'draft',
  number: null,
  issueDate: '2026-12-05',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  buyerName: null,
  warehouseId: 'w-1',
  gross: '23.60',
  currency: 'AZN',
  version: 3,
}
const order = {
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  status: 'draft',
  invoiceId: null,
  markedForDeletion: false,
  version: 2,
  lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '2.000', unitPrice: '10.00', discountPercent: '0' }],
}

const api = (answers: Record<string, () => Response> = {}) =>
  stubApi({
    'GET /api/sales/invoices': () => json(200, [invoiceRow]),
    'GET /api/sales/invoices/i-1': () => json(200, stored()),
    'GET /api/sales/orders': () => json(200, [order]),
    'GET /api/sales/orders/o-1': () => json(200, order),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    ...answers,
  })

// The whole name, with the sign or key it may show: "Təsdiqlə" must not match "Təsdiqlə və bağla".
const button = (name: string) => screen.queryByRole('button', { name: new RegExp(`^(\\+ )?${name}\\s*(Ins|F9|Del|Ctrl\\+Enter|Ctrl\\+S)?$`) })
const locked = (name: string) => screen.getByRole('textbox', { name }).matches(':disabled')
const press = (key: string, more: KeyboardEventInit = {}) => fireEvent.keyDown(document.body, { key, ...more })
const writes = (server: ReturnType<typeof stubApi>) => server.calls.filter((call) => call.method !== 'GET' && !call.path.endsWith('/stock-check'))

/** The draft's row in a list, selected, so the actions that need a row are decided. */
async function selectRow() {
  fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
}

describe('the sales invoice list and sales.write', () => {
  it('offers no Create, Copy, Post or deletion mark to a reader, by button or by key', async () => {
    session.permissions = READER
    const server = api()
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )
    await selectRow()

    for (const name of ['Yarat', 'Kopyala', 'Təsdiqlə', 'Silinməyə işarələ']) expect(button(name), name).toBeNull()
    for (const key of ['Insert', 'F9', 'Delete']) press(key)
    await Promise.resolve()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(screen.queryByRole('textbox', { name: 'Qiymət 1' })).toBeNull()
    expect(writes(server)).toEqual([])
  })

  it('does not tell a reader to press Create on an empty list', async () => {
    session.permissions = READER
    api({ 'GET /api/sales/invoices': () => json(200, []) })
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )

    await screen.findByText('Hələ sənəd yoxdur.')

    expect(screen.queryByText('Yaratmaq üçün Yarat düyməsinə basın.')).toBeNull()
  })

  it('offers them with it', async () => {
    session.permissions = WRITER
    api()
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )
    await selectRow()

    for (const name of ['Yarat', 'Kopyala', 'Təsdiqlə', 'Silinməyə işarələ']) expect(button(name), name).not.toBeNull()
  })

  it('offers no Post with sales.write alone, and the rest stays', async () => {
    session.permissions = UNPOSTING
    api()
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )
    await selectRow()

    expect(button('Təsdiqlə')).toBeNull()
    for (const name of ['Yarat', 'Kopyala', 'Silinməyə işarələ']) expect(button(name), name).not.toBeNull()
  })

  it('still offers Post with sales.post alone', async () => {
    session.permissions = [...READER, 'sales.post']
    api()
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )
    await selectRow()

    expect(button('Təsdiqlə')).not.toBeNull()
    expect(button('Silinməyə işarələ')).toBeNull()
  })
})

describe('the returns list and sales.write', () => {
  it('offers no deletion mark on a draft return without it', async () => {
    session.permissions = [...READER, 'sales.credit']
    api({ 'GET /api/sales/invoices': () => json(200, [{ ...invoiceRow, kind: 'credit_note' }]) })
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )
    await selectRow()

    expect(button('Silinməyə işarələ')).toBeNull()
    press('Delete')
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })
})

describe('the customer order journal and sales.write', () => {
  it('offers no deletion mark without it, by button or by key', async () => {
    session.permissions = READER
    const server = api()
    wrap(<InWindows><SalesOrders /></InWindows>)
    await selectRow()

    expect(button('Silinməyə işarələ')).toBeNull()
    press('Delete')
    await Promise.resolve()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes(server)).toEqual([])
  })

  it('offers it with it', async () => {
    session.permissions = WRITER
    api()
    wrap(<InWindows><SalesOrders /></InWindows>)
    await selectRow()

    expect(button('Silinməyə işarələ')).not.toBeNull()
    press('Delete')
    expect(screen.getByRole('alertdialog')).toBeTruthy()
  })
})

describe('a draft customer order and sales.write', () => {
  async function open() {
    wrap(<InWindows><SalesOrders /></InWindows>)
    fireEvent.doubleClick((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
    await screen.findByRole('heading', { name: /^Sifariş/ })
  }

  it('opens locked without it: no Save, mark or invoice, no editable field, nothing sent', async () => {
    session.permissions = READER
    const server = api()
    await open()

    for (const name of ['Qiymət 1', 'Miqdar 1', 'Endirim (%) 1']) expect(locked(name), name).toBe(true)
    for (const name of ['Yadda saxla', 'Silinməyə işarələ']) expect(button(name), name).toBeNull()
    expect(screen.queryByRole('button', { name: /Əsasında yarat/ })).toBeNull()
    expect(screen.queryByRole('button', { name: /Sətir əlavə et/ })).toBeNull()
    // Still the draft it was, not an invoiced order.
    expect(screen.getByText('Qaralama', { selector: '.document-status' })).toBeTruthy()
    expect(screen.queryByText(/qaimə yaradılıb/i)).toBeNull()

    press('s', { code: 'KeyS', ctrlKey: true })
    press('Insert')
    await Promise.resolve()
    expect(writes(server)).toEqual([])
    expect(button('Bağla')).not.toBeNull()
  })

  // The preview goes out after a pause, so the clock is run past it (GH #1184). The server refuses it without sales.write,
  // and an invoiced order shows no price of its own.
  it.each([
    ['a reader', READER, order, 0],
    ['an invoiced order', WRITER, { ...order, status: 'invoiced', invoiceId: 'i-9' }, 0],
    ['a writer, on a draft', WRITER, order, 1],
  ])('asks for a price preview only where the order can be edited: %s', async (_, permissions, stored, asked) => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    session.permissions = permissions
    const server = api({
      'GET /api/sales/orders': () => json(200, [stored]),
      'GET /api/sales/orders/o-1': () => json(200, stored),
    })
    await open()
    await screen.findByRole('textbox', { name: 'Qiymət 1' })

    await vi.advanceTimersByTimeAsync(1000)

    expect(server.calls.filter((call) => call.path === '/api/sales/invoices/preview')).toHaveLength(asked)
  })

  it('can be edited with it', async () => {
    session.permissions = WRITER
    api()
    await open()

    expect(locked('Qiymət 1')).toBe(false)
    for (const name of ['Yadda saxla', 'Silinməyə işarələ']) expect(button(name), name).not.toBeNull()
    expect(screen.queryByRole('button', { name: /Əsasında yarat/ })).not.toBeNull()
  })
})

describe('a draft sales invoice and sales.write', () => {
  async function open() {
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('textbox', { name: 'Qiymət 1' })
  }

  it('opens locked for a reader: no Save, Post or mark, no editable field, nothing sent', async () => {
    session.permissions = READER
    const server = api()
    await open()

    for (const name of ['Qiymət 1', 'Miqdar 1', 'Endirim (%) 1']) expect(locked(name), name).toBe(true)
    for (const name of ['Yadda saxla', 'Təsdiqlə və bağla', 'Təsdiqlə', 'Silinməyə işarələ']) expect(button(name), name).toBeNull()
    expect(screen.queryByRole('button', { name: /Sətir əlavə et/ })).toBeNull()
    // A draft it stays: nothing says it was posted.
    expect(screen.getByText('Qaralama')).toBeTruthy()
    expect(screen.queryByText(/Təsdiqlənmiş sənəd dəyişdirilmir/)).toBeNull()

    press('s', { code: 'KeyS', ctrlKey: true })
    press('Enter', { ctrlKey: true })
    await Promise.resolve()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes(server)).toEqual([])
    expect(button('Bağla')).not.toBeNull()
  })

  it('can be edited, posted and marked with it', async () => {
    session.permissions = WRITER
    api()
    await open()

    expect(locked('Qiymət 1')).toBe(false)
    for (const name of ['Yadda saxla', 'Təsdiqlə və bağla', 'Təsdiqlə', 'Silinməyə işarələ'])
      expect(button(name), name).not.toBeNull()
  })

  it('is edited but offers no Post with sales.write alone, by button or by key', async () => {
    session.permissions = UNPOSTING
    const server = api()
    await open()

    expect(locked('Qiymət 1')).toBe(false)
    for (const name of ['Yadda saxla', 'Silinməyə işarələ']) expect(button(name), name).not.toBeNull()
    for (const name of ['Təsdiqlə və bağla', 'Təsdiqlə']) expect(button(name), name).toBeNull()
    press('Enter', { ctrlKey: true })
    await Promise.resolve()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes(server).filter((call) => call.path !== '/api/sales/invoices/preview')).toEqual([])
  })

  it('has no Post on a phone either with sales.write alone', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    session.permissions = UNPOSTING
    api()
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    const toolbar = await screen.findByRole('toolbar')
    // A finished line of a phone's sale is folded into one row (ERPCO-964).
    await screen.findByRole('button', { name: /^Süd 1 L/, expanded: false })

    expect(button('Yadda saxla')).not.toBeNull()
    expect(button('Təsdiqlə və bağla')).toBeNull()
    fireEvent.click(within(toolbar).getByRole('button', { name: 'Daha çox ▾' }))
    const menu = await screen.findByRole('menu')
    expect(menu.textContent).toContain('Silinməyə işarələ')
    expect(menu.textContent).not.toContain('Təsdiqlə')
  })

  it('is locked but still posted as stored with sales.post alone', async () => {
    session.permissions = [...READER, 'sales.post']
    const server = api({ 'POST /api/sales/invoices/i-1/post': () => json(200, {}) })
    await open()

    expect(locked('Qiymət 1')).toBe(true)
    expect(button('Yadda saxla')).toBeNull()
    fireEvent.click(button('Təsdiqlə')!)
    const question = await screen.findByRole('alertdialog')
    fireEvent.click(within(question).getByRole('button', { name: az['journal.confirm.yes'] }))

    await waitFor(() => expect(writes(server).map((call) => `${call.method} ${call.path}`)).toEqual(['POST /api/sales/invoices/i-1/post']))
  })

  it('has no Save, Post or mark on a phone either, in the bar or in the menu', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    session.permissions = READER
    api()
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    const toolbar = await screen.findByRole('toolbar')

    for (const name of ['Yadda saxla', 'Təsdiqlə və bağla']) expect(button(name), name).toBeNull()
    fireEvent.click(within(toolbar).getByRole('button', { name: 'Daha çox ▾' }))
    const menu = await screen.findByRole('menu')
    expect(menu.textContent).not.toContain('Silinməyə işarələ')
    expect(menu.textContent).not.toContain('Təsdiqlə')
  })
})

describe('a draft credit note and sales.credit', () => {
  const creditNote = stored({ kind: 'credit_note', creditKind: 'return', correctsInvoiceId: null })
  const POSTER = [...READER, 'sales.write', 'sales.post']

  async function open() {
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('textbox', { name: 'Qiymət 1' })
  }

  it('has no Post without it, by button or by key', async () => {
    session.permissions = POSTER
    const server = api({ 'GET /api/sales/invoices/i-1': () => json(200, creditNote) })
    await open()

    for (const name of ['Təsdiqlə və bağla', 'Təsdiqlə']) expect(button(name), name).toBeNull()
    press('Enter', { ctrlKey: true })
    await Promise.resolve()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes(server)).toEqual([])
  })

  it('has no Post on a phone without it either', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    session.permissions = POSTER
    api({ 'GET /api/sales/invoices/i-1': () => json(200, creditNote) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    const toolbar = await screen.findByRole('toolbar')
    await screen.findByRole('textbox', { name: 'Qiymət 1' })

    expect(button('Təsdiqlə və bağla')).toBeNull()
    fireEvent.click(within(toolbar).getByRole('button', { name: 'Daha çox ▾' }))
    const menu = await screen.findByRole('menu')
    expect(menu.textContent).not.toContain('Təsdiqlə')
  })

  it('is posted with it, by button and by key', async () => {
    session.permissions = [...POSTER, 'sales.credit']
    api({ 'GET /api/sales/invoices/i-1': () => json(200, creditNote) })
    await open()

    for (const name of ['Təsdiqlə və bağla', 'Təsdiqlə']) expect(button(name), name).not.toBeNull()
    press('Enter', { ctrlKey: true })
    expect(await screen.findByRole('alertdialog')).toBeTruthy()
  })

  it('leaves an invoice draft postable without it', async () => {
    session.permissions = POSTER
    api()
    await open()

    for (const name of ['Təsdiqlə və bağla', 'Təsdiqlə']) expect(button(name), name).not.toBeNull()
  })
})
