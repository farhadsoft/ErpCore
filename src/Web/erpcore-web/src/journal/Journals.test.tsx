import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PriceListsJournal, UnitsJournal, VatRatesJournal, WarehousesJournal } from './CatalogJournals'
import { DocumentsContext } from '../components/documentWindows'
import { MovementsJournal, OrdersJournal, PaymentsJournal } from './RegisterJournals'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

// The signed-in member; only the payment line asks about rights.
const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: signedIn }) }))

vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Kağız A4' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Kağız A4', code: 'A4-80', unit: 'C62' } }),
}))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** Answers every request through `answer`, and keeps the URLs asked for. */
function stubApi(answer: (url: URL) => Response | Promise<Response>) {
  const urls: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      urls.push(url)
      return answer(url)
    }),
  )
  return {
    asked: (path: string) => urls.filter((url) => url.pathname === path),
  }
}

function show(journal: ReactNode) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {journal}
    </IntlProvider>,
  )
}

// A query by role walks the whole accessibility tree, which takes seconds over a full page of 50 rows.
const bodyRows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('tbody tr'))
const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent?.replace(/\s/g, ' '))
const button = (name: string | RegExp) => screen.getByRole('button', { name })

function choosePeriod(from: string, to: string) {
  fireEvent.click(button(/^Dövr:/))
  const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
  fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: from } })
  fireEvent.change(within(dialog).getByLabelText(az['journal.period.to']), { target: { value: to } })
}

const order = (n: number, extra: object = {}) => ({
  id: `o-${n}`,
  customerId: 'k-1',
  orderDate: '2026-12-05',
  status: 'draft',
  customerName: `Alıcı ${n}`,
  number: `SF/2026/${String(n).padStart(4, '0')}`,
  lines: [{}, {}],
  ...extra,
})

describe('journals on existing APIs (ERPCO-247)', () => {
  afterEach(() => {
    signedIn.permissions = []
    cleanup()
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('lists customer orders, pages after the last row and sends the period and the search to the server', async () => {
    const full = Array.from({ length: 50 }, (_, n) => order(n))
    const api = stubApi((url) =>
      json(url.searchParams.has('cursor') ? [order(50, { status: 'invoiced', customerName: null })] : full),
    )
    show(<OrdersJournal />)

    await waitFor(() => expect(bodyRows()).toHaveLength(50))
    expect(screen.getByText('50+ sənəd')).toBeTruthy()
    expect(cells(bodyRows()[0])).toEqual([az['sales.status.draft'], '05.12.2026', 'SF/2026/0000', 'Alıcı 0', '2', '—', '—', '—', '—'])

    fireEvent.click(button(az['records.pager.next']))
    await waitFor(() => expect(bodyRows()).toHaveLength(1))
    expect(api.asked('/api/sales/orders').at(-1)!.searchParams.get('cursor')).toBe('o-49')
    expect(cells(bodyRows()[0])).toEqual([az['journal.status.invoiced'], '05.12.2026', 'SF/2026/0050', '—', '2', '—', '—', '—', '—'])
    expect(screen.getByText('51 sənəd')).toBeTruthy()
    expect(screen.getByText('51–51')).toBeTruthy()

    fireEvent.click(button(az['records.pager.previous']))
    await waitFor(() => expect(bodyRows()).toHaveLength(50))
    expect(screen.getByText('50+ sənəd')).toBeTruthy()

    choosePeriod('2026-12-01', '2026-12-31')
    // The search waits 300 ms before it asks. On a loaded machine that wait used up most of
    // waitFor's 1 s, so the test moves the clock itself (GH #809).
    vi.useFakeTimers()
    fireEvent.change(screen.getByLabelText(az['journal.filter.text']), { target: { value: 'Alıcı' } })
    await act(() => vi.advanceTimersByTimeAsync(300))
    const last = api.asked('/api/sales/orders').at(-1)!.searchParams
    vi.useRealTimers()
    expect([last.get('from'), last.get('to'), last.get('q'), last.get('cursor')]).toEqual([
      '2026-12-01',
      '2026-12-31',
      'Alıcı',
      null,
    ])
  })

  it('shows an order’s comment and creator, and remembers hidden columns for the user', async () => {
    const api = stubApi((url) =>
      url.pathname === '/api/identity/members'
        ? json([{ userId: 'u-9', email: 'seller@example.com' }])
        : json([order(1, { comment: 'Zəng edin', createdBy: 'u-9' })]),
    )
    show(<OrdersJournal userId="u-1" />)
    await screen.findByText('seller@example.com')
    expect(cells(bodyRows()[0])).toEqual([az['sales.status.draft'], '05.12.2026', 'SF/2026/0001', 'Alıcı 1', '2', 'Zəng edin', 'seller@example.com', '—', '—'])

    fireEvent.click(button(az['journal.columns']))
    fireEvent.click(screen.getByRole('checkbox', { name: az['journal.column.comment'] }))
    fireEvent.click(screen.getByRole('checkbox', { name: az['journal.column.lines'] }))
    cleanup()
    vi.useRealTimers()
    show(<OrdersJournal userId="u-1" />)
    await screen.findByText('seller@example.com')

    expect(cells(bodyRows()[0])).toEqual([az['sales.status.draft'], '05.12.2026', 'SF/2026/0001', 'Alıcı 1', 'seller@example.com', '—', '—'])
    expect(api.asked('/api/identity/members').length).toBeGreaterThan(0)
    localStorage.clear()
  })

  it('opens an order from its number, and names it by it in the toolbar and the deletion question (ERPCO-584)', async () => {
    signedIn.permissions = ['sales.write']
    stubApi(() => json([order(7)]))
    const onOpen = vi.fn()
    show(<OrdersJournal onOpen={onOpen} />)

    fireEvent.click(await screen.findByRole('button', { name: 'SF/2026/0007' }))
    expect(onOpen.mock.calls.map(([row]) => (row as { id: string }).id)).toEqual(['o-7'])
    expect(screen.getByRole('toolbar').textContent).toContain('SF/2026/0007 · 05.12.2026 · Alıcı 7')

    fireEvent.click(button(az['journal.action.markDeleted']))
    expect(screen.getByRole('alertdialog').textContent).toContain('Sifariş SF/2026/0007')
    signedIn.permissions = []
  })

  it('says nothing matches under a period, and clears it', async () => {
    const api = stubApi((url) => json(url.searchParams.has('from') ? [] : [order(1)]))
    show(<OrdersJournal />)
    await screen.findByText('Alıcı 1')

    choosePeriod('2026-12-01', '2026-12-31')
    expect(await screen.findByText(az['journal.empty.rowsFiltered'])).toBeTruthy()

    fireEvent.click(button(az['journal.filter.clear']))
    await screen.findByText('Alıcı 1')
    expect(api.asked('/api/sales/orders').at(-1)!.searchParams.has('from')).toBe(false)
  })

  it('explains a refusal, hides the count and retries', async () => {
    let allowed = false
    stubApi(() => (allowed ? json([order(1)]) : json({ title: 'Forbidden' }, 403)))
    show(<OrdersJournal />)

    expect((await screen.findByRole('alert')).textContent).toContain(az['journal.forbidden'])
    expect(screen.queryByText(/\d+\+? sənəd/)).toBeNull()
    expect(screen.queryByText(az['journal.empty.rows'])).toBeNull()

    allowed = true
    fireEvent.click(button(az['journal.retry']))
    expect(await screen.findByText('Alıcı 1')).toBeTruthy()
  })

  it('shows payments with the number and customer of each invoice, fifty at a time', async () => {
    const payments = Array.from({ length: 51 }, (_, n) => ({
      id: `pay-${n}`,
      invoiceId: n === 1 ? 'gone' : `inv-${n}`,
      paymentDate: '2026-12-06',
      method: n === 0 ? 'cash' : 'bank',
      amount: '1234.50',
      currency: 'AZN',
    }))
    const api = stubApi((url) => {
      if (url.pathname === '/api/payments/payments') {
        if (url.searchParams.has('cursor')) return json(payments.slice(50))
        const headers = { 'Content-Type': 'application/json', 'Next-Cursor': 'k-2' }
        return new Response(JSON.stringify(payments.slice(0, 50)), { status: 200, headers })
      }
      const id = url.pathname.split('/').at(-1)!
      const answer =
        id === 'gone' ? json({ title: 'Not found' }, 404) : json({ number: `No ${id}`, buyerName: 'Demo MMC' })
      // As over a network: the screen redraws with one batch of invoices while the next is still on its way.
      return new Promise<Response>((resolve) => setTimeout(() => resolve(answer), 5))
    })
    show(<PaymentsJournal />)

    // Nine delayed batches, each redrawing fifty rows: more than the default second on a busy machine.
    await waitFor(() => expect(screen.getByText('No inv-49')).toBeTruthy(), { timeout: 8000 })
    expect(bodyRows()).toHaveLength(50)
    expect(cells(bodyRows()[0])).toEqual(['06.12.2026', 'No inv-0', 'Demo MMC', 'Ödəniş', 'Nağd', '1 234,50 ₼', '—'])
    expect(cells(bodyRows()[1]).slice(1, 3)).toEqual(['—', '—'])
    expect(api.asked('/api/sales/invoices/inv-50')).toHaveLength(0)
    expect(screen.getByText('50+ sənəd')).toBeTruthy()

    fireEvent.click(button(az['records.pager.next']))
    await waitFor(() => expect(screen.getByText('No inv-50')).toBeTruthy())
    expect(bodyRows()).toHaveLength(1)
    expect(screen.getByText('51 sənəd')).toBeTruthy()
    expect(screen.getByText('51–51')).toBeTruthy()
    // Fifty rows are asked for, then those behind the mark the first answer carried.
    expect(api.asked('/api/payments/payments').map((url) => url.search)).toEqual(['?limit=50', '?limit=50&cursor=k-2'])
    // Every invoice once, in the first batch or the last: saving one batch must not ask again for those still on their way, and
    // the one that is gone is not asked for again either.
    const ids = payments.map((payment) => payment.invoiceId)
    expect(ids.map((id) => api.asked(`/api/sales/invoices/${id}`).length)).toEqual(ids.map(() => 1))
  }, 20_000)

  it('says what each row is, how the money moved and who recorded it', async () => {
    const row = (id: string, extra: object) =>
      ({ id, invoiceId: 'inv', paymentDate: '2026-12-22', method: 'cash', amount: '59.00', currency: 'AZN', ...extra })
    let mayReadNames = true
    stubApi((url) => {
      if (url.pathname === '/api/payments/payments')
        return json([
          row('r', { kind: 'refund', amount: '-59.00', createdBy: 'u-me' }),
          row('c', { kind: 'payment', method: 'card', createdBy: 'u-other' }),
          row('b', { method: 'bank', createdBy: null }),
        ])
      if (url.pathname === '/api/identity/members/names')
        return mayReadNames ? json([{ userId: 'u-other', email: 'aysel@demo.example.com' }]) : json({ title: 'Forbidden' }, 403)
      return json({ number: 'FV/1', buyerName: 'Demo MMC' })
    })
    const what = () => bodyRows().map((line) => cells(line).slice(3).map((text) => text?.replace('\u2212', '-')))

    show(<PaymentsJournal userId="u-me" />)
    await screen.findByText('aysel@demo.example.com')
    expect(what()).toEqual([
      ['Pul qaytarılması', 'Nağd', '-59,00 ₼', 'Siz'],
      ['Ödəniş', 'Kart', '59,00 ₼', 'aysel@demo.example.com'],
      ['Ödəniş', 'Bank', '59,00 ₼', '—'],
    ])

    // Without the right to read names a user still knows their own rows.
    cleanup()
    mayReadNames = false
    show(<PaymentsJournal userId="u-me" />)
    await waitFor(() => expect(bodyRows()).toHaveLength(3))
    expect(what().map((line) => line[3])).toEqual(['Siz', '—', '—'])
  })

  const paid = (card: string, cards: number, method: string | null) => {
    const all = [
      { method: 'cash', count: 1, amount: '377.60' },
      { method: 'card', count: cards, amount: card },
      { method: 'bank', count: 3, amount: '1862.04' },
    ]
    const methods = all.map((line) => (method && line.method !== method ? { ...line, count: 0, amount: '0.00' } : line))
    const total = method === 'cash' ? '377.60' : '2239.64'
    return { currency: 'AZN', count: 4 + cards, total, methods }
  }
  const receipt = { id: 'pay-1', invoiceId: 'inv', paymentDate: '2026-12-13', method: 'cash', amount: '377.60', currency: 'AZN' }
  const foot = () => Array.from(document.querySelectorAll('tfoot tr')).map((row) => row.textContent?.replace(/\s/g, ' '))

  it('adds up the payment receipts of the whole period by method, with each account card (ERPCO-951)', async () => {
    signedIn.permissions = ['payments.read', 'reporting.export', 'ledger.read']
    const api = stubApi((url) => {
      if (url.pathname === '/api/payments/payments') return json([receipt])
      if (url.pathname === '/api/payments/payments/totals') return json(paid('0.00', 0, url.searchParams.get('method')))
      if (url.pathname === '/api/ledger/roles')
        return json([
          { role: 'bank', accountCode: '223' },
          { role: 'cash', accountCode: '221' },
        ])
      return json({ number: 'FV/1', buyerName: 'Demo MMC' })
    })
    const openItem = vi.fn()
    show(<PaymentsJournal openItem={openItem} />)

    // No card money in the period: no card line. The page total gives way to the period's.
    await waitFor(() =>
      expect(foot()).toEqual([
        'Nağd, bütün dövr · 221 hesab kartı377,60 ₼',
        'Bank, bütün dövr · 223 hesab kartı1 862,04 ₼',
        'Cəmi, bütün dövr2 239,64 ₼',
      ]),
    )
    fireEvent.click(button('223 hesab kartı'))
    expect(openItem).toHaveBeenCalledWith(
      'reports',
      'reports.accountCard',
      JSON.stringify({ code: '223', period: { kind: 'all' } }),
    )

    fireEvent.change(screen.getByLabelText(az['journal.column.method']), { target: { value: 'cash' } })
    await waitFor(() => expect(foot()).toEqual(['Nağd, bütün dövr · 221 hesab kartı377,60 ₼']))
    expect(api.asked('/api/payments/payments').at(-1)!.searchParams.get('method')).toBe('cash')
    expect(api.asked('/api/payments/payments/totals').at(-1)!.searchParams.get('method')).toBe('cash')
    expect(screen.getByRole('link', { name: 'CSV' }).getAttribute('href')).toContain('method=cash')
  })

  it('shows card money of its own, links no account without the journal, and says when the totals are not ready (ERPCO-951)', async () => {
    let busy = true
    const api = stubApi((url) => {
      if (url.pathname === '/api/payments/payments') return json([receipt])
      if (url.pathname === '/api/payments/payments/totals')
        return busy ? json({ title: 'Busy', code: 'app.report_busy' }, 503) : json(paid('50.00', 1, null))
      return json({ number: 'FV/1', buyerName: 'Demo MMC' })
    })
    show(<PaymentsJournal openItem={vi.fn()} />)

    expect(await screen.findByText(az['refusal.app.report_busy'])).toBeTruthy()
    expect(foot()).toEqual([])

    busy = false
    fireEvent.click(button(az['journal.retry']))
    await waitFor(() =>
      expect(foot()).toEqual([
        'Nağd, bütün dövr377,60 ₼',
        'Kart, bütün dövr50,00 ₼',
        'Bank, bütün dövr1 862,04 ₼',
        'Cəmi, bütün dövr2 239,64 ₼',
      ]),
    )
    expect(api.asked('/api/ledger/roles')).toHaveLength(0)
  })

  it('does not ask again for an invoice that was refused or is gone, but does after another failure (GH #245)', async () => {
    const payment = (invoiceId: string) => ({
      id: `pay-${invoiceId}`,
      invoiceId,
      paymentDate: '2026-12-06',
      method: 'bank',
      amount: '10.00',
      currency: 'AZN',
    })
    const first = ['ok', 'refused', 'gone', 'broken'].map(payment)
    let broken = true
    const api = stubApi((url) => {
      if (url.pathname === '/api/payments/payments') {
        return json(url.searchParams.has('from') ? [...first, payment('new')] : first)
      }
      const id = url.pathname.split('/').at(-1)!
      if (id === 'refused') return json({ title: 'Forbidden' }, 403)
      if (id === 'gone') return json({ title: 'Not found' }, 404)
      if (id === 'broken' && broken) return json({ title: 'Server error' }, 500)
      return json({ number: `No ${id}`, buyerName: 'Demo MMC' })
    })
    show(<PaymentsJournal />)
    await screen.findByText('No ok')
    expect(cells(bodyRows()[3]).slice(1, 3)).toEqual(['—', '—'])

    broken = false
    choosePeriod('2026-12-01', '2026-12-31')
    await screen.findByText('No new')

    expect(await screen.findByText('No broken')).toBeTruthy()
    const times = (id: string) => api.asked(`/api/sales/invoices/${id}`).length
    expect({ ok: times('ok'), refused: times('refused'), gone: times('gone'), broken: times('broken') }).toEqual({
      ok: 1,
      refused: 1,
      gone: 1,
      broken: 2,
    })
  })

  it('lists stock movements, filters them by warehouse and offers no action', async () => {
    const movement = {
      id: 'm-1',
      kind: 'count_adjustment',
      warehouseId: 'w-1',
      warehouseName: 'Əsas anbar',
      productId: 'p-1',
      quantity: '-2.0000',
      unitCost: '3.2500',
      totalCost: { amount: '-6.50', currency: 'AZN' },
      occurredAt: '2026-12-06T09:30:00Z',
      documentDate: '2026-12-02',
    }
    const api = stubApi((url) =>
      url.pathname === '/api/inventory/warehouses'
        ? json([{ id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 }])
        : json({ items: [movement], nextCursor: null }),
    )
    show(<MovementsJournal />)

    await waitFor(() => expect(bodyRows()).toHaveLength(1))
    const row = cells(bodyRows()[0])
    // The document's date, then when it was posted.
    expect(row[0]).toBe('02.12.2026')
    expect(row[1]).toContain('06.12.2026')
    expect(row.slice(2, 6)).toEqual([
      az['journal.movement.countAdjustment'],
      az['sales.missing'],
      'Kağız A4 A4-80',
      'Əsas anbar',
    ])
    // The quantity loses its empty zeros and takes its unit; the unit cost keeps its four decimals (GH #967).
    expect(row.slice(6).map((cell) => cell?.replace(/\s/g, ' '))).toEqual(['−2 Ədəd', '3,2500', '−6,50 ₼'])
    expect(screen.queryByRole('button', { name: az['journal.action.create'] })).toBeNull()

    fireEvent.change(screen.getByLabelText(az['journal.column.warehouse']), { target: { value: 'w-1' } })
    await waitFor(() =>
      expect(api.asked('/api/inventory/movements').at(-1)!.searchParams.get('warehouseId')).toBe('w-1'),
    )
  })

  it('names the document of a movement and opens it (decision 210)', async () => {
    const movement = (n: number, document?: object) => ({
      id: `m-${n}`,
      kind: 'issue',
      warehouseId: 'w-1',
      warehouseName: 'Əsas anbar',
      productId: 'p-1',
      quantity: '-1',
      occurredAt: '2026-12-06T09:30:00Z',
      documentDate: '2026-12-06',
      ...(document && { document }),
    })
    stubApi((url) =>
      url.pathname === '/api/inventory/warehouses'
        ? json([])
        : json({
            items: [
              movement(1, { kind: 'invoice', id: 'i-1', number: 'SF/2026/0007' }),
              movement(2, { kind: 'opening', id: 'd-2', number: 'IQ/2026/0001' }),
              movement(3),
            ],
            nextCursor: null,
          }),
    )
    const open = vi.fn()
    signedIn.permissions = ['inventory.read', 'sales.read']
    show(
      <DocumentsContext.Provider value={{ open, holdsBack: () => false, gone: () => {} }}>
        <MovementsJournal />
      </DocumentsContext.Provider>,
    )

    await waitFor(() => expect(bodyRows()).toHaveLength(3))
    expect(bodyRows().map((row) => cells(row)[3])).toEqual(['SF/2026/0007', 'IQ/2026/0001', az['sales.missing']])
    // Opening stock has its own right: without it the number is text.
    expect(screen.queryByRole('button', { name: 'IQ/2026/0001' })).toBeNull()
    fireEvent.click(button('SF/2026/0007'))
    expect(open).toHaveBeenCalledExactlyOnceWith({ type: 'invoice', id: 'i-1' })
    signedIn.permissions = []
  })

  it('has no cost columns for stock movements that come without costs', async () => {
    const movement = {
      id: 'm-1',
      kind: 'receipt',
      warehouseId: 'w-1',
      warehouseName: 'Əsas anbar',
      productId: 'p-1',
      quantity: '2',
      occurredAt: '2026-12-06T09:30:00Z',
      documentDate: '2026-12-06',
    }
    stubApi((url) =>
      url.pathname === '/api/inventory/warehouses' ? json([]) : json({ items: [movement], nextCursor: null }),
    )
    show(<MovementsJournal />)

    await waitFor(() => expect(bodyRows()).toHaveLength(1))
    expect(cells(bodyRows()[0]).slice(6).map((cell) => cell?.replace(/\s/g, ' '))).toEqual(['2 Ədəd'])
    expect(screen.queryByText(az['journal.column.unitCost'])).toBeNull()
    expect(screen.queryByText(az['journal.column.totalCost'])).toBeNull()
  })

  it('greys an inactive warehouse without calling it marked, and has no period', async () => {
    stubApi(() =>
      json([
        { id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, kind: 'shop' },
        { id: 'w-2', code: 'OLD', name: 'Köhnə anbar', isActive: false, kind: 'warehouse' },
      ]),
    )
    show(<WarehousesJournal onOpen={() => {}} onCreate={() => {}} />)

    await waitFor(() => expect(bodyRows()).toHaveLength(2))
    expect(bodyRows()[0].className).toBe('')
    expect(bodyRows()[1].className).toBe('inactive')
    expect(cells(bodyRows()[0])).toEqual(['MAIN', 'Əsas anbar', 'Mağaza'])
    expect(cells(bodyRows()[1])).toEqual(['OLD', `Köhnə anbar${az['journal.notActive']}`, 'Anbar'])
    expect(screen.getByText('2 qeyd')).toBeTruthy()
    expect(screen.queryByRole('button', { name: /^Dövr:/ })).toBeNull()
  })

  it('lists units by name, with no UN code beside a unit that has one, and keeps the list read-only', async () => {
    const api = stubApi(() => json([{ code: 'C62' }, { code: 'MTK' }, { code: 'XYZ' }]))
    show(<UnitsJournal />)

    await waitFor(() => expect(bodyRows()).toHaveLength(3))
    // A code with no name here is all there is to show of it.
    expect(bodyRows().map(cells)).toEqual([['Ədəd'], ['Kvadrat metr'], ['XYZ']])
    expect(screen.getAllByRole('columnheader').map((header) => header.textContent)).toEqual(['Ad'])
    expect(screen.queryByRole('button', { name: az['journal.action.create'] })).toBeNull()
    expect(api.asked('/api/catalog/units')).toHaveLength(1)
  })

  it('shows VAT rates with a percent sign and marks the default one', async () => {
    const rate = {
      code: 'AZ18',
      percent: 18,
      category: 'Taxable',
      label: 'ƏDV 18%',
      validFrom: '2001-01-01',
      validTo: null,
      isEnabled: true,
      isDefault: true,
    }
    stubApi(() => json([rate, { ...rate, code: 'EX', label: null, percent: 0, category: 'Exempt', isDefault: false }]))
    show(<VatRatesJournal />)

    await waitFor(() => expect(bodyRows()).toHaveLength(2))
    expect(cells(bodyRows()[0])).toEqual([
      `ƏDV 18%${az['journal.default']}`,
      '18%',
      az['journal.vat.taxable'],
      '01.01.2001',
      '—',
      az['journal.yes'],
    ])
    expect(cells(bodyRows()[1]).slice(0, 3)).toEqual(['EX', '0%', az['journal.vat.exempt']])
  })

  it('lists price lists with their currency', async () => {
    stubApi(() => json([{ id: 'l-1', name: 'Pərakəndə', isDefault: true, currency: 'AZN' }]))
    show(<PriceListsJournal />)

    await waitFor(() => expect(bodyRows()).toHaveLength(1))
    expect(cells(bodyRows()[0])).toEqual(['Pərakəndə', 'AZN'])
    expect(screen.getByRole('heading', { name: az['nav.item.priceLists'] })).toBeTruthy()
  })
})

describe('lists that say why there is nothing to press (GH #820)', () => {
  afterEach(() => {
    cleanup()
    signedIn.permissions = []
    vi.unstubAllGlobals()
  })

  const words = az as Record<string, string>
  const why = () => document.querySelector('.off-reasons')?.textContent

  it('says that units of measure are a fixed list, and draws no empty toolbar', async () => {
    stubApi(() => json([{ code: 'C62' }]))
    show(<UnitsJournal />)

    await waitFor(() => expect(bodyRows()).toHaveLength(1))
    expect(words['journal.why.units']).toBeTruthy()
    expect(why()).toBe(words['journal.why.units'])
    expect(screen.queryByRole('toolbar')).toBeNull()
  })

  it.each([
    [['payments.write', 'payments.reverse'], 'journal.why.payments'],
    [['payments.write'], 'journal.why.payments.noReverse'],
  ] as const)('says where a payment is recorded to a member who may record one (%s)', async (permissions, key) => {
    stubApi(() => json([]))
    signedIn.permissions = [...permissions]
    show(<PaymentsJournal />)

    await screen.findByText(az['journal.empty.rows'])
    expect(words[key]).toBeTruthy()
    // A member who may reverse also has the line of the Reverse button above this one.
    expect(screen.getByText(words[key]).closest('.off-reasons')).not.toBeNull()
  })

  it('says nothing about recording a payment to a member who may not', async () => {
    stubApi(() => json([]))
    signedIn.permissions = ['payments.read']
    show(<PaymentsJournal />)

    await screen.findByText(az['journal.empty.rows'])
    // Only the line of the receipt button is there.
    expect(why()).toContain(az['print.receipt.action'])
    expect(why()).not.toContain(words['journal.why.payments'])
    expect(why()).not.toContain(words['journal.why.payments.noReverse'])
  })

  it('says what makes a stock movement on an empty list, not on an empty period', async () => {
    stubApi(() => json([]))
    show(<MovementsJournal />)

    await screen.findByText(az['journal.empty.rows'])
    expect(words['journal.empty.movementsHint']).toBeTruthy()
    expect(screen.getByText(words['journal.empty.movementsHint'])).toBeTruthy()

    choosePeriod('2026-01-01', '2026-01-31')
    await screen.findByText(az['journal.empty.rowsFiltered'])
    expect(screen.queryByText(words['journal.empty.movementsHint'])).toBeNull()
  })
})
