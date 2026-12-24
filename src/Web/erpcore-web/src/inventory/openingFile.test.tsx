import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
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

const counts = (more: object = {}) => ({ total: 1, new: 1, existing: 0, empty: 0, invalid: 0, rounded: 0, ...more })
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
}
const preview = (more: object = {}) => ({
  asOf: '2025-03-01',
  currency: 'AZN',
  counts: counts(),
  warehouses: [
    { id: 'w-1', code: 'MAIN', name: 'Əsas anbar', lineCount: 1, totalCost: '200.00', existingLineCount: 0, existingTotalCost: '0.00' },
  ],
  rows: [newRow],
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
let check: () => Response
let apply: () => Response

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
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
      if (pathname === '/api/identity/company/calendar') return json(200, { today: TODAY })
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

async function open() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockDocuments kind="opening" />
      </main>
    </IntlProvider>,
  )
  press(az['openingFile.button'])
  await waitFor(() => expect(dateBox().value).toBe('2025-03-01'))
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
                { code: 'inventory.opening_row_differs', message: 'Differs.', documentNumber: 'IQ/2025/0007' },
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
    expect(plain(rows)).toContain('IQ/2025/0007 sənədində')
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
          warehouses: [{ id: 'w-1', code: 'MAIN', name: 'Əsas anbar', lineCount: 1, existingLineCount: 0 }],
          rows: [hidden],
        }),
      )
    await open()
    choose()
    await checked()

    expect(screen.queryByRole('columnheader', { name: az['journal.column.totalCost'] })).toBeNull()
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

  it('keeps the chosen date for the next file', async () => {
    await open()
    fireEvent.change(dateBox(), { target: { value: '2025-02-01' } })
    await chooseAndLoad()
    await screen.findByText(az['openingFile.done'])

    press(az['openingFile.another'])

    expect(dateBox().value).toBe('2025-02-01')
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
