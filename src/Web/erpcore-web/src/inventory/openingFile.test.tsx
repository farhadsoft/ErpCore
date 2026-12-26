import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { StockDocuments } from './StockDocuments'

/* ERPCO-511: opening stock from a file. */

vi.setConfig({ testTimeout: 15_000 })

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

const PREVIEW = '/api/inventory/opening-stock/import'
const APPLY = '/api/inventory/opening-stock/import/apply'
const TODAY = '2025-03-17'
const CSV = 'warehouse,code,quantity,unitCost\nMAIN,DT-1,100,2\n'

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const problem = (status: number, code: string, more: object = {}) => json(status, { title: 'Refused', status, code, ...more })

const counts = (more: object = {}) => ({ total: 1, new: 1, existing: 0, empty: 0, invalid: 0, rounded: 0, notBooked: 0, ...more })
const newRow = {
  row: 2,
  outcome: 'new',
  warehouseCode: 'MAIN',
  productCode: 'DT-1',
  productName: 'Detal',
  quantity: '100.0000',
  unitCost: '2.0000',
  totalCost: '200.00',
  rounded: false,
  errors: [],
  book: '0',
  toAdd: '100.0000',
  movedSince: '0',
}
const warehouse = {
  id: 'w-1',
  code: 'MAIN',
  name: 'Əsas anbar',
  lineCount: 1,
  totalCost: '200.00',
  existingLineCount: 0,
  existingTotalCost: '0.00',
  fileQuantity: '100',
  bookQuantity: '0',
  addQuantity: '100',
  movedSinceQuantity: '0',
}
const preview = (more: object = {}) => ({
  asOf: '2025-03-01',
  currency: 'AZN',
  counts: counts(),
  warehouses: [warehouse],
  rows: [newRow],
  notInFile: [],
  notInFileCount: 0,
  ...more,
})
const loaded = {
  asOf: '2025-03-01',
  currency: 'AZN',
  counts: counts(),
  documents: [{ id: 'd-1', number: 'IQ/2025/0001', warehouseId: 'w-1', warehouseCode: 'MAIN', lineCount: 1, totalCost: '200.00' }],
  totalCost: '200.00',
}

type Sent = { path: string; query: string; body: string; type: string | null; key: string | null }
let sent: Sent[] = []
let today = TODAY
let check: () => Response
let apply: () => Response

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
  today = TODAY
  sent = []
  check = () => json(200, preview())
  apply = () => json(200, loaded)
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname, search } = new URL(String(input), window.location.origin)
      if (init?.method === 'POST') {
        const headers = new Headers(init.headers)
        sent.push({
          path: pathname,
          query: search,
          body: new TextDecoder().decode(init.body as ArrayBuffer),
          type: headers.get('Content-Type'),
          key: headers.get('Idempotency-Key'),
        })
        return pathname === APPLY ? apply() : check()
      }
      if (pathname === '/api/identity/company/calendar') return json(200, { today })
      if (pathname === '/api/inventory/warehouses') return json(200, [])
      if (pathname === '/api/inventory/documents') return json(200, { items: [], nextCursor: null })
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const plain = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim()
const button = (name: string | RegExp) => screen.getByRole('button', { name })
const press = (name: string | RegExp) => fireEvent.click(button(name))
const loadButton = () => button(new RegExp(`^${az['openingFile.load']}`))
const dateBox = () => screen.getByLabelText(az['journal.column.date']) as HTMLInputElement
const off = () => loadButton().getAttribute('aria-disabled') === 'true'

/** Opens the file screen and types the shop's first day; `null` leaves the date as it starts. */
async function open(date: string | null = '2025-03-01') {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockDocuments kind="opening" />
      </main>
    </IntlProvider>,
  )
  press(az['openingFile.button'])
  // The company's today has arrived once the box has its bound.
  await waitFor(() => expect(dateBox().max).toBe(today))
  if (date) fireEvent.change(dateBox(), { target: { value: date } })
}

const choose = (name = 'stock.csv', content = CSV) =>
  fireEvent.change(screen.getByLabelText(az['openingFile.choose']), { target: { files: [new File([content], name)] } })

const checked = () => screen.findByRole('table', { name: az['openingFile.rows'] })

async function chooseAndLoad() {
  choose()
  await checked()
  confirmLoad()
}

function confirmLoad() {
  fireEvent.click(loadButton())
  fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: new RegExp(`^${az['openingFile.load']}`) }))
}

const applied = () => sent.filter((request) => request.path === APPLY)
const notLoadedYet = async () => {
  await waitFor(() => expect(screen.getByText(new RegExp(az['openingFile.refusal.inProgress']))).toBeTruthy())
  await waitFor(() => expect(off()).toBe(false))
}

describe('opening stock from a file', () => {
  it('says how large a file may be, checks the chosen file and loads exactly what was checked', async () => {
    await open()
    expect(screen.getByText(az['openingFile.limit']).textContent).toContain('2000')
    expect(off()).toBe(true)
    choose()
    await checked()

    expect(sent).toHaveLength(1)
    expect(sent[0]).toEqual({ path: PREVIEW, query: '?asOf=2025-03-01', body: CSV, type: 'text/csv', key: null })
    expect(plain(screen.getByRole('table', { name: az['openingFile.warehouses'] }))).toContain('200,00')
    expect(plain(await checked())).toContain('DT-1 · Detal')

    confirmLoad()
    await screen.findByText(az['openingFile.done'])
    expect(applied()).toEqual([{ path: APPLY, query: '?asOf=2025-03-01', body: CSV, type: 'text/csv', key: expect.any(String) }])
    expect(screen.getByText(az['openingFile.checkTotals'])).toBeTruthy()
    expect(button('IQ/2025/0001')).toBeTruthy()
  })

  it('starts with no date, and checks and loads nothing until one is typed', async () => {
    await open(null)
    expect(dateBox().value).toBe('')
    choose()
    await screen.findByRole('status')
    await waitFor(() => expect(screen.getByRole('status').textContent).toBe(az['openingFile.off.noDate']))
    expect(off()).toBe(true)
    fireEvent.click(loadButton())
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(sent).toHaveLength(0)

    fireEvent.change(dateBox(), { target: { value: '2025-03-01' } })
    await checked()
    expect(sent.map((request) => request.query)).toEqual(['?asOf=2025-03-01'])
    expect(off()).toBe(false)
  })

  it('says a date after today is not the first day yet', async () => {
    await open('2025-03-18')
    choose()

    expect(screen.getByText(az['refusal.inventory.opening_date_future'])).toBeTruthy()
    expect(off()).toBe(true)
    expect(sent).toHaveLength(0)
  })

  it('shows the file, the book, what will be added and what moved since, and what the file does not name', async () => {
    check = () =>
      json(
        200,
        preview({
          warehouses: [{ ...warehouse, fileQuantity: '10', bookQuantity: '4', addQuantity: '6', movedSinceQuantity: '-3' }],
          rows: [{ ...newRow, quantity: '10', book: '4', toAdd: '6', movedSince: '-3' }],
          notInFile: [{ warehouseCode: 'MAIN', productCode: 'DT-9', productName: 'Vint', quantity: '7' }],
          notInFileCount: 2001,
        }),
      )
    await open()
    choose()
    const rows = await checked()
    const cells = (table: HTMLElement, label: string) => plain(table.querySelector(`tbody td[data-label="${label}"]`)!)

    for (const table of [rows, screen.getByRole('table', { name: az['openingFile.warehouses'] })]) {
      expect(cells(table, az['openingFile.head.file'])).toBe('10')
      expect(cells(table, az['openingFile.head.book'])).toBe('4')
      expect(cells(table, az['openingFile.head.add'])).toBe('6')
      expect(cells(table, az['openingFile.head.moved'])).toBe('\u22123')
    }
    const unnamed = screen.getByRole('table', { name: az['openingFile.notInFile'] })
    expect(plain(unnamed)).toContain('DT-9 · Vint')
    expect(cells(unnamed, az['openingFile.head.book'])).toBe('7')
    const first = az['openingFile.notInFile.first'].replace('{shown}', '1')
    expect(plain(document.body)).toContain(first.split('{count}')[1].trim())
  })

  it('names the series of a row, of what the file does not name, and says what is wrong with a series', async () => {
    const wrong = {
      ...newRow,
      row: 3,
      outcome: 'invalid',
      errors: [{ code: 'inventory.opening_row_characteristic_required', field: 'characteristic', message: 'server words' }],
    }
    check = () =>
      json(
        200,
        preview({
          counts: counts({ total: 2, invalid: 1 }),
          rows: [{ ...newRow, characteristic: 'L-2409' }, wrong],
          notInFile: [{ warehouseCode: 'MAIN', productCode: 'DT-1', productName: 'Detal', quantity: '7', characteristic: 'L-2301' }],
          notInFileCount: 1,
        }),
      )
    await open()
    choose()
    const rows = await checked()

    expect(plain(rows)).toContain(az['openingFile.error.seriesRequired'])
    fireEvent.click(screen.getByRole('checkbox', { name: az['openingFile.onlyBad'] }))
    expect(plain(rows)).toContain(`DT-1 · Detal · ${az['series.value'].replace('{series}', 'L-2409')}`)
    expect(plain(screen.getByRole('table', { name: az['openingFile.notInFile'] }))).toContain(
      `DT-1 · Detal · ${az['series.value'].replace('{series}', 'L-2301')}`,
    )
  })

  it('gives every row it does not book its own words', async () => {
    const outcomes = {
      not_received: az['openingFile.outcome.notReceived'],
      more: az['openingFile.outcome.more'],
      below_zero: az['openingFile.outcome.belowZero'],
      counted: az['openingFile.outcome.counted'],
      later_opening: az['openingFile.outcome.laterOpening'],
      no_cost: az['openingFile.outcome.noCost'],
      no_value: az['openingFile.outcome.noValue'],
      something_new: az['openingFile.outcome.notBooked'],
    }
    const rows = Object.keys(outcomes).map((outcome, index) => ({ ...newRow, row: index + 2, outcome, toAdd: '0' }))
    check = () => json(200, preview({ counts: counts({ total: rows.length, new: 0, notBooked: rows.length }), rows }))
    await open()
    choose()
    const table = await checked()

    const said = Array.from(table.querySelectorAll(`tbody td[data-label="${az['openingFile.head.result']}"]`), plain)
    expect(said).toEqual(Object.values(outcomes))
    expect(new Set(said).size).toBe(rows.length)
    expect(said).not.toContain(az['openingFile.outcome.new'])
    expect(off()).toBe(true)
    expect(screen.getByRole('alert').textContent).toBe(az['openingFile.nothing'])
  })

  it('does not load a row added to earlier opening stock until "I counted again" is ticked, and asks again for another date', async () => {
    const again = {
      ...newRow,
      row: 3,
      priorOpening: { date: '2025-01-05', documentId: 'd-0', documentNumber: 'IQ/2025/0009' },
    }
    const differs = { ...newRow, row: 4, outcome: 'existing', book: '100', toAdd: '0', costDiffers: true }
    check = () => json(200, preview({ counts: counts({ total: 3, new: 2, existing: 1 }), rows: [newRow, again, differs] }))
    const tick = () => screen.getByRole('checkbox', { name: az['openingFile.countAgain.tick'] }) as HTMLInputElement
    await open()
    choose()
    const rows = await checked()

    expect(plain(rows)).toContain('05.01.2025 tarixli IQ/2025/0009')
    expect(off()).toBe(true)
    fireEvent.click(loadButton())
    expect(screen.queryByRole('alertdialog')).toBeNull()
    // Only the flagged rows, when asked for: the one added again and the one whose cost differs.
    fireEvent.click(screen.getByRole('checkbox', { name: az['openingFile.onlyLook'] }))
    expect(within(rows).getAllByRole('row')).toHaveLength(3)

    fireEvent.click(tick())
    expect(off()).toBe(false)

    fireEvent.change(dateBox(), { target: { value: '2025-02-01' } })
    await waitFor(() => expect(sent).toHaveLength(2))
    await checked()
    expect(tick().checked).toBe(false)
    expect(off()).toBe(true)

    // Back to the date that was ticked: a new check, so the tick does not come back.
    fireEvent.change(dateBox(), { target: { value: '2025-03-01' } })
    await waitFor(() => expect(sent).toHaveLength(3))
    await checked()
    expect(tick().checked).toBe(false)
    expect(off()).toBe(true)

    fireEvent.click(tick())
    confirmLoad()
    await screen.findByText(az['openingFile.done'])
    expect(applied()).toHaveLength(1)
  })

  it('warns before a first load that pieces moved since stay on top of the file', async () => {
    check = () => json(200, preview({ rows: [{ ...newRow, movedSince: '4' }] }))
    await open()
    choose()
    await checked()
    fireEvent.click(loadButton())

    const warning = az['openingFile.confirm.movedSince'].replace('{count}', '1')
    expect(plain(screen.getByRole('alertdialog'))).toContain(warning)
  })

  it('does not warn when nothing moved, and never shows the file cost of skipped rows as the book value', async () => {
    check = () =>
      json(
        200,
        preview({
          counts: counts({ total: 2, existing: 1 }),
          warehouses: [{ ...warehouse, existingLineCount: 1, existingTotalCost: '987.00' }],
          rows: [newRow, { ...newRow, row: 3, outcome: 'existing', book: '100', toAdd: '0', totalCost: '987.00', costDiffers: true }],
        }),
      )
    await open()
    choose()
    const rows = await checked()

    expect(plain(screen.getByRole('table', { name: az['openingFile.warehouses'] }))).not.toContain('987')
    expect(plain(rows)).toContain(az['openingFile.row.costDiffers'])
    fireEvent.click(loadButton())
    expect(plain(screen.getByRole('alertdialog'))).not.toContain(az['openingFile.confirm.movedSince'].split('{count}')[0])
  })

  // A year typed wrong is taken by the server, so the question says when the date is old (auditor R0825-1 N1).
  it.each([
    ['2025-03-17', '2025-02-17', false],
    ['2025-03-17', '2025-02-16', true],
    ['2025-03-17', '2024-03-17', true],
    // A shorter month before: its last day is the month back.
    ['2025-03-31', '2025-02-28', false],
    ['2025-03-31', '2025-02-27', true],
    ['2025-01-15', '2024-12-15', false],
    ['2025-01-15', '2024-12-14', true],
  ])('on %s says in the question that %s is more than a month back: %s', async (now, date, old) => {
    today = now
    await open(date)
    choose()
    await checked()
    fireEvent.click(loadButton())

    const question = plain(screen.getByRole('alertdialog'))
    expect(question.includes(az['openingFile.confirm.oldDate'])).toBe(old)
    expect(question).toContain(az['openingFile.confirm.message'])
  })

  it('names what is wrong with each row and loads nothing', async () => {
    check = () =>
      json(
        200,
        preview({
          counts: counts({ total: 3, new: 1, invalid: 2 }),
          rows: [
            newRow,
            {
              ...newRow,
              row: 3,
              outcome: 'invalid',
              productCode: 'NOPE',
              productName: null,
              errors: [{ field: 'code', column: 2, code: 'inventory.opening_row_product', message: 'No such product.' }],
            },
            {
              ...newRow,
              row: 4,
              outcome: 'invalid',
              errors: [
                { code: 'inventory.opening_row_cost', message: 'No cost.' },
                { field: 'quantity', column: 3, code: 'metadata.import_cell_formula', message: 'Formula.' },
              ],
            },
          ],
        }),
      )
    await open()
    choose()
    const rows = await checked()

    expect(off()).toBe(true)
    expect(screen.getByRole('alert').textContent).toBe(az['openingFile.blocked'])
    expect(plain(rows)).toContain(az['openingFile.error.product'])
    expect(plain(rows)).toContain(az['openingFile.error.cost'])
    expect(plain(rows)).toContain('Miqdar: xanada düstur var.')
    expect(plain(rows)).not.toContain('No such product.')
    // Only the rows that need work are listed until all are asked for.
    expect(within(rows).getAllByRole('row')).toHaveLength(3)
    fireEvent.click(screen.getByRole('checkbox', { name: az['openingFile.onlyBad'] }))
    expect(within(rows).getAllByRole('row')).toHaveLength(4)
  })

  it('shows no cost where the server sends none', async () => {
    const hidden = { ...newRow, unitCost: undefined, totalCost: undefined }
    check = () =>
      json(
        200,
        preview({
          warehouses: [{ ...warehouse, totalCost: undefined, existingTotalCost: undefined }],
          rows: [hidden],
        }),
      )
    await open()
    choose()
    await checked()

    expect(screen.queryByRole('columnheader', { name: az['openingFile.head.addCost'] })).toBeNull()
    expect(screen.queryByRole('columnheader', { name: az['openingFile.head.fileCost'] })).toBeNull()
    expect(screen.queryByRole('columnheader', { name: az['posting.unitCost'] })).toBeNull()
    expect(off()).toBe(false)
  })

  it('lists the column names that are not right', async () => {
    check = () =>
      problem(400, 'metadata.import_header_invalid', {
        columns: [
          { column: 2, header: 'Cod', field: null, problem: 'unknown' },
          { column: null, header: null, field: 'quantity', problem: 'missing' },
        ],
      })
    await open()
    choose()

    const said = plain(await screen.findByRole('alert'))
    expect(said).toContain(az['openingFile.header.intro'])
    expect(said).toContain('2 nömrəli sütun: «Cod» adı tanınmır.')
    expect(said).toContain('«Miqdar» sütunu yoxdur.')
    expect(off()).toBe(true)
  })

  it('does not send a file of another kind or one over 2 MB', async () => {
    await open()
    choose('stock.pdf')
    expect((await screen.findByRole('alert')).textContent).toBe(az['openingFile.wrongType'])
    choose('stock.csv', 'x'.repeat(2 * 1024 * 1024 + 1))
    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe(az['openingFile.tooLarge']))
    expect(sent).toHaveLength(0)
  })

  it('checks again for another date and for the same file chosen again', async () => {
    await open()
    choose()
    await checked()
    fireEvent.change(dateBox(), { target: { value: '2025-02-01' } })
    await waitFor(() => expect(sent).toHaveLength(2))
    expect(sent[1].query).toBe('?asOf=2025-02-01')
    await checked()
    choose()
    await waitFor(() => expect(sent).toHaveLength(3))

    fireEvent.change(dateBox(), { target: { value: '2025-03-18' } })
    expect(off()).toBe(true)
    expect(sent).toHaveLength(3)
  })

  it('keeps the key while the load is still running or gave no answer', async () => {
    const answers = [problem(409, 'idempotency.in_progress'), json(503, { title: 'Down' }), json(200, loaded)]
    apply = () => answers.shift()!
    await open()
    await chooseAndLoad()
    await notLoadedYet()
    expect(screen.getByRole('alert').textContent).toContain('Serverdən aydın cavab gəlmədi')

    confirmLoad()
    await waitFor(() => expect(applied()).toHaveLength(2))
    await waitFor(() => expect(off()).toBe(false))
    confirmLoad()
    await screen.findByText(az['openingFile.done'])

    expect(new Set(applied().map((request) => request.key)).size).toBe(1)
  })

  it('takes a new key for another date and for another file, even with no answer to the last load', async () => {
    apply = () => json(503, { title: 'Down' })
    const unanswered = async (count: number) => {
      await waitFor(() => expect(applied()).toHaveLength(count))
      await waitFor(() => expect(screen.getByRole('alert').textContent).toContain('Serverdən aydın cavab gəlmədi'))
      await waitFor(() => expect(off()).toBe(false))
    }
    await open()
    await chooseAndLoad()
    await unanswered(1)

    fireEvent.change(dateBox(), { target: { value: '2025-02-01' } })
    await waitFor(() => expect(off()).toBe(false))
    confirmLoad()
    await unanswered(2)

    choose('other.csv')
    await waitFor(() => expect(sent.filter((request) => request.path === PREVIEW)).toHaveLength(3))
    await waitFor(() => expect(off()).toBe(false))
    confirmLoad()
    await unanswered(3)

    expect(new Set(applied().map((request) => request.key)).size).toBe(3)
  })

  // The next file may be another shop's, with another first day (GH #1196).
  it('asks for the date again for the next file', async () => {
    await open()
    fireEvent.change(dateBox(), { target: { value: '2025-02-01' } })
    await chooseAndLoad()
    await screen.findByText(az['openingFile.done'])
    const checks = () => sent.filter((request) => request.path === PREVIEW).length
    const before = checks()

    press(az['openingFile.another'])
    expect(dateBox().value).toBe('')
    choose('other.csv')
    await act(async () => {})

    expect(off()).toBe(true)
    expect(checks()).toBe(before)
  })

  it('takes a new key after a refusal', async () => {
    const answers = [problem(409, 'metadata.import_running'), json(200, loaded)]
    apply = () => answers.shift()!
    await open()
    await chooseAndLoad()
    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain(az['openingFile.refusal.running']))
    await waitFor(() => expect(off()).toBe(false))

    confirmLoad()
    await screen.findByText(az['openingFile.done'])

    const [first, second] = applied()
    expect(second.key).not.toBe(first.key)
  })

  it('checks the file again when the load finds a bad row', async () => {
    apply = () => problem(422, 'metadata.import_rows_invalid')
    await open()
    await chooseAndLoad()

    await waitFor(() => expect(sent.map((request) => request.path)).toEqual([PREVIEW, APPLY, PREVIEW]))
    expect(plain(screen.getByRole('alert'))).toContain(az['openingFile.refusal.badRows'])
  })
})
