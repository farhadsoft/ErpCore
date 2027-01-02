import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ScreenLinkContext, type FixScreen } from '../components/screenLinks'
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

/** A list of another program: its balance column may go both ways, and nobody knows its last one. */
const looked = (side: 'customer' | 'supplier', more: object = {}) => {
  const column = (number: number, header: string, field: string | null, problem: string | null = null) => ({
    column: number, header, samples: ['x'], field, problem, elsewhere: [],
  })
  const field = (name: string, label: string, needed = false) => ({ name, label, needed })
  return json({
    rows: 1,
    headerRow: 3,
    firstRows: [{ row: 3, cells: ['Ad', 'Saldo', 'Son satış'] }],
    totals: [{ row: 5, word: 'Cəmi' }],
    columns: [column(1, 'Ad', side), column(2, 'Saldo', null, 'balance'), column(3, 'Son satış', null, 'unknown')],
    fields: [
      field(side, az[`form.field.${side}`]),
      field('taxId', az['debtFile.column.taxId']),
      field('amount', az['debtFile.column.amount'], true),
    ],
    words: [],
    wordCount: 0,
    ...more,
  })
}
const headerRefused = () =>
  json(
    {
      title: 'x',
      status: 400,
      code: 'metadata.import_header_invalid',
      columns: [{ column: null, header: null, field: 'customer', problem: 'missing' }],
    },
    400,
  )

type Sent = { path: string; query: string; body: string; type: string | null; key: string | null }
let sent: Sent[] = []
let reads: string[] = []
let check: () => Response
let apply: (signal: AbortSignal) => Response | Promise<Response>
let look: () => Response
let country = 'AZ'
/** The debts to suppliers already saved. */
let owed: object[] = []

beforeEach(() => {
  resetUnsavedChanges()
  session.permissions = ALL
  session.limited = false
  sent = []
  check = () => json(preview())
  apply = () => json({ entryDate: '2026-12-01', currency: 'AZN', counts: counts({ filled: 1 }) })
  look = () => looked('customer')
  country = 'AZ'
  owed = []
  reads = serveTills({ openings: () => ({ startDate: '2026-12-01', currency: 'AZN', rows: [] }) }).reads
  const rest = globalThis.fetch
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname, search } = new URL(String(input), window.location.origin)
      if (init?.method !== 'POST' && pathname === '/api/identity/company') return json({ countryCode: country })
      if (init?.method !== 'POST' && pathname === '/api/payments/supplier-opening-debts') return json({ rows: owed })
      if (init?.method !== 'POST' || !pathname.includes('/import')) return rest(input, init)
      const headers = new Headers(init.headers)
      sent.push({
        path: pathname,
        query: search,
        body: new TextDecoder().decode(init.body as ArrayBuffer),
        type: headers.get('Content-Type'),
        key: headers.get('Idempotency-Key'),
      })
      if (pathname.endsWith('/columns')) return look()
      return pathname.endsWith('/apply') ? apply(init.signal!) : check()
    }),
  )
})

afterEach(() => {
  vi.useRealTimers()
  cleanup()
  vi.unstubAllGlobals()
})

const show = (screenLink: (screen: FixScreen) => (() => void) | null = () => null) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ScreenLinkContext.Provider value={screenLink}>
        <OpeningMoney />
      </ScreenLinkContext.Provider>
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

  it('names who has the name beside a wrong tax ID, and the columns that may hold what a row lacks (decision 226)', async () => {
    const bad = (row: number, error: object) => ({ ...newRow, row, outcome: 'invalid', customerName: null, errors: [{ message: 'x', ...error }] })
    const unknown = { field: 'taxId', code: 'payments.supplier_not_found', typed: '300456789' }
    check = () =>
      json(
        preview({
          counts: counts({ rows: 6, toSave: 0, invalid: 6 }),
          rows: [
            bad(2, { ...unknown, sameName: [{ name: 'Şəki Halva Sexi', taxId: '1600456786' }] }),
            bad(3, { ...unknown, sameName: [{ name: 'Şəki Halva Sexi' }] }),
            bad(4, unknown),
            bad(5, { field: 'supplier', code: 'payments.opening_row_party_missing', notLoaded: ['Firma'] }),
            bad(6, { field: 'number', code: 'payments.opening_row_number_missing', notLoaded: ['Kağız', 'Qeyd'] }),
            { ...bad(7, unknown), name: null },
          ],
        }),
      )
    show()
    const file = await openScreen('supplier')
    choose()
    const said = within(await within(file).findByRole('table')).getAllByRole('row').slice(1).map(plain)
    expect(said[0]).toContain('VÖEN 300456789 ilə “Bahar MMC” adlı təchizatçı yoxdur. Eyni adlı: Şəki Halva Sexi, VÖEN 1600456786. Sətirdə VÖEN-i düzəldin.')
    expect(said[1]).toContain('Eyni adlı: Şəki Halva Sexi. Sətirdə')
    expect(said[2]).toContain('VÖEN 300456789 ilə “Bahar MMC” adlı təchizatçı yoxdur. Əvvəlcə təchizatçıları yükləyin və ya sətri düzəldin.')
    expect(said[3]).toContain('Yüklənməyən sütunlar: Firma. «Sütunları dəyiş»')
    expect(said[4]).toContain('Sətirdə tarix var, nömrə yoxdur. Yüklənməyən sütunlar: Kağız, Qeyd.')
    // A row without a name has only its tax ID to say (ERPCO-1054).
    expect(said[5]).toContain('VÖEN 300456789 ilə təchizatçı yoxdur. Əvvəlcə təchizatçıları')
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
    expect(said[0]).toContain(az['debtFile.error.amountMark'].replace('{column}', column).replace('{whole}', '1250').replace('{fraction}', '1,25'))
    expect(said[0]).toContain(az['import.row.typed'].replace('{value}', '1.250'))
    expect(said[1]).toContain(az['debtFile.error.amountMarkWhole'].replace('{column}', column).replace('{whole}', '1005'))
    expect(off()).toBe(true)
  })

  it('says which column is missing when the columns cannot be read either, and may be asked again', async () => {
    check = headerRefused
    look = () => json({ title: 'x', status: 503, code: 'server.busy' }, 503)
    show()
    await openScreen()
    choose()
    expect((await screen.findByRole('listitem')).textContent).toBe(az['debtFile.header.noParty.customer'])
    look = () => looked('customer')
    fireEvent.click(screen.getByRole('button', { name: az['journal.retry'] }))
    await columnTable()
  })

  it('offers no second try for a fault of the file itself', async () => {
    check = () => json({ title: 'x', status: 400, code: 'metadata.import_file_unreadable' }, 400)
    show()
    await openScreen()
    choose()
    await screen.findByRole('alert')
    expect(screen.queryByRole('button', { name: az['journal.retry'] })).toBeNull()
    check = () => json({ title: 'x', status: 409, code: 'metadata.import_busy' }, 409)
    choose()
    expect(await screen.findByRole('button', { name: az['journal.retry'] })).toBeTruthy()
  })

  it('says to open the period when the start date is in a closed one, leads there and may be asked again (ERPCO-1085)', async () => {
    check = () => json({ title: 'x', status: 400, code: 'identity.period_closed', closedUntil: '2026-12-30' }, 400)
    const opened = vi.fn()
    show((asked) => () => opened(asked))
    const file = await openScreen()
    choose()

    const said = await screen.findByRole('alert')
    expect(plain(said)).toContain(
      'Fayl yoxlanılmadı: Köhnə borc başlanğıc tarixi (01.12.2026) ilə yazılır, dövr isə 30.12.2026 tarixinədək bağlıdır. ' +
        'Tənzimləmələr > Şirkət bölməsində dövrü açın (bunu administrator edir), sonra yenidən cəhd edin. ' +
        'Yükləmədən sonra dövrü yenidən bağlayın.',
    )
    expect(plain(said)).not.toContain('Daha sonrakı tarix seçin')
    fireEvent.click(within(said).getByRole('button', { name: az['problem.openCompanySettings'] }))
    expect(opened).toHaveBeenCalledWith('settings.company')

    // The period is opened: the same file is checked again, without choosing it anew.
    check = () => json(preview())
    fireEvent.click(within(said).getByRole('button', { name: az['journal.retry'] }))
    await within(file).findByRole('table')
    expect(sent.map(({ path, body }) => [path, body])).toEqual([[CUSTOMERS, CSV], [CUSTOMERS, CSV]])
  })

  it('says the same when the period was closed between the check and the load (ERPCO-1085)', async () => {
    apply = () => json({ title: 'x', status: 400, code: 'identity.period_closed', closedUntil: '2026-12-30' }, 400)
    show((asked) => () => void asked)
    const file = await openScreen()
    choose()
    await load()
    await waitFor(() => expect(plain(file)).toContain('dövr isə 30.12.2026 tarixinədək bağlıdır'))
    expect(plain(file)).not.toContain('Daha sonrakı tarix seçin')
    expect(within(file).getByRole('button', { name: az['problem.openCompanySettings'] })).toBeTruthy()
  })

  it('says that nothing was written when the books changed during the load', async () => {
    apply = () => json({ title: 'x', status: 409, code: 'payments.opening_file_books_changed' }, 409)
    show()
    const file = await openScreen()
    choose()
    await load()
    await waitFor(() => expect(plain(file)).toContain(az['refusal.payments.opening_file_books_changed']))
    expect(plain(file)).not.toContain('Borcların yazılıb-yazılmadığı məlum deyil.')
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

  /** A load the server has not answered: it ends when `answer` is called, or when the screen gives the request up. */
  async function loadWithNoAnswerYet() {
    let answer = () => {}
    apply = (signal) =>
      new Promise<Response>((resolve, reject) => {
        signal.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
        answer = () => resolve(json({ entryDate: '2026-12-01', currency: 'AZN', counts: counts({ filled: 1 }) }))
      })
    show()
    const file = await openScreen()
    choose()
    await waitFor(() => expect(off()).toBe(false))
    // Before the load starts, so its time limit runs on the test's clock.
    vi.useFakeTimers({ shouldAdvanceTime: true })
    await load()
    return { file, answer: () => act(async () => answer()) }
  }

  it('waits minutes for a load and shows no error over one that worked (ERPCO-1123)', async () => {
    const { file, answer } = await loadWithNoAnswerYet()
    await act(() => vi.advanceTimersByTimeAsync(4 * 60_000))
    expect(within(file).queryByRole('alert')).toBeNull()

    await answer()
    await within(file).findByText(/^Yazılan borc: 1\./)
  })

  it('gives a load up after five minutes and says the outcome is unknown', async () => {
    const { file } = await loadWithNoAnswerYet()
    await act(() => vi.advanceTimersByTimeAsync(5 * 60_000 + 1))

    expect(plain(file)).toContain('Borcların yazılıb-yazılmadığı məlum deyil.')
  })
})

/* ERPCO-1068: what the pilot's look at the two files of debts found. */
describe('the words of the screen of a debt file (ERPCO-1068)', () => {
  it('says before a file is chosen that the own file of the owner will do', async () => {
    show()
    const file = await openScreen()

    expect(plain(file)).toContain(az['debtFile.ownFile'])
  })

  it('does not call a written 0 empty, and counts its row among the rows that are not written', async () => {
    const zero = { ...newRow, row: 3, outcome: 'empty', name: 'Şirin MMC', customerName: 'Şirin MMC', amount: '0.00', filled: false }
    check = () => json(preview({ headerRow: 2, totals: [{ row: 4, word: 'Cəmi' }], counts: counts({ rows: 2, empty: 1 }), rows: [newRow, zero] }))
    show()
    const file = await openScreen()
    choose()
    const table = await within(file).findByRole('table', { name: az['openingFile.rows'] })
    expect(plain(within(table).getAllByRole('row')[2])).toContain('Məbləğ boşdur və ya 0-dır: ötürülür')
    expect(plain(file)).toContain('Boş və ya 0: 1')

    await waitFor(() => expect(off()).toBe(false))
    fireEvent.click(loadButton())
    // One row above the column names, one total and one row with 0.
    expect(plain(await screen.findByRole('alertdialog'))).toMatch(new RegExp(`${az['import.detail.leftOut']}:? ?3`))
  })

  it.each([
    ['customer', az['opening.suppliers'], 'təchizatçı rolu'],
    ['supplier', az['opening.debt.title'], 'müştəri rolu'],
  ] as const)('names the screen and the block for an amount below zero of a %s', async (side, block, role) => {
    const error = { field: 'amount', code: 'payments.opening_row_negative', message: 'x', typed: '-50' }
    const rows = [{ ...newRow, outcome: 'invalid', amount: '0.00', errors: [error] }]
    check = () => json(preview({ counts: counts({ toSave: 0, invalid: 1 }), suppliers: [], rows }))
    show()
    const file = await openScreen(side)
    choose()
    const table = await within(file).findByRole('table', { name: az['openingFile.rows'] })
    const said = plain(within(table).getAllByRole('row')[1])

    expect(said).toContain(`${az['nav.section.cash']} > ${az['nav.item.openingMoney']}, «${block}» bölməsi`)
    expect(said).toContain(role)
    // Money paid ahead for goods is no debt: it has a block of its own.
    if (side === 'customer') expect(said).toContain(`ora yox, həmin ekranın «${az['opening.advance.title']}» bölməsinə yazın`)
  })

  it('does not send a supplier file to the block of customers where the company has none', async () => {
    country = 'PL'
    const error = { field: 'amount', code: 'payments.opening_row_negative', message: 'x', typed: '-50' }
    const rows = [{ ...newRow, outcome: 'invalid', amount: '0.00', errors: [error] }]
    check = () => json(preview({ counts: counts({ toSave: 0, invalid: 1 }), suppliers: [], rows }))
    show()
    await waitFor(() => expect(screen.queryByRole('heading', { name: az['opening.debt.title'] })).toBeNull())
    const file = await openScreen('supplier')
    choose()
    const table = await within(file).findByRole('table', { name: az['openingFile.rows'] })
    const said = plain(within(table).getAllByRole('row')[1])

    expect(said).toContain('bu ekranda daxil etmək olmur')
    expect(said).not.toContain(az['opening.debt.title'])
  })

  it.each(['PL', 'AZ'])('does not send a supplier file to a block the role cannot see, in %s (ERPCO-1074)', async (code) => {
    country = code
    session.permissions = ALL.filter((permission) => permission !== 'payments.read')
    const error = { field: 'amount', code: 'payments.opening_row_negative', message: 'x', typed: '-50' }
    const rows = [{ ...newRow, outcome: 'invalid', amount: '0.00', errors: [error] }]
    check = () => json(preview({ counts: counts({ toSave: 0, invalid: 1 }), suppliers: [], rows }))
    show()
    const file = await openScreen('supplier')
    choose()
    const table = await within(file).findByRole('table', { name: az['openingFile.rows'] })
    const said = plain(within(table).getAllByRole('row')[1])

    expect(said).toContain('bu ekranda daxil etmək olmur')
    expect(said).not.toContain(az['opening.debt.title'])
  })

  it.each(['inventory.cost.read', 'payments.out'])(
    'does not send a customer file to the block of suppliers without %s (ERPCO-1109)',
    async (missing) => {
      session.permissions = ALL.filter((permission) => permission !== missing)
      const error = { field: 'amount', code: 'payments.opening_row_negative', message: 'x', typed: '-50' }
      const rows = [{ ...newRow, outcome: 'invalid', amount: '0.00', errors: [error] }]
      check = () => json(preview({ counts: counts({ toSave: 0, invalid: 1 }), rows }))
      show()
      const file = await openScreen('customer')
      choose()
      const table = await within(file).findByRole('table', { name: az['openingFile.rows'] })
      const said = plain(within(table).getAllByRole('row')[1])

      // The page is hidden behind the file, so hidden headings are looked at too.
      expect(screen.queryByRole('heading', { name: az['opening.suppliers'], hidden: true })).toBeNull()
      expect(said).not.toContain(az['opening.suppliers'])
      expect(said).toContain('administratorunuzdan xahiş edin')
      // Money paid ahead for goods is still not a debt to enter.
      expect(said).toContain('mühasibinizdən soruşun')
    },
  )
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

  it('has the button of the file above the list of debts, as for customers (ERPCO-1068)', async () => {
    owed = [{ id: 'd-1', supplierId: 's-1', supplierName: 'Alfa MMC', entryDate: '2026-12-01', amount: '40.00', paid: '0.00', remaining: '40.00', currency: 'AZN', books: 'posted' }]
    show()
    const section = (await screen.findByRole('heading', { name: az['opening.suppliers'] })).closest('section')!
    const saved = await within(section).findByText('Alfa MMC')
    const button = within(section).getByRole('button', { name: az['debtFile.open.supplier'] })

    expect(button.compareDocumentPosition(saved) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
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

/* ERPCO-997: which column is which. */
const columnTable = () => screen.findByRole('table', { name: az['columnMatch.columns'] })
const box = (name: string) => screen.getByRole<HTMLSelectElement>('combobox', { name })
const pick = (name: string, value: string) => fireEvent.change(box(name), { target: { value } })
const checkButton = (rows = 1) =>
  screen.getByRole<HTMLButtonElement>('button', { name: az['columnMatch.check'].replace('{count}', String(rows)) })
const untilMatched = (then: () => Response) => () => (sent.at(-1)!.query.includes('columns=') ? then() : headerRefused())

describe('the columns of a file of old debts', () => {
  it('asks about a balance, leaves out what nobody knows, and sends the choice with the check and the load', async () => {
    check = untilMatched(() => json(preview({ headerRow: 3, totals: [{ row: 5, word: 'Cəmi' }] })))
    show()
    const file = await openScreen()
    choose()
    await columnTable()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(box('Saldo').value).toBe('')
    expect(box('Son satış').value).toBe('-')
    expect(plain(file)).toContain(az['debtFile.match.balance.customer'].replace('{name}', 'Saldo'))
    expect(plain(file)).toContain(az['columnMatch.problem.unchosen'].replace('{column}', 'Saldo'))
    expect(checkButton().disabled).toBe(true)
    expect(off()).toBe(true)

    pick('Saldo', 'amount')
    fireEvent.click(checkButton())
    await within(file).findByRole('table', { name: az['openingFile.rows'] })
    expect(document.querySelector('.left-out')!.textContent).toContain('(5)')
    fireEvent.click(loadButton())
    const dialog = await screen.findByRole('alertdialog')
    // Two rows above the column names, and the total.
    expect(plain(dialog)).toMatch(new RegExp(`${az['import.detail.leftOut']}:? ?3`))
    fireEvent.click(within(dialog).getByRole('button', { name: az['openingFile.load'] }))
    await waitFor(() => expect(sent.at(-1)!.path).toBe(`${CUSTOMERS}/apply`))
    const [checked, loaded] = sent.slice(-2).map(({ query }) => new URLSearchParams(query))
    expect([checked.get('columns'), checked.get('headerRow')]).toEqual(['1:customer,2:amount,3:-', '3'])
    expect(loaded.toString()).toBe(checked.toString())
  })

  it('needs a name or a tax ID, and either will do', async () => {
    check = headerRefused
    show()
    await openScreen()
    choose()
    await columnTable()
    pick('Saldo', 'amount')
    expect(checkButton().disabled).toBe(false)
    pick('Ad', '-')
    expect(screen.getByText(az['debtFile.match.party.customer'])).toBeTruthy()
    expect(checkButton().disabled).toBe(true)
    pick('Ad', 'taxId')
    expect(screen.queryByText(az['debtFile.match.party.customer'])).toBeNull()
    expect(checkButton().disabled).toBe(false)
    // Tax IDs alone will do, and the screen says that no name is chosen (decision 226).
    expect(screen.getByText(az['debtFile.match.noName.customer'])).toBeTruthy()
    pick('Ad', 'customer')
    expect(screen.queryByText(az['debtFile.match.noName.customer'])).toBeNull()
  })

  it('opens the columns of a checked file, and loads nothing until they are checked again', async () => {
    look = () =>
      looked('supplier', {
        columns: [
          { column: 1, header: 'Ad', samples: [], field: 'supplier', elsewhere: [] },
          { column: 2, header: 'Borc', samples: [], field: 'amount', elsewhere: [] },
          { column: 3, header: 'Nömrə', samples: [], field: null, problem: 'not_kept', elsewhere: [] },
        ],
      })
    show()
    const file = await openScreen('supplier')
    choose()
    await waitFor(() => expect(off()).toBe(false))
    fireEvent.click(screen.getByRole('button', { name: az['columnMatch.change'] }))
    await columnTable()
    expect(off()).toBe(true)
    expect(screen.queryByRole('table', { name: az['openingFile.rows'] })).toBeNull()
    expect(box('Nömrə').value).toBe('-')
    expect(plain(file)).toContain(az['debtFile.match.notKept'])
    fireEvent.click(checkButton())
    await waitFor(() => expect(off()).toBe(false))
    expect(new URLSearchParams(sent.at(-1)!.query).get('columns')).toBe('1:supplier,2:amount,3:-')
  })
})

describe('a load again with other columns', () => {
  it('is another load, under its own key', async () => {
    apply = () => json({ title: 'x', status: 500, code: 'metadata.import_stopped' }, 500)
    show()
    const file = await openScreen()
    choose()
    await load()
    await waitFor(() => expect(plain(file)).toContain('Borcların yazılıb-yazılmadığı məlum deyil.'))
    fireEvent.click(screen.getByRole('button', { name: az['columnMatch.change'] }))
    await columnTable()
    pick('Saldo', 'amount')
    fireEvent.click(checkButton())
    await waitFor(() => expect(off()).toBe(false))
    await load()
    const loads = () => sent.filter(({ path }) => path.endsWith('/apply'))
    await waitFor(() => expect(loads()).toHaveLength(2))
    expect(loads()[1].query).toContain('columns=')
    expect(loads()[1].key).not.toBe(loads()[0].key)
  })
})

describe('customers and suppliers of the file the program does not have (ERPCO-998)', () => {
  const unknown = (row: number, name: string, code: string) => ({ ...newRow, row, outcome: 'invalid', name, customerName: null, filled: false, errors: [{ code, message: 'x', typed: name }] })
  const missing = (code: string) => () =>
    json(preview({ counts: counts({ rows: 3, toSave: 0, invalid: 3 }), rows: [unknown(2, 'İnci', code), unknown(3, 'inci', code), unknown(4, 'Araz', code)] }))

  const records: { query: string; body: string }[] = []

  beforeEach(() => {
    records.length = 0
    const rest = globalThis.fetch
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const { pathname } = new URL(String(input), window.location.origin)
        if (pathname.startsWith('/api/metadata/entities/')) return json({ name: pathname.split('/').pop(), label: {}, fields: [] })
        if (pathname.startsWith('/api/metadata/records/')) {
          records.push({ query: new URL(String(input), window.location.origin).searchParams.toString(), body: new TextDecoder().decode(init?.body as ArrayBuffer) })
          const applied = String(input).includes('apply=true')
          const outcome = applied ? 'created' : 'new'
          return json({ applied, counts: { [outcome]: 1, total: 1 }, rows: [{ number: 2, outcome, name: 'İnci', errors: [] }] })
        }
        return rest(input, init)
      }),
    )
  })

  it.each([
    ['supplier', 'payments.supplier_not_found', SUPPLIERS, 'Faylda olan 2 təchizatçı proqramda yoxdur.'],
    ['customer', 'payments.customer_not_found', CUSTOMERS, 'Faylda olan 2 müştəri proqramda yoxdur.'],
  ] as const)('counts each %s once, loads them over the page and checks the debts again', async (side, code, path, line) => {
    session.permissions = [...ALL, 'parties.write']
    check = missing(code)
    show()
    const file = await openScreen(side)
    choose()
    expect(await within(file).findByText(line, { exact: false })).toBeTruthy()
    const link = within(file).getByRole('button', { name: az[`debtFile.loadParties.${side}`] })
    check = () => json(preview())
    fireEvent.click(link)
    const dialog = await screen.findByRole('dialog', { name: az[`import.title.${side}`] })
    fireEvent.click(await within(dialog).findByRole('button', { name: 'Yüklə (1)' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))
    expect(sent).toHaveLength(1)
    fireEvent.click(await screen.findByRole('button', { name: az['debtFile.backToDebts'] }))
    // The debt file itself is read, without being chosen again, and its rows of one party are one card (decision 226).
    expect(records).toEqual([
      { query: 'repeats=true', body: CSV },
      { query: 'apply=true&repeats=true', body: CSV },
    ])

    await waitFor(() => expect(sent.map((each) => [each.path, each.body])).toEqual([[path, CSV], [path, CSV]]))
    await waitFor(() => expect(screen.queryByText(line, { exact: false })).toBeNull())
    expect(off()).toBe(false)
  })

  it('names the count and offers no load to who may not add them', async () => {
    check = missing('payments.supplier_not_found')
    show()
    const file = await openScreen('supplier')
    choose()
    expect(await within(file).findByText('Faylda olan 2 təchizatçı proqramda yoxdur.', { exact: false })).toBeTruthy()
    expect(within(file).queryByRole('button', { name: az['debtFile.loadParties.supplier'] })).toBeNull()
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
