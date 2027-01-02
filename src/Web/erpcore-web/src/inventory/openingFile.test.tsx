import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InWindows } from '../documents/testingWindows'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { resetUnsavedChanges } from '../unsaved'
import { StockDocuments } from './StockDocuments'

/* ERPCO-511: opening stock from a file. */

vi.setConfig({ testTimeout: 15_000 })

let permissions = ['*']
/** The company's switch for series, as a member who may see the settings reads it. */
let useCharacteristics = false
/** Whether the company pays VAT, as the server says it today. */
let vatPayer = true

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions } }),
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
let apply: (signal: AbortSignal) => Response | Promise<Response>
/** What the server reads the columns as. */
let look: () => Response
/** The company's warehouses as the list answers them, and what making one and reading the next code answer. */
let warehouses: object[] = []
let create: () => Response
let nextCode: () => Response
let madeWith: unknown[] = []
/** What the goods count answers, and the queries the template was asked with. */
let goods = { goods: 0, rowsPerFile: 2000, files: 1 }
let templates: string[] = []
let template: () => Response

const main = { id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, kind: 'shop' }

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
  today = TODAY
  sent = []
  permissions = ['*']
  useCharacteristics = false
  vatPayer = true
  check = () => json(200, preview())
  apply = () => json(200, loaded)
  look = () => json(404, { title: 'Not stubbed' })
  warehouses = [main]
  nextCode = () => json(200, { next: 'A-001' })
  madeWith = []
  goods = { goods: 0, rowsPerFile: 2000, files: 1 }
  templates = []
  template = () => new Response('x', { status: 200 })
  create = () => {
    const made = { id: 'w-9', code: 'A-001', name: 'Əsas anbar', isActive: true, kind: 'shop' }
    warehouses = [made]
    return json(200, made)
  }
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname, search } = new URL(String(input), window.location.origin)
      if (init?.method === 'POST' && pathname === '/api/inventory/warehouses') {
        madeWith.push(JSON.parse(String(init.body)))
        return create()
      }
      if (init?.method === 'POST' && pathname === `${PREVIEW}/columns`) return look()
      if (init?.method === 'POST') {
        const headers = new Headers(init.headers)
        sent.push({
          path: pathname,
          query: search,
          body: new TextDecoder().decode(init.body as ArrayBuffer),
          type: headers.get('Content-Type'),
          key: headers.get('Idempotency-Key'),
        })
        return pathname === APPLY ? apply(init.signal!) : check()
      }
      if (pathname === '/api/sales/vat-status') return json(200, { isVatPayer: vatPayer })
      if (pathname === '/api/inventory/settings') return json(200, { useCharacteristics })
      if (pathname === '/api/identity/company/calendar') return json(200, { today })
      if (pathname === '/api/inventory/warehouses') return json(200, warehouses)
      if (pathname === '/api/inventory/settings/warehouse-code/preview') return nextCode()
      if (pathname === '/api/inventory/opening-stock/import/goods') return json(200, goods)
      if (pathname === '/api/inventory/opening-stock/import/template') {
        templates.push(search)
        return template()
      }
      if (pathname === '/api/inventory/documents') return json(200, { items: [], nextCursor: null })
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.useRealTimers()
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
        <InWindows>
          <StockDocuments kind="opening" />
        </InWindows>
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

/** The button that unfolds the rows of a file with nothing wrong in it. */
const showRows = () => screen.queryByRole('button', { name: new RegExp(`^${az['openingFile.rows.show'].split('{')[0]}`) })
const rowsTable = () => screen.queryByRole('table', { name: az['openingFile.rows'] })

/** The checked file with its rows on screen, unfolded where nothing is wrong. */
async function checked() {
  await waitFor(() => expect(rowsTable() ?? showRows()).toBeTruthy())
  const fold = showRows()
  if (fold) fireEvent.click(fold)
  return screen.getByRole('table', { name: az['openingFile.rows'] })
}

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
  it('asks a company that pays no VAT for the price it paid, on the page and over the checked rows (decision 195)', async () => {
    vatPayer = false
    await open()
    await screen.findByText(az['openingFile.intro.noVat'])
    expect(screen.getByText(az['openingFile.costHint.noVat'])).toBeTruthy()
    choose()
    const table = await checked()

    await waitFor(() => expect(within(table).getByRole('columnheader', { name: az['posting.unitCost.noVat'] })).toBeTruthy())
    expect(document.body.textContent).not.toContain('ƏDV-siz')
  })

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
    expect(plain(rows)).toContain(`DT-1 · Detal${az['series.value'].replace('{series}', 'L-2409')}`)
    expect(plain(screen.getByRole('table', { name: az['openingFile.notInFile'] }))).toContain(
      `DT-1 · Detal${az['series.value'].replace('{series}', 'L-2301')}`,
    )
  })

  const ofSeries = (row: number, series: string, more: object = {}) => ({ ...newRow, row, characteristic: series, ...more })
  /** A listed name is drawn with a hyphen that does not end a line. */
  const whole = (name: string) => name.replaceAll('-', '\u2011')
  const listed = (...names: string[]) => names.map(whole).join(', ')
  const newSeries = (list: string) => az['openingFile.newSeries'].replace('{list}', list)
  /** The words as drawn, character for character. */
  const exact = (element: Element) => element.textContent!
  const fileOf = async (rows: object[], more: object = {}) => {
    check = () => json(200, preview({ counts: counts({ total: rows.length, new: rows.length }), rows, ...more }))
    await open()
    choose()
    return checked()
  }
  const question = () => {
    fireEvent.click(loadButton())
    return exact(screen.getByRole('alertdialog'))
  }
  const asked = (value: string) => `${az['openingFile.confirm.newSeries']}${value}${az['journal.column.totalCost']}`

  it('marks a series the load would create, names each once and counts them in the question', async () => {
    check = () =>
      json(
        200,
        preview({
          counts: counts({ total: 3, new: 3 }),
          rows: [
            ofSeries(2, 'L-2409'),
            ofSeries(3, 'L-2501', { newCharacteristic: true }),
            // The same series in another shop: the server takes the two spellings for one.
            ofSeries(4, 'l-2501', { newCharacteristic: true, warehouseCode: 'SHOP' }),
          ],
        }),
      )
    await open()
    choose()
    const rows = await checked()

    const marked = [...rows.querySelectorAll('tbody tr')].filter((row) => plain(row).includes(az['openingFile.row.newSeries']))
    expect(marked.map((row) => row.querySelector('td')!.textContent)).toEqual(['3', '4'])
    // The series name and its mark are pieces of their own, which the stylesheet keeps whole.
    expect([...marked[0].querySelectorAll('.opening-series > *')].map((piece) => piece.className)).toEqual(['', 'tag new-series'])
    expect(exact(document.body)).toContain(newSeries(listed('L-2501 (DT-1)')))
    expect(question()).toContain(asked(`1 (${listed('L-2501')})`))
  })

  it('counts by the key the server takes a series for one with', async () => {
    const spellings = ['QIRMIZI', 'Qırmızı', 'İpək', 'ipək', 'Weiß', 'Weiss']
    const rows = spellings.map((series, i) => ofSeries(i + 2, series, { newCharacteristic: true }))
    check = () => json(200, preview({ counts: counts({ total: 6, new: 6 }), rows }))
    await open()
    choose()
    await checked()

    fireEvent.click(loadButton())
    // İ and ı count as I; ß does not become SS on the server.
    expect(plain(screen.getByRole('alertdialog'))).toContain(`${az['openingFile.confirm.newSeries']}4 (QIRMIZI, İpək, Weiß, Weiss)`)
  })

  it('names a series that several products get once in the question', async () => {
    const rows = [
      ofSeries(2, '42', { newCharacteristic: true }),
      ofSeries(3, '42', { newCharacteristic: true, productCode: 'DT-2' }),
    ]
    check = () => json(200, preview({ counts: counts({ total: 2, new: 2 }), rows }))
    await open()
    choose()
    await checked()

    expect(exact(document.body)).toContain(newSeries(listed('42 (DT-1)', '42 (DT-2)')))
    expect(question()).toContain(asked('2 (42)'))
  })

  it('counts the new series it does not name', async () => {
    const rows = Array.from({ length: 23 }, (_, i) => ofSeries(i + 2, `S-${i + 1}`, { newCharacteristic: true }))
    check = () => json(200, preview({ counts: counts({ total: 23, new: 23 }), rows }))
    await open()
    choose()
    await checked()

    const named = (most: number, one: (i: number) => string) => listed(...Array.from({ length: most }, (_, i) => one(i + 1)))
    expect(exact(document.body)).toContain(newSeries(`${named(20, (i) => `S-${i} (DT-1)`)}, …\u00a0+3`))
    expect(question()).toContain(asked(`23 (${named(5, (i) => `S-${i}`)}, …\u00a0+18)`))
  })

  const long = (letter: string, length: number) => letter.repeat(length)

  it('names in the question only what fits in 60 characters', async () => {
    // Two names of 29 and their comma are 60; the third would pass it.
    const names = [long('A', 29), long('B', 29), 'C']
    await fileOf(names.map((name, i) => ofSeries(i + 2, name, { newCharacteristic: true })))
    expect(question()).toContain(asked(`3 (${listed(names[0], names[1])}, …\u00a0+1)`))
  })

  it('gives only the count in the question when the first name is longer than 60 characters', async () => {
    const name = long('A', 61)
    const rows = await fileOf([ofSeries(2, name, { newCharacteristic: true }), ofSeries(3, 'B', { newCharacteristic: true })])
    expect(question()).toContain(asked('2'))
    // The rows themselves still hold the name as written.
    expect(exact(rows)).toContain(name)
  })

  it('names at most 400 characters above the rows, and at least one name', async () => {
    // With " (DT-1)" each entry is 97 characters: four and their commas are 394.
    const names = ['A', 'B', 'C', 'D', 'E'].map((letter) => long(letter, 90))
    await fileOf(names.map((name, i) => ofSeries(i + 2, name, { newCharacteristic: true })))
    const entries = names.slice(0, 4).map((name) => `${name} (DT-1)`)
    expect(exact(document.body)).toContain(newSeries(`${listed(...entries)}, …\u00a0+1`))
  })

  it('names the first series above the rows however long it is', async () => {
    const name = long('A', 450)
    await fileOf([ofSeries(2, name, { newCharacteristic: true }), ofSeries(3, 'B', { newCharacteristic: true })])
    expect(exact(document.body)).toContain(newSeries(`${listed(`${name} (DT-1)`)}, …\u00a0+1`))
  })

  it('narrows the table to the rows with a new series on the tick for rows to look at', async () => {
    const rows = await fileOf([ofSeries(2, 'L-2409'), ofSeries(3, 'L-2501', { newCharacteristic: true })])
    const numbers = () => [...rows.querySelectorAll('tbody tr')].map((row) => row.querySelector('td')!.textContent)
    expect(numbers()).toEqual(['2', '3'])
    fireEvent.click(screen.getByRole('checkbox', { name: az['openingFile.onlyLook'] }))
    expect(numbers()).toEqual(['3'])
  })

  it('says which stock in the book has no series, of a product the file shows to be kept by series', async () => {
    const held = (productCode: string, more: object = {}) => ({
      warehouseCode: 'MAIN',
      productCode,
      productName: 'Mal',
      quantity: '7',
      ...more,
    })
    const refused = (row: number, productCode: string, code: string) =>
      ofSeries(row, 'L-1', { productCode, outcome: 'invalid', errors: [{ code, message: 'server words' }] })
    await fileOf(
      [
        ofSeries(2, 'L-2409', { productCode: 'BY-ROW' }),
        refused(3, 'NOT-KEPT', 'inventory.opening_row_characteristic_not_tracked'),
        refused(4, 'OFF', 'inventory.opening_row_characteristic_off'),
        { ...newRow, row: 5, productCode: 'PLAIN' },
      ],
      {
        notInFile: [
          held('BY-ROW'),
          held('BY-LINE', { characteristic: 'L-7' }),
          held('BY-LINE'),
          held('NOT-KEPT'),
          held('OFF'),
          held('PLAIN'),
          held('UNNAMED'),
        ],
        notInFileCount: 7,
      },
    )

    const lines = [...screen.getByRole('table', { name: az['openingFile.notInFile'] }).querySelectorAll('tbody tr')]
    expect(lines.filter((line) => plain(line).includes(az['series.none'])).map((line) => plain(line.querySelector('td')!))).toEqual([
      `BY-ROW · Mal${az['series.none']}`,
      `BY-LINE · Mal${az['series.none']}`,
    ])
  })

  const withoutName = (count: string, series: string, rows: string) =>
    az['openingFile.seriesWithoutName'].replace('{series}', series).replace('{count}', count).replace('{rows}', rows)

  it('warns of series without a letter or a digit, with their count and rows, and still loads', async () => {
    const rows = await fileOf([
      ofSeries(2, 'L-2409'),
      ofSeries(3, '?', { newCharacteristic: true }),
      // The series is there from an earlier file.
      ofSeries(4, '- -', { productCode: 'DT-2' }),
      ofSeries(5, '7'),
      ofSeries(6, 'Ş'),
      ofSeries(7, '?', { outcome: 'existing', toAdd: '0' }),
      { ...newRow, row: 8 },
    ])

    expect(exact(document.body)).toContain(withoutName('2', '?', '3, 4'))
    expect(off()).toBe(false)
    fireEvent.click(screen.getByRole('checkbox', { name: az['openingFile.onlyLook'] }))
    expect([...rows.querySelectorAll('tbody tr')].map((row) => row.querySelector('td')!.textContent)).toEqual(['3', '4'])
  })

  it('counts such a series on a row refused for something else, and not on one refused for its series', async () => {
    const wrong = (field: string, code: string) => ({ outcome: 'invalid', errors: [{ field, code, message: 'No.' }] })
    await fileOf([
      ofSeries(2, '?', wrong('unitCost', 'inventory.opening_row_cost')),
      ofSeries(3, '?', wrong('characteristic', 'inventory.opening_row_characteristic_off')),
    ])

    expect(exact(document.body)).toContain(withoutName('1', '?', '2'))
  })

  it('says nothing of it when every series has a letter or a digit', async () => {
    await fileOf([ofSeries(2, 'L-2409'), { ...newRow, row: 3 }])

    expect(exact(document.body)).not.toContain(az['openingFile.seriesWithoutName'].split('{series}')[0])
  })

  it('says nothing about new series when the load creates none', async () => {
    check = () => json(200, preview({ rows: [ofSeries(2, 'L-2409')] }))
    await open()
    choose()
    await checked()

    expect(plain(document.body)).not.toContain(az['openingFile.newSeries'].split('{list}')[0].trim())
    fireEvent.click(loadButton())
    expect(plain(screen.getByRole('alertdialog'))).not.toContain(az['openingFile.confirm.newSeries'])
  })

  it('says in its own words that a series is switched off, not a series name, or written twice', async () => {
    const wrong = (row: number, series: string, code: string, more: object = {}) =>
      ofSeries(row, series, { outcome: 'invalid', errors: [{ code, message: 'server words', ...more }] })
    check = () =>
      json(
        200,
        preview({
          counts: counts({ total: 3, new: 0, invalid: 3 }),
          rows: [
            wrong(2, 'L-2311', 'catalog.characteristic_inactive', { field: 'characteristic' }),
            wrong(3, 'L-long', 'catalog.characteristic_invalid', { field: 'characteristic' }),
            wrong(4, 'L-2411', 'metadata.import_duplicate_row', { rows: [4, 5] }),
          ],
        }),
      )
    await open()
    choose()
    const rows = plain(await checked())

    expect(rows).toContain(az['series.switchedOff'].replace('{series}', 'L-2311'))
    expect(rows).toContain(az['openingFile.error.seriesInvalid'])
    expect(rows).toContain(az['openingFile.error.duplicateSeries'].replace('{rows}', '4, 5'))
    expect(rows).not.toContain('server words')
  })

  const intro = () => plain(document.body)

  it('says before a file is chosen that every row needs a cost, and what to do without one', async () => {
    await open(null)

    expect(intro()).toContain(az['openingFile.costHint'])
  })

  it('speaks of series to a company that keeps them', async () => {
    useCharacteristics = true
    await open()

    await waitFor(() => expect(intro()).toContain(az['openingFile.intro.series']))
  })

  it('does not speak of series to a company that does not', async () => {
    check = () => json(200, preview({ rows: [ofSeries(2, 'L-2409')] }))
    await open()
    choose()
    await checked()

    expect(intro()).toContain(az['openingFile.intro'])
    expect(intro()).not.toContain(az['openingFile.intro.series'])
  })

  it('learns from the checked file that series are kept, for a member who may not see the settings', async () => {
    permissions = ['inventory.opening', 'inventory.read']
    check = () => json(200, preview({ rows: [ofSeries(2, 'L-2409')] }))
    await open()
    expect(intro()).toContain(az['openingFile.intro'])
    choose()
    await checked()

    expect(intro()).toContain(az['openingFile.intro.series'])
  })

  it('names Change columns and Not loaded as the way out where series are off (ERPCO-1124)', async () => {
    permissions = ['inventory.opening', 'inventory.read']
    const error = { code: 'inventory.opening_row_characteristic_off', field: 'characteristic', message: 'server words' }
    check = () =>
      json(200, preview({ counts: counts({ new: 0, invalid: 1 }), rows: [ofSeries(2, 'L-1', { outcome: 'invalid', errors: [error] })] }))
    await open()
    choose()
    await checked()

    expect(document.body.textContent).toContain(az['openingFile.error.seriesOff'])
    expect(button(az['columnMatch.change'])).toBeTruthy()
    for (const words of [az, en, uk, pl]) {
      expect(words['openingFile.error.seriesOff']).toContain(words['columnMatch.change'])
      expect(words['openingFile.error.seriesOff']).toContain(words['columnMatch.notLoaded'])
    }
  })

  it('does not take a series written by a company that has none for one kept by series', async () => {
    permissions = ['inventory.opening', 'inventory.read']
    const error = { code: 'inventory.opening_row_characteristic_off', field: 'characteristic', message: 'server words' }
    check = () =>
      json(200, preview({ counts: counts({ new: 0, invalid: 1 }), rows: [ofSeries(2, 'L-1', { outcome: 'invalid', errors: [error] })] }))
    await open()
    choose()
    await checked()

    expect(intro()).toContain(az['openingFile.intro'])
    expect(intro()).not.toContain(az['openingFile.intro.series'])
  })

  it('takes one row refused as switched off over the series written on the others', async () => {
    permissions = ['inventory.opening', 'inventory.read']
    const off = { code: 'inventory.opening_row_characteristic_off', field: 'characteristic', message: 'server words' }
    const unknown = { code: 'inventory.opening_row_unknown_product', field: 'productCode', message: 'server words' }
    const rows = [
      ofSeries(2, 'L-1', { outcome: 'invalid', errors: [unknown] }),
      ofSeries(3, 'L-2', { outcome: 'invalid', errors: [off] }),
    ]
    check = () => json(200, preview({ counts: counts({ total: 2, new: 0, invalid: 2 }), rows }))
    await open()
    choose()
    await checked()

    expect(intro()).not.toContain(az['openingFile.intro.series'])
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

  it('says what to write for a cost with one mark and three digits, and not what it was to who may not see costs', async () => {
    const error = { field: 'unitCost', column: 4, code: 'inventory.opening_row_amount_mark', message: 'Server words.' }
    const bad = (row: number, rest: object) => ({ ...newRow, row, outcome: 'invalid', errors: [{ ...error, ...rest }] })
    check = () =>
      json(
        200,
        preview({
          counts: counts({ total: 2, new: 0, invalid: 2 }),
          rows: [bad(2, { typed: '1.250', meant: ['1250', '1.25'] }), bad(3, {})],
        }),
      )
    await open()
    choose()
    const [, told, hidden] = within(await checked()).getAllByRole('row')

    const column = az['openingFile.column.unitCost']
    const write = az['openingFile.error.amountMark'].replace('{column}', column).replace('{whole}', '1250').replace('{fraction}', '1,25')
    expect(plain(told)).toContain(`${write} ${az['import.row.typed'].replace('{value}', '1.250')}`)
    expect(plain(told)).not.toContain(az['import.row.lostZeros'].split('{codes}')[0])
    expect(plain(hidden)).toContain(az['openingFile.error.amountMarkHidden'].replace('{column}', column))
    expect(off()).toBe(true)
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
              productCode: '1',
              productName: null,
              errors: [{ field: 'code', column: 2, code: 'inventory.opening_row_product', message: 'No such product.', typed: '1', meant: ['00001'] }],
            },
            {
              ...newRow,
              row: 4,
              outcome: 'invalid',
              errors: [
                { code: 'inventory.opening_row_cost', message: 'No cost.' },
                { field: 'quantity', column: 3, code: 'metadata.import_cell_formula', message: 'Formula.' },
                { field: 'warehouse', code: 'metadata.import_code_two_ways', message: 'Two ways.', typed: '7', meant: ['007'] },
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
    expect(plain(rows)).toContain(
      `${az['openingFile.error.product']} ${az['import.row.typed'].replace('{value}', '1')} ${az['import.row.lostZeros'].replace('{codes}', '00001')}`,
    )
    expect(plain(rows)).toContain(az['openingFile.error.cost'])
    expect(plain(rows)).toContain('Miqdar: xanada düstur var.')
    expect(plain(rows)).toContain(
      `${az['openingFile.error.codeTwoWays'].replace('{column}', az['openingFile.column.warehouse'])} ${az['import.row.typed'].replace('{value}', '7')} ${az['import.row.lostZeros'].replace('{codes}', '7, 007')}`,
    )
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
    // The button is not marked off while the load runs, so the screen says when it is over.
    await waitFor(() => expect(document.querySelector('.document')!.getAttribute('aria-busy')).toBe('false'))
    confirmLoad()
    await screen.findByText(az['openingFile.done'])

    expect(new Set(applied().map((request) => request.key)).size).toBe(1)
  })

  /** A load the server has not answered: it ends when `answer` is called, or when the screen gives the request up. */
  async function loadWithNoAnswerYet() {
    let answer = () => {}
    apply = (signal) =>
      new Promise<Response>((resolve, reject) => {
        signal.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
        answer = () => resolve(json(200, loaded))
      })
    await open()
    choose()
    await checked()
    // Before the load starts, so its time limit runs on the test's clock.
    vi.useFakeTimers({ shouldAdvanceTime: true })
    confirmLoad()
    return () => act(async () => answer())
  }

  it('waits minutes for a load and shows no error over one that worked (ERPCO-1115)', async () => {
    const answer = await loadWithNoAnswerYet()
    await act(() => vi.advanceTimersByTimeAsync(4 * 60_000))
    expect(screen.queryByRole('alert')).toBeNull()

    await answer()
    await screen.findByText(az['openingFile.done'])
  })

  it('gives a load up after five minutes and says the outcome is unknown', async () => {
    await loadWithNoAnswerYet()
    await act(() => vi.advanceTimersByTimeAsync(5 * 60_000 + 1))

    expect(screen.getByRole('alert').textContent).toContain('Serverdən aydın cavab gəlmədi')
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

  /* ERPCO-1101: seven files one after another, and the screen between them was the blank first one. */
  it('lists the files loaded in this visit on the next file’s screen, with their total', async () => {
    await open()
    await chooseAndLoad()
    await screen.findByText(az['openingFile.done'])
    press(az['openingFile.another'])
    const so = (files: number) =>
      az['openingFile.earlier'].replace('{files}', String(files)).replace('{documents}', String(files))
    const summary = () => plain(document.querySelector('.opening-earlier summary') as HTMLElement)
    expect(summary()).toContain(so(1))
    expect(summary()).toContain('200,00')
    const row = within(screen.getByRole('table', { name: az['openingFile.earlier.table'] })).getAllByRole('row')[1]
    for (const part of ['stock.csv', '01.03.2025', 'MAIN', '200,00']) expect(plain(row)).toContain(part)

    fireEvent.change(dateBox(), { target: { value: '2025-03-01' } })
    choose('other.csv')
    await checked()
    confirmLoad()
    await screen.findByText(az['openingFile.done'])
    press(az['openingFile.another'])
    expect(summary()).toContain(so(2))
    expect(summary()).toContain('400,00')
  })

  it('lists no file that added nothing', async () => {
    apply = () => json(200, { ...loaded, documents: [], totalCost: '0.00' })
    await open()
    await chooseAndLoad()
    await screen.findByText(az['openingFile.doneNone'])
    press(az['openingFile.another'])
    expect(document.querySelector('.opening-earlier')).toBeNull()
  })

  // The date box still starts empty (GH #1196): the last file's date is one press away, never already there.
  it('puts the last file’s date in only when asked', async () => {
    await open()
    await chooseAndLoad()
    await screen.findByText(az['openingFile.done'])
    press(az['openingFile.another'])
    expect(dateBox().value).toBe('')

    press(az['openingFile.date.last'].replace('{date}', '01.03.2025'))
    expect(dateBox().value).toBe('2025-03-01')
    expect(screen.queryByRole('button', { name: /01\.03\.2025/ })).toBeNull()
  })

  it('folds the rows of a file with nothing wrong, under the warehouse totals', async () => {
    await open()
    choose()
    await screen.findByRole('table', { name: az['openingFile.warehouses'] })
    expect(rowsTable()).toBeNull()

    fireEvent.click(showRows()!)
    expect(rowsTable()).toBeTruthy()
  })

  it('shows the rows at once when one of them is not booked', async () => {
    check = () => json(200, preview({ rows: [{ ...newRow, outcome: 'not_received' }] }))
    await open()
    choose()
    await screen.findByRole('table', { name: az['openingFile.warehouses'] })
    expect(rowsTable()).toBeTruthy()
    expect(showRows()).toBeNull()
  })

  it('folds the help and the earlier files once a file is chosen, so the check is near the button', async () => {
    await open()
    await chooseAndLoad()
    await screen.findByText(az['openingFile.done'])
    press(az['openingFile.another'])
    const folds = () => [...document.querySelectorAll('details.opening-help')].map((fold) => (fold as HTMLDetailsElement).open)
    expect(folds()).toEqual([true, true])

    choose('other.csv')
    await waitFor(() => expect(folds()).toEqual([false, false]))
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

/* ERPCO-959: stock is booked into a warehouse, and a new company has none. */
describe('opening stock with no warehouse yet', () => {
  const create959 = (code: string) =>
    az['openingFile.warehouse.create'].replace('{name}', az['openingFile.warehouse.name']).replace('{code}', code)
  const created = (code: string) =>
    az['openingFile.warehouse.created'].replace('{name}', az['openingFile.warehouse.name']).replace('{code}', code)

  it('says so, makes the main warehouse as a shop in one press and checks the chosen file again', async () => {
    warehouses = []
    await open()
    await screen.findByText(az['openingFile.warehouse.none'])
    choose()
    await checked()
    expect(sent).toHaveLength(1)

    fireEvent.click(await screen.findByRole('button', { name: create959('A-001') }))

    await screen.findByText(created('A-001'))
    // The code is left to the company's rule; a company with no shop sells nothing, so it is one.
    expect(madeWith).toEqual([{ code: '', name: 'Əsas anbar', isActive: true, kind: 'shop' }])
    expect(screen.queryByText(az['openingFile.warehouse.none'])).toBeNull()
    await waitFor(() => expect(sent).toHaveLength(2))
  })

  it('offers a code of its own where the rule for codes is switched off', async () => {
    warehouses = []
    nextCode = () => problem(422, 'numbering.code_series_disabled')
    await open()

    fireEvent.click(await screen.findByRole('button', { name: create959('ANB-1') }))

    await screen.findByText(created('A-001'))
    expect(madeWith).toEqual([{ code: 'ANB-1', name: 'Əsas anbar', isActive: true, kind: 'shop' }])
  })

  it('steps over a code of its own that a switched-off warehouse holds', async () => {
    warehouses = [{ ...main, code: 'ANB-1', isActive: false }]
    nextCode = () => problem(422, 'numbering.code_series_disabled')
    await open()

    fireEvent.click(await screen.findByRole('button', { name: create959('ANB-2') }))

    await screen.findByText(created('A-001'))
    expect(madeWith).toEqual([{ code: 'ANB-2', name: 'Əsas anbar', isActive: true, kind: 'shop' }])
  })

  it('says why a warehouse was not saved, and keeps the button', async () => {
    warehouses = []
    create = () => problem(409, 'inventory.warehouse_code_taken')
    await open()

    fireEvent.click(await screen.findByRole('button', { name: create959('A-001') }))

    const refused = await screen.findByRole('alert')
    expect(refused.textContent).toContain(az['warehouse.error'].split('{reason}')[0])
    expect(button(create959('A-001'))).toBeTruthy()
  })

  it('names whom to ask where the member may not create warehouses', async () => {
    warehouses = []
    permissions = ['inventory.read', 'inventory.opening', 'inventory.cost.read']
    await open()

    await screen.findByText(az['openingFile.warehouse.none'])
    expect(document.body.textContent).toContain(az['openingFile.warehouse.ask'])
    expect(screen.queryByRole('button', { name: create959('A-001') })).toBeNull()
  })

  it('counts a warehouse that is switched off as none', async () => {
    warehouses = [{ ...main, isActive: false }]
    await open()

    await screen.findByText(az['openingFile.warehouse.none'])
  })

  it('says nothing of it where a warehouse exists', async () => {
    await open()
    choose()
    await checked()

    expect(screen.queryByText(az['openingFile.warehouse.none'])).toBeNull()
  })
})

describe('opening stock template with the goods in it', () => {
  const download = (count: string) => az['openingFile.filled.download'].replace('{count}', count)
  const part = (number: number, files: number) =>
    az['openingFile.filled.part'].replace('{part}', String(number)).replace('{files}', String(files))
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:x')
    URL.revokeObjectURL = vi.fn()
  })

  it('offers it with the count, for the warehouse, and keeps the empty one', async () => {
    goods = { goods: 10, rowsPerFile: 2000, files: 1 }
    await open()

    fireEvent.click(await screen.findByRole('button', { name: download('10') }))
    await waitFor(() => expect(templates).toEqual(['?language=az&warehouseId=w-1&part=1']))
    expect(document.body.textContent).toContain(az['openingFile.filled.hint'])

    press(az['openingFile.template.empty'])
    await waitFor(() => expect(templates).toEqual(['?language=az&warehouseId=w-1&part=1', '?language=az']))
  })

  it('takes the chosen warehouse and one button a file', async () => {
    warehouses = [main, { id: 'w-2', code: 'SHOP', name: 'Mağaza', isActive: true }, { id: 'w-3', code: 'OLD', name: 'K', isActive: false }]
    goods = { goods: 4100, rowsPerFile: 2000, files: 3 }
    await open()
    const select = (await screen.findByLabelText(az['openingFile.filled.warehouse'])) as HTMLSelectElement
    expect([...select.options].map((option) => option.value)).toEqual(['w-1', 'w-2'])

    fireEvent.change(select, { target: { value: 'w-2' } })
    press(part(3, 3))

    await waitFor(() => expect(templates).toEqual(['?language=az&warehouseId=w-2&part=3']))
    expect(button(part(1, 3))).toBeTruthy()
  })

  it('promises no cost to who may not see costs', async () => {
    permissions = ['inventory.read', 'inventory.opening']
    goods = { goods: 10, rowsPerFile: 2000, files: 1 }
    await open()

    await screen.findByRole('button', { name: download('10') })
    expect(document.body.textContent).toContain(az['openingFile.filled.hint.noCost'])
    expect(document.body.textContent).not.toContain(az['openingFile.filled.hint'])
  })

  it('offers only the empty one while there are no products', async () => {
    await open()
    choose()
    await checked()

    expect(button(az['openingFile.template'])).toBeTruthy()
    expect(screen.queryByText(az['openingFile.filled.hint'])).toBeNull()
  })

  it('says why a file was not given and reads the count again', async () => {
    goods = { goods: 4100, rowsPerFile: 2000, files: 3 }
    template = () => {
      goods = { goods: 1900, rowsPerFile: 2000, files: 1 }
      return problem(400, 'inventory.opening_template_part', { part: 3, files: 1 })
    }
    await open()

    fireEvent.click(await screen.findByRole('button', { name: part(3, 3) }))

    expect((await screen.findByRole('alert')).textContent).toContain(az['refusal.inventory.opening_template_part'])
    await screen.findByRole('button', { name: download('1\u00a0900') })
  })
})

/* ERPCO-960: which column of the file is which field. */
describe('a warehouse the program does not know', () => {
  const refused = (row: number, written: string, code = 'inventory.opening_row_warehouse', warehouses?: string[]) => ({
    ...newRow,
    row,
    outcome: 'invalid',
    warehouseCode: written,
    errors: [{ field: 'warehouse', column: 1, code, message: 'Server words.', typed: written, warehouses }],
  })
  const refusedPreview = (...rows: object[]) =>
    json(200, preview({ counts: counts({ total: rows.length, new: 0, invalid: rows.length }), rows }))
  const use = () => az['openingFile.warehouse.use'].replace('{warehouse}', 'MAIN')
  const columns = () =>
    json(200, {
      rows: 1,
      headerRow: 1,
      firstRows: [{ row: 1, cells: ['warehouse', 'code', 'quantity'] }],
      totals: [],
      columns: ['warehouse', 'code', 'quantity'].map((field, index) => ({
        column: index + 1,
        header: field,
        samples: ['1'],
        field,
        problem: null,
        elsewhere: [],
      })),
      fields: ['warehouse', 'code', 'quantity'].map((name) => ({ name, label: name, needed: true })),
      words: [],
      wordCount: 0,
    })

  it('names the codes there are, and says to add a warehouse where there is none', async () => {
    check = () =>
      refusedPreview(
        refused(2, 'Depo', 'inventory.opening_row_warehouse', ['MAIN (Əsas anbar)', 'SHOP (Mağaza)']),
        refused(3, 'Mağaza', 'inventory.opening_row_warehouse_name', ['A (Mağaza)', 'B (Mağaza)']),
        refused(4, 'Yox'),
      )
    await open()
    choose()
    const rows = await checked()

    expect(plain(rows)).toContain(az['openingFile.error.warehouse'].replace('{warehouses}', 'MAIN (Əsas anbar), SHOP (Mağaza)'))
    expect(plain(rows)).toContain(az['openingFile.error.warehouseName'].replace('{warehouses}', 'A (Mağaza), B (Mağaza)'))
    expect(plain(rows)).toContain(az['openingFile.error.noWarehouse'])
    expect(plain(rows)).not.toContain('Server words.')
  })

  it('offers the only warehouse for every row, and loads without the file column', async () => {
    look = columns
    check = () => (sent.at(-1)!.query.includes('columns=') ? json(200, preview()) : refusedPreview(refused(2, 'Depo'), refused(3, 'Depo')))
    await open()
    choose()
    await checked()
    fireEvent.click(await screen.findByRole('button', { name: use() }))

    await waitFor(() => expect(off()).toBe(false))
    const asked = new URLSearchParams(sent.at(-1)!.query)
    expect([asked.get('columns'), asked.get('warehouseId')]).toEqual(['1:-,2:code,3:quantity', 'w-1'])
    confirmLoad()
    await waitFor(() => expect(applied()).toHaveLength(1))
    const loadedWith = new URLSearchParams(applied()[0].query)
    expect([loadedWith.get('columns'), loadedWith.get('warehouseId')]).toEqual(['1:-,2:code,3:quantity', 'w-1'])
  })

  it('keeps the columns matched by hand when the only warehouse is taken', async () => {
    look = () =>
      json(200, {
        rows: 1,
        headerRow: 1,
        firstRows: [{ row: 1, cells: ['Anbar', 'Artikul', 'Say'] }],
        totals: [],
        columns: [
          { column: 1, header: 'Anbar', samples: ['Depo'], field: 'warehouse', problem: null, elsewhere: [] },
          { column: 2, header: 'Artikul', samples: ['1'], field: 'code', problem: null, elsewhere: [] },
          { column: 3, header: 'Say', samples: ['1'], field: null, problem: 'unknown', elsewhere: [] },
        ],
        fields: ['warehouse', 'code', 'quantity'].map((name) => ({ name, label: name, needed: true })),
        words: [],
        wordCount: 0,
      })
    check = () => {
      const chosen = new URLSearchParams(sent.at(-1)!.query).get('columns')
      if (!chosen) return problem(400, 'metadata.import_header_invalid', { columns: [{ column: 3, header: 'Say', problem: 'unknown' }] })
      return chosen.startsWith('1:-') ? json(200, preview()) : refusedPreview(refused(2, 'Depo'))
    }
    await open()
    choose()
    await screen.findByRole('table', { name: az['columnMatch.columns'] })
    fireEvent.change(screen.getByRole('combobox', { name: 'Say' }), { target: { value: 'quantity' } })
    press(az['columnMatch.check'].replace('{count}', '1'))
    await checked()
    fireEvent.click(await screen.findByRole('button', { name: use() }))

    await waitFor(() => expect(off()).toBe(false))
    const asked = new URLSearchParams(sent.at(-1)!.query)
    expect([asked.get('columns'), asked.get('warehouseId')]).toEqual(['1:-,2:code,3:quantity', 'w-1'])
  })

  it.each([
    ['the file writes two warehouses', ['Depo', 'Mağaza'], [main]],
    ['the company has two warehouses', ['Depo'], [main, { ...main, id: 'w-2', code: 'SHOP' }]],
  ])('offers nothing when %s', async (_, names, there) => {
    warehouses = there
    check = () => refusedPreview(...names.map((name, index) => refused(index + 2, name)))
    await open()
    choose()
    await checked()

    expect(screen.queryByRole('button', { name: use() })).toBeNull()
  })
})

describe('matching the columns of an opening stock file', () => {
  const column = (number: number, header: string, field: string | null) => ({
    column: number,
    header,
    samples: ['1'],
    field,
    problem: field ? null : 'unknown',
    elsewhere: [],
  })
  const found = () =>
    json(200, {
      rows: 1,
      headerRow: 3,
      firstRows: [
        { row: 1, cells: ['Qalıq hesabatı'] },
        { row: 2, cells: [] },
        { row: 3, cells: ['Artikul', 'Say'] },
        { row: 4, cells: ['P-1', '5'] },
        { row: 5, cells: ['Cəmi', '5'] },
      ],
      totals: [{ row: 5, word: 'Cəmi' }],
      columns: [column(1, 'Artikul', 'code'), column(2, 'Say', null)],
      fields: [
        { name: 'warehouse', label: 'Anbar', needed: true },
        { name: 'code', label: 'Kod', needed: true },
        { name: 'quantity', label: 'Miqdar', needed: true },
      ],
      words: [],
      wordCount: 0,
    })
  const run = () => screen.getByRole<HTMLButtonElement>('button', { name: az['columnMatch.check'].replace('{count}', '1') })
  const pick = (name: string, value: string) => fireEvent.change(screen.getByRole('combobox', { name }), { target: { value } })

  it('asks for the columns and the warehouse, and sends both with the check and the load', async () => {
    warehouses = [main, { ...main, id: 'w-2', code: 'SHOP', name: 'Mağaza' }]
    look = found
    check = () =>
      sent.at(-1)!.query.includes('columns=')
        ? json(200, preview())
        : problem(400, 'metadata.import_header_invalid', { columns: [{ column: 2, header: 'Say', problem: 'unknown' }] })
    await open()
    choose()

    await screen.findByRole('table', { name: az['columnMatch.columns'] })
    expect(screen.queryByRole('alert')).toBeNull()
    expect(off()).toBe(true)
    pick('Say', 'quantity')
    expect(screen.getByText(az['columnMatch.problem.warehouse'])).toBeTruthy()
    expect(run().disabled).toBe(true)
    pick(az['columnMatch.warehouse'], 'w-2')
    fireEvent.click(run())

    await checked()
    const asked = new URLSearchParams(sent.at(-1)!.query)
    expect([asked.get('columns'), asked.get('warehouseId')]).toEqual(['1:code,2:quantity', 'w-2'])
    confirmLoad()
    await waitFor(() => expect(applied()).toHaveLength(1))
    const loadedWith = new URLSearchParams(applied()[0].query)
    expect([loadedWith.get('columns'), loadedWith.get('warehouseId')]).toEqual(['1:code,2:quantity', 'w-2'])
  })

  it('takes the only warehouse by itself, and keeps what was said when the columns are opened again', async () => {
    look = found
    check = () => json(200, preview())
    await open()
    choose()
    await checked()
    press(az['columnMatch.change'])
    await screen.findByRole('table', { name: az['columnMatch.columns'] })
    // What was checked before is not what would be loaded now.
    expect(screen.queryByRole('table', { name: az['openingFile.rows'] })).toBeNull()
    expect(off()).toBe(true)
    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: az['columnMatch.warehouse'] }).value).toBe('w-1')
    pick('Say', 'quantity')
    fireEvent.click(run())
    await checked()
    expect(new URLSearchParams(sent.at(-1)!.query).get('warehouseId')).toBe('w-1')

    press(az['columnMatch.change'])
    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: 'Say' }).value).toBe('quantity')
  })

  const headerRefusedUntilMatched = (then: () => Response) => () =>
    sent.at(-1)!.query.includes('columns=')
      ? then()
      : problem(400, 'metadata.import_header_invalid', { columns: [{ column: 2, header: 'Say', problem: 'unknown' }] })

  it('leaves out a column the server reads as a field this company does not have', async () => {
    look = () =>
      json(200, {
        rows: 1,
        headerRow: 1,
        firstRows: [{ row: 1, cells: ['Artikul', 'Say', 'Seriya'] }],
        totals: [],
        columns: [column(1, 'Artikul', 'code'), column(2, 'Say', 'quantity'), column(3, 'Seriya', 'characteristic')],
        fields: [
          { name: 'warehouse', label: 'Anbar', needed: true },
          { name: 'code', label: 'Kod', needed: true },
          { name: 'quantity', label: 'Miqdar', needed: true },
        ],
        words: [],
        wordCount: 0,
      })
    check = headerRefusedUntilMatched(() => json(200, preview()))
    await open()
    choose()
    await screen.findByRole('table', { name: az['columnMatch.columns'] })

    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: 'Seriya' }).value).toBe('-')
    expect(screen.getByText(az['columnMatch.unsupported'])).toBeTruthy()
    fireEvent.click(run())
    await checked()
    expect(new URLSearchParams(sent.at(-1)!.query).get('columns')).toBe('1:code,2:quantity,3:-')
  })

  it('goes back to the columns after a refused check, without the warehouse that was switched off', async () => {
    const second = { ...main, id: 'w-2', code: 'SHOP', name: 'Mağaza' }
    warehouses = [main, second]
    look = found
    check = headerRefusedUntilMatched(() => problem(400, 'inventory.warehouse_inactive'))
    await open()
    choose()
    await screen.findByRole('table', { name: az['columnMatch.columns'] })
    pick('Say', 'quantity')
    pick(az['columnMatch.warehouse'], 'w-2')
    fireEvent.click(run())
    await screen.findByRole('alert')

    warehouses = [main, { ...second, isActive: false }, { ...main, id: 'w-3', code: 'NEW', name: 'Yeni' }]
    press(az['columnMatch.change'])
    await screen.findByRole('option', { name: 'NEW Yeni' })
    expect(screen.getByRole<HTMLSelectElement>('combobox', { name: az['columnMatch.warehouse'] }).value).toBe('')
    expect(run().disabled).toBe(true)
  })

  it('says why the columns of a checked file could not be opened', async () => {
    look = () => problem(503, 'server.busy')
    check = () => json(200, preview())
    await open()
    choose()
    await checked()
    expect(screen.queryByRole('alert')).toBeNull()
    press(az['columnMatch.change'])
    expect(await screen.findByRole('alert')).toBeTruthy()
  })

  /* ERPCO-995: a title above the column names, and a total under the rows. */
  it('sends the row of the column names with the check and the load, and names the rows left out', async () => {
    look = found
    check = headerRefusedUntilMatched(() => json(200, preview({ headerRow: 3, totals: [{ row: 5, word: 'Cəmi' }] })))
    await open()
    choose()
    await screen.findByRole('table', { name: az['columnMatch.columns'] })
    pick('Say', 'quantity')
    fireEvent.click(run())
    await checked()

    const line = document.querySelector('.left-out')!.textContent!
    expect(line).toContain('(1–2)')
    expect(line).toContain('(5)')
    confirmLoad()
    await waitFor(() => expect(applied()).toHaveLength(1))
    expect(new URLSearchParams(applied()[0].query).get('headerRow')).toBe('3')
  })

  it('says that the columns are read as they were chosen for an earlier file (ERPCO-996)', async () => {
    check = () => json(200, preview({ remembered: true }))
    await open()
    choose()
    await checked()
    expect(screen.getByText(az['columnMatch.remembered'])).toBeTruthy()
  })

  it('counts and sends a total row that is kept', async () => {
    look = found
    check = headerRefusedUntilMatched(() => json(200, preview()))
    await open()
    choose()
    await screen.findByRole('table', { name: az['columnMatch.columns'] })
    pick('Say', 'quantity')
    fireEvent.click(screen.getByRole('checkbox', { name: az['columnMatch.total'].replace('{row}', '5').replace('{word}', 'Cəmi') }))
    fireEvent.click(button(az['columnMatch.check'].replace('{count}', '2')))
    await checked()
    expect(new URLSearchParams(sent.at(-1)!.query).get('keepTotals')).toBe('true')
  })
})
