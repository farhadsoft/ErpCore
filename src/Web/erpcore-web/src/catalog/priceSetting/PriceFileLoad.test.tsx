import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { saveBlob } from '../../download'
import { formatQuantity } from '../../i18n/format'
import { presetOf } from '../../i18n/presets'
import az from '../../locales/az.json'
import { resetUnsavedChanges } from '../../unsaved'
import { PriceSetting } from './PriceSetting'
import { InWindows } from '../../documents/testingWindows'

// A query by role walks the whole accessibility tree, which takes several times as long on a machine busy with other work.
vi.setConfig({ testTimeout: 20_000 })

const ALL = ['catalog.read', 'catalog.write', 'reporting.export']
const permissions = { current: ALL }

vi.mock('../../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-1', permissions: permissions.current } }),
}))
vi.mock('../../download', async (original) => ({ ...(await original<typeof import('../../download')>()), saveBlob: vi.fn() }))
vi.mock('../../documents/ReferenceSelect', async () => await import('../../documents/testingSelect'))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const DRAFT = {
  id: 'd-9',
  number: null,
  documentDate: '2026-12-25',
  status: 'draft',
  comment: null,
  zeroPricesOff: true,
  createdBy: 'u-1',
  version: 1,
  lists: [{ priceListId: 'retail', name: 'Satış', position: 0 }],
  lines: [{ productId: 'p-1', code: 'p-1', name: 'Süd 1 L', unitCode: 'PCS', cells: [{ priceListId: 'retail', newUnitPrice: '12' }] }],
}

const problem = (status: number, code: string, extra: object = {}) =>
  json({ status, code, title: 'Refused', detail: 'The server sentence.', ...extra }, status)

/** The routes of the list and of the draft it opens; `load` answers the file. */
function stubServer(
  load: () => Response | Promise<Response>,
  file = () => new Response('xlsx'),
  vatPayer = true,
  look: () => Response = () => json({}, 404),
  parts: () => Response = () => json({}, 404),
) {
  const sent: { method: string; path: string; query: string; type: string | null }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      sent.push({ method, path: url.pathname, query: url.search, type: new Headers(init?.headers).get('Content-Type') })
      if (url.pathname === '/api/catalog/price-setting/import/columns') return look()
      if (url.pathname === '/api/catalog/price-setting/import') return await load()
      if (url.pathname === '/api/catalog/price-setting/file') return file()
      if (url.pathname === '/api/catalog/price-setting/file/parts') return parts()
      if (url.pathname === '/api/sales/vat-status') return json({ isVatPayer: vatPayer })
      if (url.pathname === '/api/catalog/vat-rates')
        return json([{ code: 'AZ18', label: 'ƏDV 18%', percent: 18, isDefault: true, isEnabled: true, validFrom: '2001-01-01', validTo: null }])
      if (url.pathname === '/api/identity/company/calendar') return json({ today: '2026-12-25' })
      if (url.pathname === '/api/identity/members') return json([{ userId: 'u-1', email: 'a@example.com' }])
      if (url.pathname === '/api/catalog/price-lists') return json([{ id: 'retail', name: 'Satış', isDefault: true, currency: 'AZN' }])
      if (url.pathname === '/api/catalog/price-settings') return json({ allowPastDates: false })
      if (url.pathname === '/api/catalog/price-setting/current-prices') return json({ products: [] })
      if (url.pathname === '/api/catalog/price-setting/documents') return json([])
      if (url.pathname === '/api/catalog/price-setting/documents/d-9') return json(DRAFT)
      return json({}, 404)
    }),
  )
  return sent
}

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows>
        <PriceSetting />
      </InWindows>
    </IntlProvider>,
  )
}

const openDialog = async () => {
  fireEvent.click(await screen.findByRole('button', { name: az['openingFile.button'] }))
  return await screen.findByRole('dialog')
}

async function loadFile(name = 'prices.csv') {
  const dialog = await openDialog()
  const input = within(dialog).getByLabelText(az['import.choose'], { selector: 'input' })
  fireEvent.change(input, { target: { files: [new File(['Kod,Satış\np-1,12\n'], name)] } })
  const load = within(dialog).getByRole<HTMLButtonElement>('button', { name: az['import.load'] })
  await waitFor(() => expect(load.disabled).toBe(false))
  fireEvent.click(load)
  return dialog
}

const listReads = (sent: { method: string; path: string }[]) =>
  sent.filter((s) => s.method === 'GET' && s.path === '/api/catalog/price-setting/documents').length

afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  vi.unstubAllGlobals()
  permissions.current = ALL
})

describe('price file', () => {
  it('gives the file to fill in as the template, from the load window', async () => {
    const sent = stubServer(() => json({}, 404))
    show()
    const dialog = await openDialog()
    fireEvent.click(within(dialog).getByRole('button', { name: az['import.template'] }))

    await waitFor(() => expect(saveBlob).toHaveBeenCalledWith(expect.anything(), 'prices.xlsx'))
    expect(sent.map((s) => s.path)).toContain('/api/catalog/price-setting/file')
  })

  it('offers the template in parts where the catalogue is too large for one document (ERPCO-1118)', async () => {
    const sent = stubServer(
      () => json({}, 404),
      undefined,
      false,
      undefined,
      () => json({ products: 6000, rowsPerFile: 5000, files: 2 }),
    )
    show()
    const dialog = await openDialog()
    const part = (number: string) => az['priceSetting.file.part'].replace('{part}', number).replace('{files}', '2')

    fireEvent.click(await within(dialog).findByRole('button', { name: part('2') }))

    await waitFor(() =>
      expect(sent.find((request) => request.path === '/api/catalog/price-setting/file')?.query).toBe('?format=xlsx&part=2'),
    )
    expect(within(dialog).getByRole('button', { name: part('1') })).toBeTruthy()
    expect(within(dialog).queryByRole('button', { name: az['import.template'] })).toBeNull()
    expect(dialog.textContent).toContain(
      az['priceSetting.file.parts']
        .replace('{count}', formatQuantity('6000', presetOf('az')))
        .replace('{rows}', formatQuantity('5000', presetOf('az')))
        .replace('{files}', '2'),
    )
  })

  it('says in the app language that the part is gone, and counts the parts again (ERPCO-1118)', async () => {
    const sent = stubServer(
      () => json({}, 404),
      () => problem(400, 'catalog.price_file.part'),
      undefined,
      undefined,
      () => json({ products: 6000, rowsPerFile: 5000, files: 2 }),
    )
    show()
    const dialog = await openDialog()
    const second = az['priceSetting.file.part'].replace('{part}', '2').replace('{files}', '2')

    fireEvent.click(await within(dialog).findByRole('button', { name: second }))

    expect((await within(dialog).findByRole('alert')).textContent).toBe(az['priceSetting.file.refusal.part'])
    await waitFor(() => expect(sent.filter((request) => request.path === '/api/catalog/price-setting/file/parts')).toHaveLength(2))
  })

  it.each([
    [503, 'app.report_busy', 'refusal.app.report_busy'],
    [413, 'reporting.export_too_large', 'export.tooLarge'],
  ] as const)('words a template refused with %i in the app language', async (status, code, key) => {
    stubServer(
      () => json({}, 404),
      () => problem(status, code),
    )
    show()
    const dialog = await openDialog()
    fireEvent.click(within(dialog).getByRole('button', { name: az['import.template'] }))

    expect((await within(dialog).findByRole('alert')).textContent).toBe(az[key])
  })

  it('tells a VAT payer that the file takes prices without VAT, with the price with VAT beside it', async () => {
    stubServer(() => json(DRAFT))
    show()
    const dialog = await openDialog()

    const example = az['priceSetting.file.vatExample'].replace('{rate}', '18%').replace('{gross}', '118')
    await waitFor(() => expect(dialog.textContent).toContain(`${az['priceSetting.file.vat']} ${example}`))
  })

  it('says nothing of VAT to a company that does not pay it', async () => {
    const sent = stubServer(() => json(DRAFT), undefined, false)
    show()
    const dialog = await openDialog()
    await waitFor(() => expect(sent.some((call) => call.path === '/api/sales/vat-status')).toBe(true))
    // The answer is read after the request is seen.
    await new Promise((resolve) => setTimeout(resolve, 0))

    expect(dialog.textContent).not.toContain(az['priceSetting.file.vat'])
  })

  it('offers no template to somebody who may not take files out', async () => {
    permissions.current = ['catalog.read', 'catalog.write']
    stubServer(() => json({}, 404))
    show()
    const dialog = await openDialog()

    expect(within(dialog).queryByRole('button', { name: az['import.template'] })).toBeNull()
  })

  it('opens the draft the load made', async () => {
    const sent = stubServer(() => json({ id: 'd-9', products: 1, prices: 1 }, 201))
    show()
    await loadFile()

    await screen.findByRole('heading', { name: az['priceSetting.title.draft'] })
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(sent.filter((s) => s.method === 'POST')).toEqual([
      { method: 'POST', path: '/api/catalog/price-setting/import', query: '', type: 'text/csv' },
    ])
  })

  it('lists the bad rows of a refused file and opens nothing', async () => {
    stubServer(() =>
      problem(422, 'metadata.import_rows_invalid', {
        counts: { total: 200, invalid: 150 },
        rows: [
          { row: 2, errors: [{ column: 2, code: 'catalog.price_file.price_ambiguous', message: 'x', typed: '1.200', meant: ['1200', '1.2'] }] },
          { row: 3, errors: [{ code: 'metadata.import_duplicate_row', message: 'x', rows: [3, 7] }] },
          { row: 4, errors: [{ code: 'catalog.price_file.product_unknown', message: 'x', typed: '1', meant: ['00001'] }] },
          { row: 6, errors: [{ code: 'metadata.import_code_two_ways', message: 'x', typed: '101', meant: ['00101'] }] },
          { row: 5, errors: [{ code: 'catalog.price_file.new_one', message: 'A new fault.' }] },
        ],
      }),
    )
    show()
    const dialog = await loadFile()

    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(az['priceSetting.file.rowsRefused'].replace('{invalid}', '150'))
    expect(alert.textContent).toContain(az['priceSetting.file.rowsShown'].replace('{shown}', '5'))
    const [, first, second, zeros, twoWays, third] = within(dialog).getAllByRole('row')
    // What to write is in the sentence, with the company's decimal mark, and is not offered as a code (decision 217).
    const write = az['priceSetting.file.row.priceAmbiguous'].replace('{whole}', '1200').replace('{fraction}', '1,2')
    expect(first.textContent).toContain(`${write} ${az['import.row.typed'].replace('{value}', '1.200')}`)
    expect(first.textContent).not.toContain(az['import.row.lostZeros'].split('{codes}')[0])
    expect(first.textContent).toContain(az['import.columnNumber'].replace('{number}', '2'))
    expect(second.textContent).toContain(az['priceSetting.file.row.duplicate'].replace('{rows}', '7'))
    expect(zeros.textContent).toContain(
      `${az['priceSetting.file.row.productUnknown']} ${az['import.row.typed'].replace('{value}', '1')} ${az['import.row.lostZeros'].replace('{codes}', '00001')}`,
    )
    expect(twoWays.textContent).toContain(
      `${az['import.row.codeTwoWays']} ${az['import.row.typed'].replace('{value}', '101')} ${az['import.row.lostZeros'].replace('{codes}', '101, 00101')}`,
    )
    expect(third.textContent).toContain('A new fault. (catalog.price_file.new_one)')
    expect(screen.queryByRole('heading', { name: az['priceSetting.title.draft'] })).toBeNull()
  })

  it('names a bad row by its product and the column by its header (ERPCO-1120)', async () => {
    stubServer(() =>
      problem(422, 'metadata.import_rows_invalid', {
        counts: { total: 1, invalid: 1 },
        rows: [
          {
            row: 2,
            productCode: 'M-7',
            productName: 'Süd 1 L',
            errors: [{ column: 3, header: 'Satış', code: 'catalog.price_file.price_invalid', message: 'x', typed: 'abc' }],
          },
        ],
      }),
    )
    show()
    const dialog = await loadFile()

    await within(dialog).findByRole('alert')
    const [, row] = within(dialog).getAllByRole('row')
    expect(row.textContent).toContain('M-7 · Süd 1 L')
    expect(row.textContent).toContain(`Satış: ${az['priceSetting.file.row.priceInvalid']}`)
    expect(row.textContent).not.toContain(az['import.columnNumber'].replace('{number}', '3'))
  })

  /* ERPCO-1102: a file over the document's limits says how large it is and how to split it. */
  const SIZE = { rows: 5000, lists: 10, prices: 50000, maxPrices: 20000, maxLists: 20, rowsPerFile: 2000, listsPerFile: 4 }

  /** The sentence with its numbers in the company's format. */
  const said = (key: keyof typeof az, values: Record<string, string>) =>
    Object.entries(values).reduce((text, [name, value]) => text.replace(`{${name}}`, value), az[key])

  const grouped = (value: number) => formatQuantity(String(value), presetOf('az'))

  const sizeLine = () =>
    said('priceSetting.file.size', {
      prices: grouped(50000),
      rows: grouped(5000),
      lists: '10',
      maxPrices: grouped(20000),
      maxLists: '20',
    })

  it('says how large a file is that is over a document, and both ways to split it', async () => {
    stubServer(() => problem(422, 'catalog.price_file.too_large', { size: SIZE }))
    show()
    const dialog = await loadFile()

    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(sizeLine())
    expect(alert.textContent).toContain(said('priceSetting.file.split', { rows: grouped(2000), lists: '4' }))
  })

  it('offers only fewer columns where fewer rows would not help', async () => {
    stubServer(() =>
      problem(422, 'catalog.price_file.too_large', {
        size: { rows: 1, lists: 21, prices: 21, maxPrices: 20000, maxLists: 20, listsPerFile: 20 },
      }),
    )
    show()
    const dialog = await loadFile()

    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(said('priceSetting.file.splitColumns', { lists: '20' }))
    expect(alert.textContent).not.toContain(az['priceSetting.file.split'].split('{rows}')[0])
  })

  it('says the size together with the bad rows', async () => {
    stubServer(() =>
      problem(422, 'metadata.import_rows_invalid', {
        counts: { total: 5000, invalid: 1 },
        rows: [{ row: 2, errors: [{ code: 'catalog.price_file.product_unknown', message: 'x' }] }],
        size: SIZE,
      }),
    )
    show()
    const dialog = await loadFile()

    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(said('priceSetting.file.rowsRefused', { invalid: '1' }))
    expect(alert.textContent).toContain(sizeLine())
  })

  it('names the column of a header the server refuses', async () => {
    stubServer(() =>
      problem(400, 'metadata.import_header_invalid', {
        columns: [{ column: 2, header: 'Endirim', field: null, problem: 'unknown' }],
      }),
    )
    show()
    const dialog = await loadFile()

    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(az['priceSetting.file.header.unknown'].replace('{name}', 'Endirim'))
  })

  it('says the draft may have been made when no answer comes, and does not load twice', async () => {
    const sent = stubServer(() => {
      throw new TypeError('Failed to fetch')
    })
    show()
    const dialog = await loadFile()

    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(az['priceSetting.file.unknown'])
    expect(within(dialog).getByRole<HTMLButtonElement>('button', { name: az['import.load'] }).disabled).toBe(true)

    // Choosing a file again does not take the doubt away: the draft may still be there.
    expect(within(dialog).getByRole<HTMLButtonElement>('button', { name: az['import.choose'] }).disabled).toBe(true)
    fireEvent.change(within(dialog).getByLabelText(az['import.choose'], { selector: 'input' }), {
      target: { files: [new File(['Kod,Satış\np-1,13\n'], 'again.csv')] },
    })
    // The choosing reads the file first, which takes a turn of the loop.
    await new Promise((resolve) => setTimeout(resolve, 50))
    const load = within(dialog).getByRole<HTMLButtonElement>('button', { name: az['import.load'] })
    expect(load.disabled).toBe(true)
    fireEvent.click(load)
    expect(within(dialog).getByRole('alert').textContent).toContain(az['priceSetting.file.unknown'])
    expect(sent.filter((s) => s.method === 'POST')).toHaveLength(1)

    // Closing reads the list again, so a draft that was made shows.
    const before = listReads(sent)
    // The last of the two: the title's cross has the same name.
    fireEvent.click(within(dialog).getAllByRole('button', { name: az['form.close'] }).at(-1)!)
    await waitFor(() => expect(listReads(sent)).toBe(before + 1))
  })

  it('offers the download and the load only to who may', async () => {
    stubServer(() => json({}, 500))
    show()
    await screen.findByRole('button', { name: az['openingFile.button'] })
    const group = screen.getByRole('group', { name: az['priceSetting.file.download'] })
    expect(within(group).getAllByRole('link').map((link) => link.getAttribute('href'))).toEqual([
      '/api/catalog/price-setting/file?format=csv',
      '/api/catalog/price-setting/file?format=xlsx',
    ])
    cleanup()

    permissions.current = ['catalog.read']
    show()
    await screen.findByRole('button', { name: new RegExp(`^${az['journal.action.create']}`) })
    expect(screen.queryByRole('button', { name: az['openingFile.button'] })).toBeNull()
    expect(screen.queryByRole('group', { name: az['priceSetting.file.download'] })).toBeNull()
  })
})

/* ERPCO-960: which column of the file is which field. */
describe('matching the columns of a price file', () => {
  const column = (number: number, header: string, more: object = {}) => ({
    column: number,
    header,
    samples: ['1'],
    elsewhere: [],
    ...more,
  })
  const columns = json({
    rows: 1,
    headerRow: 1,
    firstRows: [{ row: 1, cells: ['Artikul', 'Qiymət'] }],
    totals: [],
    columns: [column(1, 'Artikul', { field: 'Kod' }), column(2, 'Qiymət', { problem: 'unknown' })],
    fields: [
      { name: 'Kod', label: 'Kod', needed: false },
      { name: 'retail', label: 'Satış', needed: false },
    ],
    words: [],
    wordCount: 0,
  })

  it('asks about headers it does not know and loads with the answer, once a price column is chosen', async () => {
    let asked = 0
    const sent = stubServer(
      () =>
        asked++ === 0
          ? problem(400, 'metadata.import_header_invalid', { columns: [{ column: 2, header: 'Qiymət', problem: 'unknown' }] })
          : json({ id: 'd-9' }),
      undefined,
      true,
      () => columns.clone(),
    )
    show()
    const dialog = await loadFile()

    await within(dialog).findByRole('table', { name: az['columnMatch.columns'] })
    const load = within(dialog).getByRole<HTMLButtonElement>('button', { name: az['import.load'] })
    expect(within(dialog).getByText(az['columnMatch.problem.noPrice'])).toBeTruthy()
    expect(load.disabled).toBe(true)

    fireEvent.change(within(dialog).getByRole('combobox', { name: 'Qiymət' }), { target: { value: 'retail' } })
    expect(within(dialog).queryByText(az['columnMatch.problem.noPrice'])).toBeNull()
    fireEvent.click(load)

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    const loads = sent.filter((s) => s.method === 'POST' && s.path === '/api/catalog/price-setting/import')
    expect(loads.map((s) => new URLSearchParams(s.query).get('columns'))).toEqual([null, '1:Kod,2:retail'])
  })

  /* ERPCO-995: prices are loaded without a check, so what was left out is said once the draft is made. */
  it('says which rows were left out before it opens the draft', async () => {
    const sent = stubServer(() => json({ id: 'd-9', headerRow: 3, totals: [{ row: 9, word: 'Cəmi' }] }))
    show()
    const dialog = await loadFile()

    // While the file loads, the busy line is a status too.
    await within(dialog).findByText(az['priceSetting.file.made'])
    const said = within(dialog).getByRole('status')
    expect(said.textContent).toContain('(1–2)')
    expect(said.textContent).toContain('(9)')
    expect(sent.some((s) => s.path.endsWith('/documents/d-9'))).toBe(false)
    fireEvent.click(within(dialog).getByRole('button', { name: az['priceSetting.file.open'] }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    await waitFor(() => expect(sent.some((s) => s.path.endsWith('/documents/d-9'))).toBe(true))
  })

  /* ERPCO-996: prices are loaded without a check, so columns read from memory are said, and can be changed before the load. */
  it('says that the columns were read as before, before it opens the draft', async () => {
    stubServer(() => json({ id: 'd-9', headerRow: 1, totals: [], remembered: true }))
    show()
    const dialog = await loadFile()

    // While the file loads, the busy line is a status too.
    await within(dialog).findByText(az['priceSetting.file.made'])
    expect(within(dialog).getByRole('status').textContent).toContain(az['columnMatch.remembered'])
  })

  it('opens the columns before the load, so that a remembered choice can be changed', async () => {
    const sent = stubServer(() => json({ id: 'd-9' }), undefined, true, () => columns.clone())
    show()
    const dialog = await openDialog()
    const input = within(dialog).getByLabelText(az['import.choose'], { selector: 'input' })
    expect(within(dialog).queryByRole('button', { name: az['columnMatch.change'] })).toBeNull()
    fireEvent.change(input, { target: { files: [new File(['Kod,Satış\np-1,12\n'], 'prices.csv')] } })

    fireEvent.click(await within(dialog).findByRole('button', { name: az['columnMatch.change'] }))
    await within(dialog).findByRole('table', { name: az['columnMatch.columns'] })
    expect(sent.some((s) => s.method === 'POST' && s.path === '/api/catalog/price-setting/import')).toBe(false)
  })
})
