import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { blankLine, type Draft } from './draft'
import { InvoiceForm } from './InvoiceForm'
import { stillRefused, type Refused } from './refusedAt'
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
  return await screen.findByRole('alertdialog', { name: 'Xəta' })
}

const close = (dialog: HTMLElement) => fireEvent.click(within(dialog).getAllByRole('button').at(-1)!)
const rows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('.document-lines tbody tr'))
const said = () => rows().map((row) => row.querySelector('.line-short p')?.textContent ?? null)
const actions = (row: number) =>
  Array.from(rows()[row].querySelectorAll('.line-short button')).map((button) => button.textContent)

describe('a sale refused for stock (ERPCO-966)', () => {
  it('says under every short line what is left, and keeps each line one row', async () => {
    const dialog = await refused([milkShort, butterShort])
    expect(dialog.textContent).toContain('Miqdarı azaldın')
    close(dialog)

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
    close(await refused([milkShort, butterShort]))

    fireEvent.click(screen.getByRole('button', { name: 'Miqdarı 1 et' }))

    expect(said()).toEqual([expect.stringContaining('Anbarda qalmayıb'), null])
    expect(rows()[1].hasAttribute('data-refused')).toBe(false)
    expect(rows()[1].querySelector('.line-fold-sum')!.textContent).toMatch(/^1 /)
  })

  it('writes a large figure into the box as a plain number', async () => {
    close(await refused([{ ...butterShort, available: '1000.5', requested: '5000' }], false))

    fireEvent.click(screen.getByRole('button', { name: /^Miqdarı 1.000/ }))

    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 2' }).value.replace(/[^0-9]/g, '')).toBe('10005')
    fireEvent.focus(screen.getByRole('textbox', { name: 'Miqdar 2' }))
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 2' }).value).toBe('1000.5')
  })

  it('removes the line on a press, and offers to put it back', async () => {
    close(await refused([milkShort, butterShort]))

    fireEvent.click(within(rows()[0].querySelector<HTMLElement>('.line-short')!).getByRole('button', { name: 'Sətri sil' }))

    expect(rows()).toHaveLength(1)
    expect(screen.getByText('Silindi: Süd 1 L')).toBeTruthy()
    expect(said()).toEqual([expect.stringContaining('tələb olunan')])
  })

  it('opens a refused line that Undo puts back, since its mark is gone', async () => {
    close(await refused([milkShort, butterShort]))

    fireEvent.click(within(rows()[0].querySelector<HTMLElement>('.line-short')!).getByRole('button', { name: 'Sətri sil' }))
    fireEvent.click(screen.getByRole('button', { name: 'Geri qaytar' }))

    expect(rows().map((row) => row.hasAttribute('data-folded'))).toEqual([false, true])
  })

  it('drops the words when the quantity is typed anew', async () => {
    close(await refused([butterShort]))

    fireEvent.click(screen.getByRole('button', { name: /^Yağ/, expanded: false }))
    expect(said()).toEqual([null, expect.stringContaining('Anbarda 1')])
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 2' }), { target: { value: '1' } })

    expect(said()).toEqual([null, null])
  })

  it('advises removing the line, not a smaller quantity, when nothing is left', async () => {
    const dialog = await refused([milkShort])

    expect(dialog.textContent).toContain('Bu sətri silin')
    expect(dialog.textContent).not.toContain('Miqdarı azaldın')
    close(dialog)
    expect(said()).toEqual([expect.stringContaining('Anbarda qalmayıb'), null])
    expect(rows().map((row) => row.hasAttribute('data-folded'))).toEqual([true, true])
  })

  it('goes from a listed fault to the line’s first button', async () => {
    const dialog = await refused([milkShort, butterShort])

    fireEvent.click(within(dialog).getByRole('button', { name: /Yağ/ }))

    await waitFor(() => expect(document.activeElement?.textContent).toBe('Miqdarı 1 et'))
  })

  it('says it on a computer too, beside the fields', async () => {
    close(await refused([milkShort, butterShort], false))

    expect(said()).toHaveLength(2)
    expect(actions(1)).toEqual(['Miqdarı 1 et', 'Sətri sil'])
    fireEvent.click(screen.getByRole('button', { name: 'Miqdarı 1 et' }))
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 2' }).value).toBe('1')
  })

  it('forgets the words when the goods or the warehouse are others', () => {
    const row = { ...blankLine(), productId: 'p-2', quantity: '3' }
    const before = { warehouseId: 'w-1', lines: [row] } as Draft
    const marks: Refused[] = [{ field: 'quantity', key: row.key, line: 1, short: { available: '1', requested: '3' } }]

    expect(stillRefused(marks, before, { ...before })).toEqual(marks)
    expect(stillRefused(marks, before, { ...before, warehouseId: 'w-2' })).toEqual([])
    expect(stillRefused(marks, before, { ...before, lines: [{ ...row, productId: 'p-1' }] })).toEqual([])
  })
})
