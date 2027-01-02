import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { blankLine, type Draft } from './draft'
import { InvoiceForm } from './InvoiceForm'
import { leftNow, stillRefused, stockOf, type Refused } from './refusedAt'
import { json, line, stored, stubApi, wrap } from './testing'

/* A sale refused for stock says under each short line what is left, with what to do about it there (ERPCO-966). */

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./pdfEngine', () => ({ drawPdf: async () => undefined }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L', 'p-2': 'Yağ' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: null, unit: null }, 'p-2': { name: 'Yağ', code: null, unit: null } }),
}))

function screenIs(phone: boolean) {
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: query === 'screen and (max-width: 600px)' && phone,
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
  }))
}

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const butter = { ...line, id: 'l-2', lineNo: 2, productId: 'p-2', productName: 'Yağ', quantity: '3' }
const milkShort = { productId: 'p-1', productCode: 'P-1', productName: 'Süd 1 L', available: '0', requested: '2', line: 0 }
const butterShort = { productId: 'p-2', productCode: 'P-2', productName: 'Yağ', available: '1', requested: '3', line: 1 }

/** The server's refusal of the named short lines, as the check before posting answers it. */
const refusal = (...short: (typeof milkShort)[]) => {
  const { line: at, ...first } = short[0]
  return json(409, {
    title: 'Refused',
    code: 'inventory.insufficient_stock',
    errors: Object.fromEntries((short.length > 1 ? short.map((one) => one.line) : [at]).map((n) => [`/lines/${n}/quantity`, ['Refused']])),
    ...(short.length > 1 ? { shortages: short } : {}),
    ...first,
  })
}

async function refused(short: (typeof milkShort)[], phone = true) {
  screenIs(phone)
  stubApi({
    'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [line, butter] })),
    'POST /api/sales/invoices/i-1/stock-check': () => refusal(...short),
  })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('heading', { level: 2, name: /Qaimə/ })
  fireEvent.click(screen.getAllByRole('button', { name: /^Təsdiqlə/ })[0])
  await saidShort()
}

/** The refusal is said under its lines, with no window over them (ERPCO-993). */
async function saidShort() {
  await waitFor(() => expect(document.querySelector('.line-short')).not.toBeNull())
  expect(screen.queryByRole('alertdialog')).toBeNull()
}

const focusedText = () => document.activeElement?.textContent

const rows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('.document-lines tbody tr'))
const said = () => rows().map((row) => row.querySelector('.line-short p')?.textContent ?? null)
const actions = (row: number) =>
  Array.from(rows()[row].querySelectorAll('.line-short button')).map((button) => button.textContent)

const next = () => rows().map((row) => row.querySelector('.line-short p + p')?.textContent ?? null)

describe('a sale refused for stock (ERPCO-966)', () => {
  it('says once, under the first short line, what to do (ERPCO-993)', async () => {
    await refused([milkShort, butterShort])

    expect(next()).toEqual([az['form.availability.next'], null])
  })

  it('does not offer to lower the quantity when nothing is left (ERPCO-993)', async () => {
    await refused([milkShort])

    expect(next()).toEqual([az['form.availability.next.none'], null])
  })

  it('says under every short line what is left, and keeps each line one row', async () => {
    await refused([milkShort, butterShort])

    expect(said()).toEqual([
      expect.stringMatching(/^Anbarda qalmayıb\. Mövcud: 0( \S+)?\.$/),
      expect.stringMatching(/^Anbarda 1( \S+)? qalıb, tələb olunan: 3( \S+)?\.$/),
    ])
    expect(actions(0)).toEqual(['Sətri sil'])
    expect(actions(1)).toEqual(['Miqdarı 1 et', 'Sətri sil'])
    expect(rows().map((row) => row.hasAttribute('data-folded'))).toEqual([true, true])
    expect(rows().map((row) => row.getAttribute('data-refused'))).toEqual(['quantity', 'quantity'])
  })

  it('takes what is left on a press: that line’s words and mark go, the other’s stay', async () => {
    await refused([milkShort, butterShort])

    fireEvent.click(screen.getByRole('button', { name: 'Miqdarı 1 et' }))

    expect(said()).toEqual([expect.stringContaining('Anbarda qalmayıb'), null])
    expect(rows()[1].hasAttribute('data-refused')).toBe(false)
    expect(rows()[1].querySelector('.line-fold-sum')!.textContent).toMatch(/^1 /)
  })

  it('does not offer the same stock twice to two lines of one product (GH #1776)', async () => {
    const more = { ...butter, id: 'l-3', lineNo: 3, quantity: '4' }
    screenIs(false)
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [line, butter, more] })),
      'POST /api/sales/invoices/i-1/stock-check': () =>
        refusal({ ...butterShort, available: '2' }, { ...butterShort, available: '2', requested: '4', line: 2 }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { level: 2, name: /Qaimə/ })
    fireEvent.click(screen.getAllByRole('button', { name: /^Təsdiqlə/ })[0])
    await saidShort()
    expect(actions(2)).toEqual(['Miqdarı 2 et', 'Sətri sil'])

    fireEvent.click(within(rows()[1]).getByRole('button', { name: 'Miqdarı 2 et' }))

    expect(said()).toEqual([null, null, expect.stringMatching(/^Anbarda qalmayıb\. Mövcud: 0( \S+)?\.$/)])
    expect(actions(2)).toEqual(['Sətri sil'])

    // The first line is typed lower: the other says what that leaves.
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 2' }), { target: { value: '0,5' } })

    expect(said()[2]).toMatch(/^Anbarda 1,5( \S+)? qalıb, tələb olunan: 4( \S+)?\.$/)
    expect(actions(2)).toEqual(['Miqdarı 1,5 et', 'Sətri sil'])

    fireEvent.click(within(rows()[2]).getByRole('button', { name: 'Miqdarı 1,5 et' }))
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 3' }).value).toBe('1,5')
  })

  /** Stock 5 for three lines of one product: 6 (short), 3 (fits) and 4 (short, 2 left), as the server answers it. */
  async function threeOfOne() {
    const of = (lineNo: number, quantity: string) => ({ ...butter, id: `l-${lineNo}`, lineNo, quantity })
    screenIs(false)
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [of(1, '6'), of(2, '3'), of(3, '4')] })),
      'POST /api/sales/invoices/i-1/stock-check': () =>
        refusal({ ...butterShort, available: '5', requested: '6', line: 0 }, { ...butterShort, available: '2', requested: '4', line: 2 }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { level: 2, name: /Qaimə/ })
    fireEvent.click(screen.getAllByRole('button', { name: /^Təsdiqlə/ })[0])
    await saidShort()
  }

  it('offers nothing that a line between two short ones takes, once the first is lowered (GH #1795)', async () => {
    await threeOfOne()
    expect(actions(2)).toEqual(['Miqdarı 2 et', 'Sətri sil'])

    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '5' } })

    expect(said()).toEqual([null, null, expect.stringMatching(/^Anbarda qalmayıb\. Mövcud: 0( \S+)?\.$/)])
    expect(actions(2)).toEqual(['Sətri sil'])
  })

  it('does not offer what a later line that was never short takes (GH #1795)', async () => {
    await threeOfOne()

    expect(said()[0]).toMatch(/^Anbarda 2( \S+)? qalıb, tələb olunan: 6( \S+)?\.$/)
    expect(actions(0)).toEqual(['Miqdarı 2 et', 'Sətri sil'])

    fireEvent.click(within(rows()[0]).getByRole('button', { name: 'Miqdarı 2 et' }))
    expect(actions(2)).toEqual(['Sətri sil'])
  })

  it('never offers more than was asked when a line that fitted is lowered (GH #1795)', async () => {
    await threeOfOne()

    // 4 are left for the third line, which asks for 4: it is short no more, and the first finds nothing.
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 2' }), { target: { value: '1' } })

    expect(said()).toEqual([expect.stringMatching(/^Anbarda qalmayıb\./), null, null])
    expect(actions(0)).toEqual(['Sətri sil'])
  })

  it('does not advise a smaller quantity when a later line takes all there is (GH #1795)', async () => {
    screenIs(false)
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [{ ...butter, id: 'l-1', lineNo: 1, quantity: '5' }, butter] })),
      'POST /api/sales/invoices/i-1/stock-check': () => refusal({ ...butterShort, available: '3', requested: '5', line: 0 }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { level: 2, name: /Qaimə/ })
    fireEvent.click(screen.getAllByRole('button', { name: /^Təsdiqlə/ })[0])
    await saidShort()

    expect(actions(0)).toEqual(['Sətri sil'])
    expect(next()).toEqual([az['form.availability.next.none'], null])
  })

  it('writes a large figure into the box as a plain number', async () => {
    await refused([{ ...butterShort, available: '1000.5', requested: '5000' }], false)

    fireEvent.click(screen.getByRole('button', { name: /^Miqdarı 1.000/ }))

    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 2' }).value.replace(/[^0-9]/g, '')).toBe('10005')
    fireEvent.focus(screen.getByRole('textbox', { name: 'Miqdar 2' }))
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 2' }).value).toBe('1000.5')
  })

  it('removes the line on a press, and offers to put it back', async () => {
    await refused([milkShort, butterShort])

    fireEvent.click(within(rows()[0].querySelector<HTMLElement>('.line-short')!).getByRole('button', { name: 'Sətri sil' }))

    expect(rows()).toHaveLength(1)
    expect(screen.getByText('Silindi: Süd 1 L')).toBeTruthy()
    expect(said()).toEqual([expect.stringContaining('tələb olunan')])
  })

  it('opens a refused line that Undo puts back, since its mark is gone', async () => {
    await refused([milkShort, butterShort])

    fireEvent.click(within(rows()[0].querySelector<HTMLElement>('.line-short')!).getByRole('button', { name: 'Sətri sil' }))
    fireEvent.click(screen.getByRole('button', { name: 'Geri qaytar' }))

    expect(rows().map((row) => row.hasAttribute('data-folded'))).toEqual([false, true])
  })

  it('drops the words when the quantity is typed anew', async () => {
    await refused([butterShort])

    fireEvent.click(screen.getByRole('button', { name: /^Yağ/, expanded: false }))
    expect(said()).toEqual([null, expect.stringContaining('Anbarda 1')])
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 2' }), { target: { value: '1' } })

    expect(said()).toEqual([null, null])
  })

  it('offers only removing the line when nothing is left', async () => {
    await refused([milkShort])

    expect(said()).toEqual([expect.stringContaining('Anbarda qalmayıb'), null])
    expect(actions(0)).toEqual(['Sətri sil'])
    expect(rows().map((row) => row.hasAttribute('data-folded'))).toEqual([true, true])
  })

  it('goes to the short line’s first button, with no window to close first (ERPCO-993)', async () => {
    await refused([butterShort])

    await waitFor(() => expect(focusedText()).toBe('Miqdarı 1 et'))
  })

  it('goes to the first short line of the table, whatever order the server lists them in (ERPCO-993)', async () => {
    await refused([butterShort, milkShort], false)

    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Miqdar 1' })))
  })

  it('says under the line the goods in another condition, which no window says any more (ERPCO-993)', async () => {
    await refused([{ ...butterShort, stateId: '', stateName: 'New', otherStates: [{ stateId: 's-2', stateName: 'İşlənmiş', quantity: '4' }] } as typeof butterShort])

    expect(said()[1]).toMatch(/Başqa vəziyyətlərdə anbarda var: İşlənmiş 4( \S+)?\.$/)
  })

  it('advises another series under a short series line (ERPCO-993)', async () => {
    await refused([{ ...butterShort, characteristicId: 's-1', characteristic: 'L-1' } as typeof butterShort])

    expect(said()[1]).toContain('başqa seriyadan ayrı sətirlə yazın')
  })

  it('says it as the sale stands, before anything is pressed, and drops it when there is enough (ERPCO-993)', async () => {
    screenIs(false)
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [line, butter] })),
      'POST /api/sales/invoices/stock-check': () => {
        const sent = api.sent('POST', '/api/sales/invoices/stock-check').at(-1)!.body as { lines: { quantity: string }[] }
        return Number(sent.lines[1].quantity) > 1 ? refusal(butterShort) : new Response(null, { status: 204 })
      },
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    await saidShort()
    expect(said()).toEqual([null, expect.stringMatching(/^Anbarda 1( \S+)? qalıb, tələb olunan: 3( \S+)?\.$/)])

    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 2' }), { target: { value: '1' } })
    expect(said()).toEqual([null, null])
    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/stock-check').length).toBeGreaterThan(1))

    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 2' }), { target: { value: '5' } })
    await saidShort()
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(0)
  })

  const unpriced = async () => {
    screenIs(false)
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [line, butter] })),
      'POST /api/sales/invoices/stock-check': () => refusal(milkShort),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await saidShort()
    fireEvent.change(screen.getByRole('textbox', { name: 'Qiymət 2' }), { target: { value: '' } })
    return api
  }

  it('names the sold-out line beside the missing price, and keeps its mark (ERPCO-1025)', async () => {
    const api = await unpriced()

    fireEvent.click(screen.getAllByRole('button', { name: /^Təsdiqlə/ })[0])

    const box = screen.getByRole('alert')
    expect(box.textContent).toMatch(/sətir 1\): Süd 1 L: Anbarda qalmayıb\..*Bu sətri silin/)
    expect(box.textContent).toMatch(/sətir 2\): Yağ: doldurulmalıdır/)
    expect(said()).toEqual([expect.stringMatching(/^Anbarda qalmayıb\./), null])
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(0)
    expect(api.sent('POST', '/api/sales/invoices/i-1/stock-check')).toHaveLength(0)
  })

  it('keeps the sold-out mark through a save that lacks a price (ERPCO-1025)', async () => {
    await unpriced()

    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))

    expect(screen.getByRole('alert').textContent).not.toContain('Anbarda qalmayıb')
    expect(said()).toEqual([expect.stringMatching(/^Anbarda qalmayıb\./), null])
  })

  it('asks nothing of a posted sale (ERPCO-993)', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ status: 'posted', number: 'INV/1' })),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { level: 2, name: /Qaimə/ })
    await new Promise((done) => setTimeout(done, 450))

    expect(api.sent('POST', '/api/sales/invoices/stock-check')).toHaveLength(0)
  })

  it('says it on a computer too, beside the fields', async () => {
    await refused([milkShort, butterShort], false)

    expect(said()).toHaveLength(2)
    expect(actions(1)).toEqual(['Miqdarı 1 et', 'Sətri sil'])
    fireEvent.click(screen.getByRole('button', { name: 'Miqdarı 1 et' }))
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 2' }).value).toBe('1')
  })

  it('takes from what is left only what another line of the same goods and series takes', () => {
    const row = (patch: object) => ({ ...blankLine(), productId: 'p-2', series: { id: 's-1', name: 'A' }, ...patch })
    const short = row({ quantity: '9' })
    const lines = [
      row({ quantity: '2' }),
      short,
      row({ quantity: '50' }),
      row({ productId: 'p-1', quantity: '1' }),
      row({ series: { id: 's-2', name: 'B' }, quantity: '1' }),
      row({ quantity: '' }),
    ]
    const mark: Refused = { field: 'quantity', key: short.key, line: 2, short: { available: '3', requested: '9', stock: '5' } }

    expect(leftNow([mark], lines)).toEqual([{ ...mark, short: { ...mark.short, available: '3' } }])
    expect(leftNow([mark], lines.slice(1))).toEqual([{ ...mark, short: { ...mark.short, available: '5' } }])
  })

  it('lets a short line go once it has enough, and counts what it then takes (GH #1795)', () => {
    const row = (quantity: string) => ({ ...blankLine(), productId: 'p-2', quantity })
    const [fits, first, second] = [row('3'), row('4'), row('4')]
    const mark = (line: typeof fits, at: number): Refused => ({
      field: 'quantity',
      key: line.key,
      line: at,
      short: { available: '2', requested: '4', stock: '5' },
    })
    const marks = [mark(first, 2), mark(second, 3)]

    expect(leftNow(marks, [fits, first, second])).toEqual(marks)
    expect(leftNow(marks, [first, second])).toEqual([{ ...marks[1], short: { available: '1', requested: '4', stock: '5' } }])
  })

  it.each(['.5', ',5', '0.5'])('counts a quantity typed as %s (GH #1795)', (half) => {
    const row = (quantity: string) => ({ ...blankLine(), productId: 'p-2', quantity })
    const short = row('9')
    const lines = [row('3.'), row(half), short]
    const stock = stockOf('6.5', lines, short, new Set([short.key]))
    const mark: Refused = { field: 'quantity', key: short.key, line: 3, short: { available: '6.5', requested: '9', stock } }

    expect(stock).toBe('10.0')
    expect(leftNow([mark], lines)).toEqual([mark])
  })

  it('forgets the words when the goods or the warehouse are others', () => {
    const row = { ...blankLine(), productId: 'p-2', quantity: '3' }
    const before = { warehouseId: 'w-1', lines: [row] } as Draft
    const marks: Refused[] = [{ field: 'quantity', key: row.key, line: 1, short: { available: '1', requested: '3', stock: '1' } }]

    expect(stillRefused(marks, before, { ...before })).toEqual(marks)
    expect(stillRefused(marks, before, { ...before, warehouseId: 'w-2' })).toEqual([])
    expect(stillRefused(marks, before, { ...before, lines: [{ ...row, productId: 'p-1' }] })).toEqual([])
  })
})
