import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json } from '../expenses/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { OpeningMoney } from './OpeningMoney'
import { serveTills } from './testing'

/* ERPCO-958: old debts from a file, of customers and to suppliers. */

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[], limited: false }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions, restrictLocations: session.limited } }),
}))
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({ ariaLabel, value, onChange }: { ariaLabel: string; value: string; onChange: (id: string, label: string) => void }) => (
    <input aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, event.target.value)} />
  ),
}))

const CUSTOMERS = '/api/payments/opening-debts/import'
const SUPPLIERS = '/api/payments/supplier-opening-debts/import'
const CSV = 'customer,amount\nBahar MMC,100\n'
const ALL = ['payments.out', 'payments.read', 'payments.opening', 'parties.read', 'inventory.cost.read']

const counts = (more: object = {}) => ({ rows: 1, toSave: 1, empty: 0, invalid: 0, filled: 0, parties: 1, amount: '100.00', ...more })
const newRow = {
  row: 2,
  outcome: 'new',
  name: 'Bahar MMC',
  customerName: 'Bahar MMC',
  number: 'Köhnə borc',
  documentDate: '2026-11-30',
  dueDate: null,
  amount: '100.00',
  filled: true,
  errors: [],
}
const preview = (more: object = {}) => ({
  entryDate: '2026-12-01',
  currency: 'AZN',
  totalNumber: 'Köhnə borc',
  totalDate: '2026-11-30',
  counts: counts({ filled: 1 }),
  rows: [newRow],
  ...more,
})

type Sent = { path: string; body: string; type: string | null; key: string | null }
let sent: Sent[] = []
let reads: string[] = []
let check: () => Response
let apply: () => Response

beforeEach(() => {
  resetUnsavedChanges()
  session.permissions = ALL
  session.limited = false
  sent = []
  check = () => json(preview())
  apply = () => json({ entryDate: '2026-12-01', currency: 'AZN', counts: counts({ filled: 1 }) })
  reads = serveTills({ openings: () => ({ startDate: '2026-12-01', currency: 'AZN', rows: [] }) }).reads
  const rest = globalThis.fetch
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (init?.method !== 'POST' || !pathname.includes('/import')) return rest(input, init)
      const headers = new Headers(init.headers)
      sent.push({
        path: pathname,
        body: new TextDecoder().decode(init.body as ArrayBuffer),
        type: headers.get('Content-Type'),
        key: headers.get('Idempotency-Key'),
      })
      return pathname.endsWith('/apply') ? apply() : check()
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <OpeningMoney />
    </IntlProvider>,
  )
const plain = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim()
/** The list of debts to suppliers is on screen, so a button it would offer is there by now. */
async function supplierListShown() {
  const section = (await screen.findByRole('heading', { name: az['opening.suppliers'] })).closest('section')!
  await within(section).findByText(az['opening.none'])
}
const loadButton = () => screen.getByRole('button', { name: new RegExp(`^${az['openingFile.load']}`) })
const off = () => loadButton().getAttribute('aria-disabled') === 'true'

async function openScreen(side: 'customer' | 'supplier' = 'customer') {
  fireEvent.click(await screen.findByRole('button', { name: az[`debtFile.open.${side}`] }))
  return (await screen.findByRole('toolbar', { name: az[`debtFile.title.${side}`] })).closest('section')!
}
function choose(name = 'borclar.csv') {
  const input = document.querySelector('input[type="file"]')!
  fireEvent.change(input, { target: { files: [new File([CSV], name, { type: 'text/csv' })] } })
}
/** Loads through the question the screen asks first. */
async function load() {
  await waitFor(() => expect(off()).toBe(false))
  fireEvent.click(loadButton())
  const dialog = await screen.findByRole('alertdialog')
  fireEvent.click(within(dialog).getByRole('button', { name: az['openingFile.load'] }))
}

describe('old debts of customers from a file', () => {
  it('checks the file, names the number and date a total gets, loads it and keeps what was typed on the page', async () => {
    show()
    const typed = () => screen.getByLabelText(`${az['opening.debt.number']}, 1`) as HTMLInputElement
    await screen.findByRole('group', { name: az['opening.debt.new'] })
    fireEvent.change(typed(), { target: { value: 'FS-9' } })
    const page = document.querySelector<HTMLElement>('.opening-money')!
    const listReads = () => reads.filter((path) => path === '/api/payments/opening-debts').length
    const before = listReads()

    const file = await openScreen()
    expect(page.hidden).toBe(true)
    expect(off()).toBe(true)
    choose()
    await within(file).findByRole('table')
    expect(plain(file)).toMatch(/Köhnə borc nömrəsi və 30\.11\.2026 tarixi ilə saxlanacaq/)
    expect(sent.map(({ path, body, type, key }) => [path, body, type, key])).toEqual([[CUSTOMERS, CSV, 'text/csv', null]])

    await load()
    await within(file).findByText(/^Yazılan borc: 1\./)
    expect(sent[1].path).toBe(`${CUSTOMERS}/apply`)
    expect(sent[1].body).toBe(CSV)
    expect(sent[1].key).toBeTruthy()
    expect(plain(file)).toContain(az['debtFile.compare'])

    fireEvent.click(within(file).getByRole('button', { name: new RegExp(`^${az['form.close']}`) }))
    await waitFor(() => expect(document.querySelector('.debt-file')).toBeNull())
    expect(page.hidden).toBe(false)
    expect(typed().value).toBe('FS-9')
    await waitFor(() => expect(listReads()).toBeGreaterThan(before))
  })

  it('lists every fault of every row with the customer and what to do, and loads nothing', async () => {
    const bad = (row: number, name: string, errors: object[]) => ({ ...newRow, row, outcome: 'invalid', name, customerName: null, filled: false, errors })
    check = () =>
      json(
        preview({
          counts: counts({ rows: 5, toSave: 0, invalid: 5 }),
          rows: [
            bad(2, 'Bahr', [{ field: 'customer', code: 'payments.customer_not_found', message: 'x', typed: 'Bahr', nearest: 'Bahar MMC' }]),
            { ...bad(3, 'Şirin', [
              { field: 'number', code: 'payments.opening_debt_duplicate', message: 'x', standing: '75.50' },
              { field: 'amount', code: 'payments.opening_row_amount', message: 'x', typed: 'yüz' },
            ]), customerName: 'Şirin MMC', number: 'FS-1', amount: '0' },
            bad(4, 'Kənd', [{ column: 3, code: 'payments.brand_new_code', message: 'Something new.' }]),
            { ...bad(5, 'Günəş', [{ field: 'number', code: 'payments.opening_debt_duplicate', message: 'x', rows: [6] }]), filled: true, number: 'Köhnə borc' },
            { ...bad(7, 'Araz', [{ field: 'number', code: 'payments.opening_debt_duplicate', message: 'x' }]), filled: true, number: 'Köhnə borc' },
          ],
        }),
      )
    show()
    const file = await openScreen()
    choose()
    const table = await within(file).findByRole('table')
    const said = within(table).getAllByRole('row').slice(1).map(plain)
    expect(said[0]).toContain('“Bahr” adlı müştəri yoxdur.')
    expect(said[0]).toContain('Yaxın ad: Bahar MMC.')
    expect(said[1]).toContain('Şirin MMC üçün FS-1 nömrəli köhnə borc artıq yazılıb.')
    expect(said[1]).toMatch(/Artıq yazılan: 75,50 ₼/)
    expect(said[1]).toContain(az['debtFile.error.amountUnread'])
    expect(said[1]).toContain('yüz')
    expect(said[2]).toContain('Something new. (payments.brand_new_code)')
    // An amount the server could not read is not shown as zero, and a total listed twice names whose it is.
    expect(said[1]).not.toContain('0,00')
    expect(said[3]).toContain('Günəş üzrə ümumi borc faylda bir neçə dəfə var (sətirlər: 6).')
    expect(said[4]).toContain('Araz üzrə ümumi köhnə borc artıq Köhnə borc nömrəsi ilə yazılıb.')
    expect(off()).toBe(true)
  })

  it('names the tax IDs a number fits, and says to write one with its zeros', async () => {
    const error = { field: 'taxId', code: 'payments.opening_row_tax_id_two_ways', message: 'x', typed: '101', meant: ['0101', '00101'] }
    check = () => json(preview({ counts: counts({ toSave: 0, invalid: 1 }), rows: [{ ...newRow, outcome: 'invalid', errors: [error] }] }))
    show()
    const file = await openScreen()
    choose()
    const table = await within(file).findByRole('table')
    expect(plain(within(table).getAllByRole('row')[1])).toContain(
      [
        az['debtFile.error.taxIdTwoWays'],
        az['import.row.typed'].replace('{value}', '101'),
        az['debtFile.error.taxIdLostZeros'].replace('{taxIds}', '0101, 00101'),
      ].join(' '),
    )
    expect(off()).toBe(true)
  })

  it('says what to write for an amount with one mark and three digits', async () => {
    const error = { field: 'amount', code: 'payments.opening_row_amount_mark', message: 'x' }
    const bad = (row: number, typed: string, meant: string[]) => ({
      ...newRow, row, outcome: 'invalid', amount: '0.00', errors: [{ ...error, typed, meant }],
    })
    check = () =>
      json(preview({ counts: counts({ rows: 2, toSave: 0, invalid: 2 }), rows: [bad(2, '1.250', ['1250', '1.25']), bad(3, '1,005', ['1005'])] }))
    show()
    const file = await openScreen()
    choose()
    const table = await within(file).findByRole('table')
    const said = within(table).getAllByRole('row').slice(1).map(plain)
    const column = az['debtFile.column.amount']
    expect(said[0]).toContain(az['debtFile.error.amountMark'].replace('{column}', column).replace('{whole}', '1250').replace('{fraction}', '1.25'))
    expect(said[0]).toContain(az['import.row.typed'].replace('{value}', '1.250'))
    expect(said[1]).toContain(az['debtFile.error.amountMarkWhole'].replace('{column}', column).replace('{whole}', '1005'))
    expect(off()).toBe(true)
  })

  it('says which column is missing', async () => {
    check = () =>
      json(
        {
          title: 'x',
          status: 422,
          code: 'metadata.import_header_invalid',
          columns: [{ column: null, header: null, field: 'customer', problem: 'missing' }],
        },
        422,
      )
    show()
    await openScreen()
    choose()
    expect((await screen.findByRole('listitem')).textContent).toBe(az['debtFile.header.noParty.customer'])
  })

  it('says it is not known whether a load happened, and sends it again under the same key', async () => {
    apply = () => json({ title: 'x', status: 500, code: 'metadata.import_stopped' }, 500)
    show()
    const file = await openScreen()
    choose()
    await load()
    await waitFor(() => expect(plain(file)).toContain('Borcların yazılıb-yazılmadığı məlum deyil.'))
    await load()
    await waitFor(() => expect(sent).toHaveLength(3))
    expect(sent[2].key).toBe(sent[1].key)
  })
})

describe('old debts to suppliers from a file', () => {
  it('shows what each supplier gets, says document numbers are not kept, and loads on the supplier path', async () => {
    check = () =>
      json({
        entryDate: '2026-12-01',
        currency: 'AZN',
        documentsNotKept: true,
        counts: counts({ rows: 2, toSave: 2, amount: '300.00' }),
        suppliers: [{ supplierId: 's-1', supplierName: 'Alfa MMC', rows: 2, amount: '300.00' }],
        rows: [{ row: 2, outcome: 'new', name: 'Alfa MMC', supplierName: 'Alfa MMC', amount: '100.00', errors: [] }],
      })
    apply = () => json({ entryDate: '2026-12-01', currency: 'AZN', counts: counts({ rows: 2, toSave: 2, amount: '300.00' }) })
    show()
    const file = await openScreen('supplier')
    choose('borclar.xlsx')
    const totals = await within(file).findByRole('table', { name: az['debtFile.suppliers'] })
    expect(plain(totals)).toMatch(/Alfa MMC.*2.*300,00 ₼/)
    expect(plain(file)).toContain(az['debtFile.documentsNotKept'])
    expect(plain(file)).toContain(az['debtFile.oneSupplierOneFile'])

    await load()
    // Two rows, one supplier: one debt is written.
    await within(file).findByText(/^Yazılan borc: 1\./)
    expect(sent.map(({ path }) => path)).toEqual([SUPPLIERS, `${SUPPLIERS}/apply`])
    expect(sent[1].type).toBe('application/vnd.openxmlformats-officedocument.spreadsheetml.sheet')
  })

  it('says to keep one supplier in one file when the file is to be split', async () => {
    check = () => json({ title: 'x', status: 422, code: 'metadata.import_limit_exceeded', limit: 'rows', max: 2000 }, 422)
    show()
    await openScreen('supplier')
    choose()
    const said = await screen.findByRole('alert')
    expect(said.textContent).toContain(az['debtFile.oneSupplierOneFile'])
  })
})

describe('who is offered the load from a file', () => {
  it('offers neither without the right to enter old debts', async () => {
    session.permissions = ['payments.out', 'payments.read', 'parties.read', 'inventory.cost.read']
    show()
    await supplierListShown()
    await screen.findByRole('heading', { name: az['opening.debt.title'] })
    expect(screen.queryByRole('button', { name: az['debtFile.open.customer'] })).toBeNull()
    expect(screen.queryByRole('button', { name: az['debtFile.open.supplier'] })).toBeNull()
  })

  it('offers no supplier load to a member limited to shops', async () => {
    session.limited = true
    show()
    await supplierListShown()
    expect(screen.queryByRole('button', { name: az['debtFile.open.supplier'] })).toBeNull()
    expect(screen.queryByRole('button', { name: az['debtFile.open.customer'] })).toBeNull()
  })
})
