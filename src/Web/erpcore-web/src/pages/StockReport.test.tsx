import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { ReportsPage } from './ReportsPage'

const member = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: member }) }))

/* The stock report grouped by warehouse and product, with its settings dialog. */

const reconciliation = {
  matches: true,
  subLedger: '0.00',
  ledger: '0.00',
  difference: '0.00',
  pendingPostings: 0,
  unresolvedFailures: 0,
  notPostedToLedger: '0.00',
  currency: 'AZN',
  note: null,
}

const row = (warehouse: string, product: string, quantity: string, value: string) => ({
  warehouseId: `id-${warehouse}`,
  warehouseName: warehouse,
  productId: `id-${product}`,
  productName: product,
  quantity,
  value,
})

// The subtotals and totals are deliberately not the sums of the rows: a figure on screen must be the server's.
const byWarehouse = {
  groups: [
    { id: 'id-Main', name: 'Main', quantity: '70', value: '700.00' },
    { id: 'id-Branch', name: 'Branch', quantity: '-2', value: '-0.00' },
  ],
  rows: [row('Main', 'Tea', '5', '50.00'), row('Main', 'Coffee', '1', '10.00'), row('Branch', 'Tea', '-2', '-20.00')],
}

const byProduct = {
  groups: [{ id: 'id-Tea', name: 'Tea', quantity: '3', value: '30.00' }],
  rows: [row('Main', 'Tea', '5', '50.00'), row('Branch', 'Tea', '-2', '-20.00')],
}

/** Answers the report (`pageSize` rows at a time) and the warehouse list; keeps the query of every report request. */
function stubApi(pageSize = 100) {
  const queries: URLSearchParams[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200 })
      if (url.pathname === '/api/inventory/warehouses') {
        return json([
          { id: 'id-Main', code: 'M', name: 'Main' },
          { id: 'id-Branch', code: 'B', name: 'Branch' },
        ])
      }

      if (url.pathname === '/api/reporting/stock/reconciliation') return json({ reconciliation })
      if (url.pathname !== '/api/reporting/stock') return new Response('{}', { status: 500 })
      queries.push(url.searchParams)
      const groupBy = url.searchParams.get('groupBy')
      const all = groupBy === 'product' ? byProduct : byWarehouse
      const from = Number(url.searchParams.get('cursor') ?? 0)
      const next = from + pageSize < all.rows.length ? String(from + pageSize) : null
      return json({
        asOf: url.searchParams.get('asOf'),
        currency: 'AZN',
        groupBy,
        rows: all.rows.slice(from, from + pageSize),
        groups: all.groups,
        totalQuantity: '99',
        totalValue: '990.00',
        nextCursor: next,
      })
    }),
  )
  return queries
}

function open(userId = 'u-1', tenantId = 't-1') {
  return render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <ReportsPage initialTab="stock" userId={userId} tenantId={tenantId} />
    </IntlProvider>,
  )
}

const table = () => screen.findByRole('table')

/** The body rows of the report as the text of their cells. */
async function lines(): Promise<string[][]> {
  const [, ...rows] = within(await table()).getAllByRole('row')
  return rows.map((line) => [...line.children].map((cell) => (cell.textContent ?? '').replace(/[▸▾]/g, '').trim()))
}

async function settings(change: (dialog: HTMLElement) => void) {
  fireEvent.click(screen.getByRole('button', { name: en['reports.stock.settings'] }))
  const dialog = await screen.findByRole('dialog')
  change(dialog)
  fireEvent.click(within(dialog).getByRole('button', { name: en['reports.stock.generate'] }))
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
}

const box = (dialog: HTMLElement, name: string) => within(dialog).getByRole('checkbox', { name })
const today = new Date().toISOString().slice(0, 10)

describe('the stock report', () => {
  afterEach(() => {
    cleanup()
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  it('shows warehouse groups with their products under them, in the server’s figures', async () => {
    const queries = stubApi()
    open()

    expect(await lines()).toEqual([
      ['Main', '70', '700.00'],
      ['Tea', '5', '50.00'],
      ['Coffee', '1', '10.00'],
      ['Branch', '−2', '0.00'],
      ['Tea', '−2', '−20.00'],
      [en['reports.total'], '99', '990.00'],
    ])
    expect(queries[0].get('groupBy')).toBe('warehouse')
    expect(queries[0].get('asOf')).toBe(today)
  })

  it('shows each row’s unit, and no total where the units differ', async () => {
    const tea = { ...row('Main', 'Tea', '5', '50.00'), unit: 'KGM' }
    const cup = { ...row('Main', 'Cup', '2', '10.00'), unit: 'C62' }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = new URL(String(input), 'http://localhost')
        const body =
          url.pathname === '/api/reporting/stock'
            ? {
                asOf: url.searchParams.get('asOf'),
                currency: 'AZN',
                groupBy: 'warehouse',
                rows: [
                  { ...tea, reserved: '1', free: '4' },
                  { ...cup, reserved: '0', free: '2' },
                ],
                groups: [{ id: 'id-Main', name: 'Main', quantity: null, unit: null, value: '60.00', reserved: null, free: null }],
                totalQuantity: null,
                totalUnit: null,
                totalValue: '60.00',
                totalReserved: null,
                totalFree: null,
                nextCursor: null,
              }
            : []
        return new Response(JSON.stringify(body), { status: 200 })
      }),
    )
    open()

    expect(await lines()).toEqual([
      ['Main', '—', '—', '—', '60.00'],
      ['Tea', `5 ${en['unit.KGM']}`, `1 ${en['unit.KGM']}`, `4 ${en['unit.KGM']}`, '50.00'],
      ['Cup', `2 ${en['unit.C62']}`, `0 ${en['unit.C62']}`, `2 ${en['unit.C62']}`, '10.00'],
      [en['reports.total'], '—', '—', '—', '60.00'],
    ])
  })

  it('reads every page before it shows the rows', async () => {
    const queries = stubApi(1)
    open()

    expect(await lines()).toHaveLength(6)
    expect(queries.map((query) => query.get('cursor'))).toEqual([null, '1', '2'])
  })

  it('collapses a group to its subtotal and expands it again', async () => {
    stubApi()
    open()

    const main = within(await table()).getByRole('button', { name: 'Main' })
    expect(main.getAttribute('aria-expanded')).toBe('true')
    fireEvent.click(main)
    expect(main.getAttribute('aria-expanded')).toBe('false')
    expect((await lines()).map((line) => line[0])).toEqual(['Main', 'Branch', 'Tea', en['reports.total']])
    expect((await lines())[0]).toEqual(['Main', '70', '700.00'])

    fireEvent.click(main)
    expect(await lines()).toHaveLength(6)
  })

  it('marks negative figures red, but not a negative zero, and not when the setting is off', async () => {
    stubApi()
    open()

    const red = async () => [...(await table()).querySelectorAll('.negative')].map((cell) => cell.textContent)
    expect(await red()).toEqual(['−2', '−2', '−20.00'])

    await settings((dialog) => fireEvent.click(box(dialog, en['reports.stock.negativeRed'])))
    expect(await red()).toEqual([])
  })

  it('sends the grouping, date and filters of the dialog to the report and its downloads', async () => {
    const queries = stubApi()
    open()
    await table()

    await settings((dialog) => {
      fireEvent.change(within(dialog).getByLabelText(en['reports.asOf']), { target: { value: '2026-01-31' } })
      fireEvent.change(within(dialog).getByLabelText(en['reports.stock.grouping']), { target: { value: 'product' } })
      fireEvent.change(within(dialog).getByLabelText(en['reports.stock.warehouse']), { target: { value: 'id-Branch' } })
      fireEvent.change(within(dialog).getByLabelText(en['reports.stock.product']), { target: { value: ' te ' } })
    })

    await waitFor(() => expect(screen.getByRole('columnheader', { name: en['reports.stock.column.productWarehouse'] })).toBeTruthy())
    const expected = { asOf: '2026-01-31', groupBy: 'product', warehouseId: 'id-Branch', product: 'te', split: 'true' }
    expect(Object.fromEntries(queries.at(-1)!)).toEqual({ ...expected, reconciliation: 'false', all: 'true' })
    const csv = new URL((await screen.findByRole('link', { name: 'CSV' })).getAttribute('href')!, 'http://localhost')
    expect(csv.pathname).toBe('/api/reporting/stock/export')
    expect(Object.fromEntries(csv.searchParams)).toEqual({ ...expected, format: 'csv' })
    expect(await screen.findByText(en['reports.note.unfilteredOnly'])).toBeTruthy()
    expect(screen.getByText(/Warehouse: Branch/).textContent).toContain('te')
  })

  it('shows only group totals without detail rows, and hides the totals and a column it is told to', async () => {
    stubApi()
    open()
    await table()

    await settings((dialog) => {
      fireEvent.click(box(dialog, en['reports.stock.detailRows']))
      fireEvent.click(box(dialog, en['reports.stock.grandTotals']))
      fireEvent.click(box(dialog, en['reports.column.quantity']))
    })

    await waitFor(async () =>
      expect(await lines()).toEqual([
        ['Main', '700.00'],
        ['Branch', '0.00'],
      ]),
    )
    expect(within(await table()).queryByRole('button')).toBeNull()
  })

  it('does not let both indicators be switched off', async () => {
    stubApi()
    open()
    await table()

    fireEvent.click(screen.getByRole('button', { name: en['reports.stock.settings'] }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(box(dialog, en['reports.column.quantity']))
    expect((box(dialog, en['reports.column.value']) as HTMLInputElement).disabled).toBe(true)
  })

  it('changes nothing when the dialog is cancelled', async () => {
    const queries = stubApi()
    open()
    await table()

    fireEvent.click(screen.getByRole('button', { name: en['reports.stock.settings'] }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(box(dialog, en['reports.stock.detailRows']))
    fireEvent.click(within(dialog).getByRole('button', { name: en['journal.confirm.cancel'] }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(await lines()).toHaveLength(6)
    expect(queries).toHaveLength(1)
  })

  it('reads the report again on Generate', async () => {
    const queries = stubApi()
    open()
    await table()

    fireEvent.click(screen.getByRole('button', { name: en['reports.stock.generate'] }))
    await waitFor(() => expect(queries).toHaveLength(2))
  })

  it('remembers the settings per user, but not the date', async () => {
    const queries = stubApi()
    const first = open()
    await table()
    await settings((dialog) => {
      fireEvent.change(within(dialog).getByLabelText(en['reports.asOf']), { target: { value: '2026-01-31' } })
      fireEvent.change(within(dialog).getByLabelText(en['reports.stock.grouping']), { target: { value: 'product' } })
      fireEvent.click(box(dialog, en['reports.stock.grandTotals']))
    })
    first.unmount()

    const before = queries.length
    const second = open()
    await waitFor(() => expect(queries.length).toBeGreaterThan(before))
    expect(queries.at(-1)!.get('groupBy')).toBe('product')
    expect(queries.at(-1)!.get('asOf')).toBe(today)
    expect((await lines()).map((line) => line[0])).not.toContain(en['reports.total'])
    second.unmount()

    open('u-2')
    expect((await lines()).map((line) => line[0])).toContain(en['reports.total'])
    expect(queries.at(-1)!.get('groupBy')).toBe('warehouse')
  })

  it('keeps one company’s filters out of another company', async () => {
    const queries = stubApi()
    const first = open('u-1', 't-1')
    await table()
    await settings((dialog) => {
      fireEvent.change(within(dialog).getByLabelText(en['reports.stock.warehouse']), { target: { value: 'id-Branch' } })
      fireEvent.change(within(dialog).getByLabelText(en['reports.stock.product']), { target: { value: 'te' } })
    })
    await waitFor(() => expect(queries.at(-1)!.get('warehouseId')).toBe('id-Branch'))
    first.unmount()

    const before = queries.length
    const other = open('u-1', 't-2')
    await table()
    expect(queries[before].get('warehouseId')).toBeNull()
    expect(queries[before].get('product')).toBeNull()
    other.unmount()

    const again = queries.length
    open('u-1', 't-1')
    await table()
    expect(queries[again].get('warehouseId')).toBe('id-Branch')
    expect(queries[again].get('product')).toBe('te')
  })

  it('starts from the defaults when what was remembered cannot be read', async () => {
    localStorage.setItem('erpcore.reports.stock.t-1.u-1', '{"groupBy":"moon","quantity":false,"value":false')
    const queries = stubApi()
    open()

    expect(await lines()).toHaveLength(6)
    expect(queries[0].get('groupBy')).toBe('warehouse')
  })
})

/* What open orders reserve, and what is left. The server sends the figures for today only. */
describe('the stock report with reservations', () => {
  afterEach(() => {
    cleanup()
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  const held = (warehouse: string | null, product: string, quantity: string, reserved: string, free: string) => ({
    // The server names that line in English; a different name here shows that the screen words it itself.
    ...row(warehouse ?? 'as-sent', product, quantity, '0.00'),
    warehouseId: warehouse === null ? null : `id-${warehouse}`,
    reserved,
    free,
  })
  const group = (id: string | null, name: string, quantity: string, reserved: string, free: string) => ({
    id,
    name,
    quantity,
    value: '0.00',
    reserved,
    free,
  })

  function stubReserved(groupBy: 'warehouse' | 'product') {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = new URL(String(input), 'http://localhost')
        const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200 })
        if (url.pathname === '/api/inventory/warehouses') return json([{ id: 'id-Main', code: 'M', name: 'Main' }])
        return json({
          asOf: url.searchParams.get('asOf'),
          currency: 'AZN',
          groupBy,
          rows: [held('Main', 'Tea', '5', '7', '-2'), held(null, 'Tea', '0', '1', '-1')],
          groups:
            groupBy === 'warehouse'
              ? [group('id-Main', 'Main', '5', '7', '-2'), group(null, 'as-sent', '0', '1', '-1')]
              : [group('id-Tea', 'Tea', '5', '8', '-3')],
          totalQuantity: '5',
          totalValue: '0.00',
          totalReserved: '8',
          totalFree: '-3',
          nextCursor: null,
        })
      }),
    )
  }

  const headings = async () => within(await table()).getAllByRole('columnheader').map((cell) => cell.textContent)

  it('shows reserved and free for rows, groups and the total, a shortfall in red', async () => {
    stubReserved('warehouse')
    open()

    expect(await lines()).toEqual([
      ['Main', '5', '7', '−2', '0.00'],
      ['Tea', '5', '7', '−2', '0.00'],
      [en['reports.stock.noWarehouse'], '0', '1', '−1', '0.00'],
      ['Tea', '0', '1', '−1', '0.00'],
      [en['reports.total'], '5', '8', '−3', '0.00'],
    ])
    expect(await headings()).toEqual([
      en['reports.stock.column.warehouseProduct'],
      en['reports.column.quantity'],
      en['reports.column.reserved'],
      en['reports.column.free'],
      en['reports.column.value'],
    ])
    expect(within(await table()).getAllByText('−3')[0].className).toBe('negative')
  })

  it('folds the group without a warehouse on its own', async () => {
    stubReserved('warehouse')
    open()

    fireEvent.click(within(await table()).getByRole('button', { name: en['reports.stock.noWarehouse'] }))
    expect((await lines()).map((line) => line[0])).toEqual(['Main', 'Tea', en['reports.stock.noWarehouse'], en['reports.total']])
  })

  it('names the line without a warehouse under its product', async () => {
    stubReserved('product')
    open()

    expect((await lines()).map((line) => line[0])).toEqual(['Tea', 'Main', en['reports.stock.noWarehouse'], en['reports.total']])
  })

  it('leaves the two columns out together with the quantity', async () => {
    stubReserved('warehouse')
    open()
    await table()

    await settings((dialog) => fireEvent.click(box(dialog, en['reports.column.quantity'])))
    await waitFor(async () =>
      expect(await headings()).toEqual([en['reports.stock.column.warehouseProduct'], en['reports.column.value']]),
    )
  })

  it('has no reservation columns when the server sends none, as for a past date', async () => {
    stubApi()
    open()

    expect(await headings()).toEqual([
      en['reports.stock.column.warehouseProduct'],
      en['reports.column.quantity'],
      en['reports.column.value'],
    ])
  })
})

describe('the comparison with the journal comes after the rows (ERPCO-728)', () => {
  afterEach(() => {
    cleanup()
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  const agreed = { ...reconciliation, subLedger: '990.00', ledger: '990.00' }
  const words = () => document.body.textContent!.replaceAll('\u00a0', ' ')

  /** The report as `stubApi` gives it; each comparison is held until the test answers it. */
  function holdChecks() {
    stubApi()
    const report = vi.mocked(fetch).getMockImplementation()!
    const checks: { url: URL; signal?: AbortSignal | null; answer: (body: unknown, status?: number) => void }[] = []
    vi.mocked(fetch).mockImplementation((input, init) => {
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname !== '/api/reporting/stock/reconciliation') return report(input, init)
      return new Promise((resolve) =>
        checks.push({ url, signal: init?.signal, answer: (body, status = 200) => resolve(new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })) }),
      )
    })
    return checks
  }

  it('shows the rows while the comparison is still being made, then its answer', async () => {
    const checks = holdChecks()
    open()

    expect(await lines()).toHaveLength(6)
    expect(screen.getByText(en['reports.stock.ledger.checking'])).toBeTruthy()
    expect(words()).not.toContain('matches the journal')
    await waitFor(() => expect(checks).toHaveLength(1))
    expect(checks[0].url.search).toBe(`?asOf=${today}`)

    checks[0].answer({ reconciliation: agreed })
    await waitFor(() => expect(words()).toContain('Stock value matches the journal: 990.00 AZN'))
    expect(screen.queryByText(en['reports.stock.ledger.checking'])).toBeNull()
    expect(checks).toHaveLength(1)
  })

  it('says that it could not compare, keeps the rows, and compares again on "Try again"', async () => {
    const checks = holdChecks()
    open()
    await waitFor(() => expect(checks).toHaveLength(1))
    checks[0].answer({ title: 'Down' }, 500)

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(en['reports.stock.ledger.checkFailed'].replace('{reason}', en['problem.noAnswer']))
    // The status stays for support, under the technical details.
    expect(alert.parentElement!.querySelector('p')!.textContent).not.toContain('HTTP')
    expect(alert.parentElement!.querySelector('.state-details')!.textContent).toContain('HTTP 500')
    expect(await lines()).toHaveLength(6)

    fireEvent.click(within(alert).getByRole('button', { name: en['journal.retry'] }))
    await waitFor(() => expect(checks).toHaveLength(2))
    checks[1].answer({ reconciliation: agreed })
    await waitFor(() => expect(words()).toContain('matches the journal'))
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('says in its own words that the comparison waits behind another large report (ERPCO-738)', async () => {
    const checks = holdChecks()
    open()
    await waitFor(() => expect(checks).toHaveLength(1))
    checks[0].answer({ title: 'Server words', code: 'app.report_busy' }, 503)

    // What failed, and why; a quiet hint, not a fault (ERPCO-746).
    const said = await screen.findByText(en['reports.stock.ledger.checkFailed'].replace('{reason}', en['refusal.app.report_busy']))
    expect(said.closest('[role]')!.getAttribute('role')).toBe('status')
    expect(said.closest('.state-banner')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(words()).not.toContain('Server words')
    expect(await lines()).toHaveLength(6)
  })

  it('offers no retry where the comparison is too much data', async () => {
    const checks = holdChecks()
    open()
    await waitFor(() => expect(checks).toHaveLength(1))
    checks[0].answer({ title: 'Server words', code: 'app.report_too_large' }, 503)

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe(en['reports.stock.ledger.checkFailed'].replace('{reason}', en['refusal.app.report_too_large']))
  })

  it('does not show the last answer beside the rows of another date', async () => {
    const checks = holdChecks()
    open()
    await waitFor(() => expect(checks).toHaveLength(1))
    checks[0].answer({ reconciliation: agreed })
    await waitFor(() => expect(words()).toContain('matches the journal'))

    await settings((dialog) => fireEvent.change(within(dialog).getByLabelText(en['reports.asOf']), { target: { value: '2026-01-31' } }))
    await waitFor(() => expect(checks).toHaveLength(2))
    expect(words()).not.toContain('matches the journal')
    expect(screen.getByText(en['reports.stock.ledger.checking'])).toBeTruthy()
  })

  it('compares again when the same report is generated again', async () => {
    const checks = holdChecks()
    open()
    await waitFor(() => expect(checks).toHaveLength(1))
    checks[0].answer({ reconciliation: agreed })
    await waitFor(() => expect(words()).toContain('matches the journal'))

    await settings(() => {})
    await waitFor(() => expect(checks).toHaveLength(2))
    expect(checks[1].url.search).toBe(checks[0].url.search)
    expect(words()).not.toContain('matches the journal')
    checks[1].answer({ reconciliation: { ...agreed, subLedger: '980.00', ledger: '980.00' } })
    await waitFor(() => expect(words()).toContain('Stock value matches the journal: 980.00 AZN'))
  })

  it('does not say that it is comparing when a filter hides the comparison', async () => {
    const checks = holdChecks()
    open()
    await waitFor(() => expect(checks).toHaveLength(1))

    await settings((dialog) => fireEvent.change(within(dialog).getByLabelText(en['reports.stock.product']), { target: { value: 'Tea' } }))
    await waitFor(() => expect(checks).toHaveLength(2))
    expect(screen.queryByText(en['reports.stock.ledger.checking'])).toBeNull()
  })

  it('drops the comparison of a report that was generated again', async () => {
    const checks = holdChecks()
    open()
    await waitFor(() => expect(checks).toHaveLength(1))

    await settings((dialog) => fireEvent.change(within(dialog).getByLabelText(en['reports.asOf']), { target: { value: '2026-01-31' } }))
    await waitFor(() => expect(checks).toHaveLength(2))
    expect(checks[0].signal?.aborted).toBe(true)
    expect(checks[1].url.search).toBe('?asOf=2026-01-31')
    checks[0].answer({ reconciliation: { ...agreed, subLedger: '1.00' } })
    checks[1].answer({ reconciliation: agreed })
    await waitFor(() => expect(words()).toContain('Stock value matches the journal: 990.00 AZN'))
    expect(words()).not.toContain('journal: 1.00')
  })
})

describe('a stock difference, to a member who reads the journal (decision 224)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    localStorage.clear()
    member.permissions = ['*']
  })

  const differs = { ...reconciliation, matches: false, subLedger: '990.00', ledger: '900.00', difference: '90.00' }

  function openDiffering(onOpenMonthEnd: () => void) {
    stubApi()
    const report = vi.mocked(fetch).getMockImplementation()!
    vi.mocked(fetch).mockImplementation((input, init) =>
      String(input).includes('/reconciliation') ? Promise.resolve(new Response(JSON.stringify({ reconciliation: differs }))) : report(input, init),
    )
    render(
      <IntlProvider locale="en" messages={en} defaultLocale="en">
        <ReportsPage initialTab="stock" userId="u-1" tenantId="t-1" onOpenMonthEnd={onOpenMonthEnd} />
      </IntlProvider>,
    )
  }

  it('offers Month end and no longer says to tell an accountant', async () => {
    const onOpenMonthEnd = vi.fn()
    openDiffering(onOpenMonthEnd)

    fireEvent.click(await screen.findByRole('button', { name: en['nav.item.monthEnd'] }))

    expect(onOpenMonthEnd).toHaveBeenCalled()
    expect(document.body.textContent).not.toMatch(/tell your accountant/i)
  })

  it('keeps the advice for a member who cannot read the journal', async () => {
    member.permissions = ['reporting.stock', 'inventory.cost.read']
    openDiffering(() => undefined)

    await waitFor(() => expect(document.body.textContent).toMatch(/tell your accountant/i))
    expect(screen.queryByRole('button', { name: en['nav.item.monthEnd'] })).toBeNull()
  })
})

describe('Stock report without the right to see costs (GH #1036)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    localStorage.clear()
    member.permissions = ['*']
  })

  it('shows quantities only: no value column, no choice of it and no reconciliation', async () => {
    member.permissions = ['reporting.stock']
    // Remembered from the time the member could see the value alone.
    localStorage.setItem('erpcore.reports.stock.t-1.u-1', JSON.stringify({ quantity: false, value: true }))
    const line = { warehouseId: 'id-Main', warehouseName: 'Main', productId: 'id-Tea', productName: 'Tea', quantity: '5', unit: null, value: null }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today }))
        if (!String(input).startsWith('/api/reporting/stock')) return new Response('[]')
        return new Response(
          JSON.stringify({
            asOf: today,
            currency: 'AZN',
            groupBy: 'warehouse',
            rows: [line],
            groups: [{ id: 'id-Main', name: 'Main', quantity: '5', unit: null, value: null }],
            totalQuantity: '5',
            totalValue: null,
            nextCursor: null,
          }),
        )
      }),
    )
    open()

    expect(await lines()).toEqual([
      ['Main', '5'],
      ['Tea', '5'],
      ['Total', '5'],
    ])
    expect(screen.queryByRole('columnheader', { name: en['reports.column.value'] })).toBeNull()
    expect(screen.queryByText(/journal/i)).toBeNull()
    expect(vi.mocked(fetch).mock.calls.filter(([input]) => String(input).includes('/reconciliation'))).toEqual([])

    fireEvent.click(screen.getByRole('button', { name: en['reports.stock.settings'] }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).queryByRole('checkbox', { name: en['reports.column.value'] })).toBeNull()
  })
})

describe('goods on the way in the stock report', () => {
  afterEach(() => {
    cleanup()
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  const way = (direction: 'to' | 'back', quantity: string, value: string) => ({
    ...row('Branch', 'Tea', quantity, value),
    onTheWay: direction,
  })
  const subtotal = (direction: 'to' | 'back' | null, quantity: string, value: string) => ({
    warehouseId: direction === null ? null : 'id-Branch',
    warehouseName: direction === null ? null : 'Branch',
    onTheWay: direction,
    quantity,
    unit: null,
    value,
  })

  // The subtotals are deliberately not the sums of the rows: they are the server's.
  function answer(inTotal: boolean) {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = new URL(String(input), 'http://localhost')
        const body =
          url.pathname === '/api/reporting/stock'
            ? {
                asOf: url.searchParams.get('asOf'),
                currency: 'AZN',
                groupBy: 'warehouse',
                rows: [row('Branch', 'Tea', '5', '50.00'), way('to', '4', '40.00'), way('back', '1', '10.00')],
                groups: [{ id: 'id-Branch', name: 'Branch', quantity: '5', value: '50.00' }],
                onTheWayGroups: [subtotal('to', '40', '41.00'), subtotal('back', '10', '11.00')],
                onTheWayTotal: subtotal(null, '50', '52.00'),
                onTheWayInTotal: inTotal,
                totalQuantity: '5',
                totalValue: inTotal ? '102.00' : '50.00',
                nextCursor: null,
              }
            : []
        return new Response(JSON.stringify(body), { status: 200 })
      }),
    )
  }

  const to = en['reports.stock.way.to'].replace('{name}', 'Branch')
  const back = en['reports.stock.way.back'].replace('{name}', 'Branch')

  it('gives them groups of their own after the warehouses, and says how much of the total they are', async () => {
    answer(true)
    open()

    expect(await lines()).toEqual([
      ['Branch', '5', '50.00'],
      ['Tea', '5', '50.00'],
      [to, '40', '41.00'],
      ['Tea', '4', '40.00'],
      [back, '10', '11.00'],
      ['Tea', '1', '10.00'],
      [en['reports.total'], '5', '102.00'],
    ])
    expect(screen.getByText(/Of which on the way:.*52\.00/)).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: to }))
    expect((await lines()).map((line) => line[0])).toEqual(['Branch', 'Tea', to, back, 'Tea', en['reports.total']])
  })

  it('keeps them in a table of their own, with its own total, when the total above leaves them out', async () => {
    answer(false)
    open()

    const apart = await screen.findByRole('table', { name: en['reports.stock.way.apart'] })
    const [main] = screen.getAllByRole('table')
    expect(within(main).queryByText(to)).toBeNull()
    expect(within(apart).getByText(to)).toBeTruthy()
    const total = within(apart).getByText(en['reports.stock.way.total']).closest('tr')!
    expect([...total.children].map((cell) => cell.textContent)).toEqual([en['reports.stock.way.total'], '50', '52.00'])
    expect(screen.queryByText(/Of which on the way/)).toBeNull()
  })
})

describe('series and states in the stock report (ERPCO-679)', () => {
  afterEach(() => {
    cleanup()
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  const fresh = { state: 'New', canBeSold: true }
  const damaged = { state: 'Damaged', stateId: 'st-1', canBeSold: false }
  const l2409 = { characteristicId: 'c-1', characteristic: 'L-2409' }
  const l2411 = { characteristicId: 'c-2', characteristic: 'L-2411' }

  const plain = (product: string, quantity: string, value: string) => ({
    ...row('Main', product, quantity, value),
    reserved: '0',
    free: quantity,
  })

  const rows = [
    {
      ...row('Main', 'Wallpaper', '30', '450.00'),
      unit: 'C62',
      reserved: '4',
      free: '26',
      sellableQuantity: '28',
      parts: [
        { ...fresh, quantity: '10' },
        { ...fresh, ...l2409, quantity: '6' },
        { ...fresh, ...l2411, quantity: '12' },
        { ...damaged, ...l2411, quantity: '2' },
      ],
    },
    { ...plain('Paint', '2', '52.00'), sellableQuantity: '0', parts: [{ ...damaged, quantity: '2' }] },
    plain('Glue', '40', '112.00'),
  ]

  function stubSplit(shown: object[] = rows) {
    const queries: URLSearchParams[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = new URL(String(input), 'http://localhost')
        const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200 })
        if (url.pathname === '/api/inventory/warehouses') return json([{ id: 'id-Main', code: 'M', name: 'Main' }])
        if (url.pathname === '/api/reporting/stock/reconciliation') return json({ reconciliation })
        if (url.pathname !== '/api/reporting/stock') return new Response('{}', { status: 500 })
        queries.push(url.searchParams)
        return json({
          asOf: url.searchParams.get('asOf'),
          currency: 'AZN',
          groupBy: 'warehouse',
          rows: shown,
          groups: [{ id: 'id-Main', name: 'Main', quantity: '72', reserved: '4', free: '68', value: '614.00' }],
          totalQuantity: '72',
          totalValue: '614.00',
          totalReserved: '4',
          totalFree: '68',
          nextCursor: null,
        })
      }),
    )
    return queries
  }

  /** A state line as one string a state. */
  const states = () =>
    [...screen.getByRole('table').querySelectorAll('.stock-states')].map((line) =>
      [...line.children].map((state) => state.textContent!.trim()),
    )
  const names = async () => (await lines()).map((line) => line[0])
  const note = () => screen.queryByText(en['reports.stock.seriesNoValue'])

  it('asks for the split and shows each series under its product, quantity only, with the states', async () => {
    const queries = stubSplit()
    open()

    expect(await names()).toEqual([
      'Main',
      'Wallpaper',
      en['series.none'],
      'L-2409',
      'L-2411',
      `Paint ${en['stock.nothingToSell']}`,
      'Glue',
      en['reports.total'],
    ])
    expect(queries[0].get('split')).toBe('true')
    // The wallpaper, its series held in two states, and the paint; a line that is all New says nothing.
    expect(states()).toEqual([
      ['New 28', 'Damaged 2'],
      ['New 12', 'Damaged 2'],
      ['Damaged 2'],
    ])
    const series = screen.getByRole('table').querySelectorAll('tr.series-row')
    expect(series).toHaveLength(3)
    const [quantity, ...others] = [...series[2].children].slice(1)
    expect(quantity.firstChild!.textContent).toBe('14')
    expect(others.map((cell) => cell.textContent)).toEqual(['', '', ''])
    expect(note()).not.toBeNull()
  })

  it('folds the series of one product away', async () => {
    stubSplit()
    open()
    await table()

    const fold = screen.getByRole('button', { name: /Wallpaper/ })
    fireEvent.click(fold)

    expect(fold.getAttribute('aria-expanded')).toBe('false')
    expect(screen.getByRole('table').querySelectorAll('tr.series-row')).toHaveLength(0)
    // A product with no series has nothing to fold.
    expect(screen.queryByRole('button', { name: /Glue|Paint/ })).toBeNull()
  })

  it('has a tick that leaves the split out, and remembers it', async () => {
    const queries = stubSplit()
    open()
    await table()

    await settings((dialog) => fireEvent.click(box(dialog, en['reports.stock.seriesRows'])))

    await waitFor(() => expect(queries.at(-1)!.has('split')).toBe(false))
    cleanup()
    const again = stubSplit([plain('Glue', '40', '112.00')])
    open()
    await table()
    expect(again[0].has('split')).toBe(false)
    // Switched off, the tick stays offered so that it can be switched on again.
    await settings((dialog) => expect(box(dialog, en['reports.stock.seriesRows'])).toBeTruthy())
  })

  it('says nothing of series where there is nothing to split', async () => {
    stubSplit([plain('Glue', '40', '112.00')])
    open()
    await table()

    expect(note()).toBeNull()
    expect(states()).toEqual([])
    await settings((dialog) =>
      expect(within(dialog).queryByRole('checkbox', { name: en['reports.stock.seriesRows'] })).toBeNull(),
    )
  })
})
