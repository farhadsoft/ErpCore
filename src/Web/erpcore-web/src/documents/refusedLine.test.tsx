import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { SalesOrders } from './SalesOrders'
import { json, line, preview, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

// The orders list offers Create only with the right (GH #980).
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', permissions: ['sales.write', 'sales.post'] } }) }))

vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/* A refusal that points at a line or at the date marks what it points at (GH #841). */

const ORDERS = '/api/sales/orders'
const PREVIEW = { 'POST /api/sales/invoices/preview': () => json(200, preview) }
const refusal = (status: number, pointer: string, code = 'sales.lines_invalid') => () =>
  json(status, { title: 'Refused', code, errors: { [pointer]: ['Refused'] } })

const field = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name })
const type = (name: string, value: string) => fireEvent.change(field(name), { target: { value } })
const invalid = (element: HTMLElement) => element.getAttribute('aria-invalid') === 'true'
const rowOf = (element: HTMLElement) => element.closest('tr')!
const alerts = () => screen.queryAllByRole('alert').map((alert) => alert.textContent)

/** Two lines refused for their price in one answer (GH #1428): the first is too low, the second has no price at all. */
const LOW = { line: 0, code: 'sales.price_below_minimum', productCode: 'P-1', productName: 'Süd 1 L', lowestPrice: '12.5' }
const NONE = { line: 1, code: 'sales.price_not_in_list', productCode: 'P-2', productName: 'Çay', listName: 'Satış', on: '2026-12-22' }
const twoPrices = () =>
  json(409, {
    title: 'Refused',
    ...LOW,
    priceLines: [LOW, NONE],
    errors: { '/lines/0/unitPrice': ['Refused'], '/lines/1/productId': ['Refused'] },
  })
const LOW_WORDS = '«Süd 1 L» (P-1) üçün ən aşağı qiymətiniz: 12,50.'
const NONE_WORDS = '«Satış» qiymət növündə 22.12.2026 tarixinə «Çay» (P-2) üçün qiymət yoxdur.'

/** A new order with a blank first row and two filled rows below it. */
async function newOrder(answer: () => Response) {
  const server = stubApi({ [`GET ${ORDERS}`]: () => json(200, []), [`POST ${ORDERS}`]: answer, ...PREVIEW })
  wrap(<InWindows><SalesOrders /></InWindows>)
  fireEvent.click(await screen.findByRole('button', { name: 'Yarat' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Müştəri' }))
  fireEvent.click(screen.getByRole('button', { name: 'Sətir əlavə et' }))
  fireEvent.click(screen.getByRole('button', { name: 'Sətir əlavə et' }))
  for (const row of [2, 3]) {
    fireEvent.click(screen.getByRole('button', { name: `Məhsul ${row}` }))
    type(`Qiymət ${row}`, '10')
  }
  // The order's date is the company's today, which arrives after the form; saved before it, the form only asks for the date.
  await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>('Tarix').value).not.toBe(''))
  return server
}

const save = () => fireEvent.click(screen.getByRole('button', { name: /^Yadda saxla/ }))

describe('a refused order line', () => {
  it('marks the row the server means, counting past a blank row that was not sent', async () => {
    const server = await newOrder(refusal(409, '/lines/1/unitPrice'))
    save()
    await screen.findByRole('alert')

    expect((server.sent('POST', ORDERS)[0].body as { lines: unknown[] }).lines).toHaveLength(2)
    expect(invalid(field('Qiymət 3'))).toBe(true)
    expect(rowOf(field('Qiymət 3')).hasAttribute('data-refused')).toBe(true)
    expect(invalid(field('Qiymət 2'))).toBe(false)
    expect(rowOf(field('Qiymət 2')).hasAttribute('data-refused')).toBe(false)
    expect(invalid(field('Miqdar 3'))).toBe(false)
    expect(alerts()[0]).toContain('Yadda saxlanmadı. Qiymət (sətir 3): ')
  })

  it.each([
    ['quantity', 'Miqdar 2'],
    ['discountPercent', 'Endirim (%) 2'],
  ])('marks the %s field it points at, on a refusal of today too', async (name, label) => {
    await newOrder(refusal(422, `/lines/0/${name}`))
    save()
    await screen.findByRole('alert')

    expect(invalid(field(label))).toBe(true)
    expect(alerts()[0]).toContain('(sətir 2)')
  })

  it('marks the product it points at', async () => {
    await newOrder(refusal(400, '/lines/1/productId', 'sales.product_invalid'))
    save()
    await screen.findByRole('alert')

    expect(invalid(screen.getByRole('button', { name: 'Məhsul 3' }))).toBe(true)
  })

  it('marks the date for a header pointer, with no line number', async () => {
    await newOrder(refusal(409, '/orderDate', 'sales.price_date_not_allowed'))
    save()
    await screen.findByRole('alert')

    expect(invalid(screen.getByLabelText('Tarix'))).toBe(true)
    expect(alerts()[0]).toMatch(/^Yadda saxlanmadı\. Tarix: /)
  })

  it('lists every wrong line at once, marks them all and goes to the one clicked', async () => {
    await newOrder(() =>
      json(400, {
        title: 'Refused',
        code: 'sales.lines_invalid',
        errors: { '/lines/1/quantity': ['Refused'], '/lines/0/discountPercent': ['Refused'], '/lines/1/productId': ['Refused'] },
      }),
    )
    type('Miqdar 3', '0')
    type('Endirim (%) 2', '120')
    save()
    const alert = await screen.findByRole('alert')

    expect(alert.textContent).toContain('Yadda saxlanmadı. Düzəldiləcək: 3')
    expect(within(alert).getAllByRole('button').map((item) => item.textContent)).toEqual([
      'Endirim (%) (sətir 2): Süd 1 L: «120». 0-dan 100-ə qədər ədəd yazın.',
      expect.stringContaining('Məhsul (sətir 3): Süd 1 L: Bu məhsul aktiv deyil'),
      'Miqdar (sətir 3): Süd 1 L: «0». 0-dan böyük ədədi boşluqsuz yazın.',
    ])
    expect(invalid(field('Endirim (%) 2'))).toBe(true)
    expect(invalid(field('Miqdar 3'))).toBe(true)
    expect(invalid(screen.getByRole('button', { name: 'Məhsul 3' }))).toBe(true)
    expect(invalid(field('Miqdar 2'))).toBe(false)

    fireEvent.click(within(alert).getByRole('button', { name: /^Miqdar \(sətir 3\)/ }))
    expect(document.activeElement).toBe(field('Miqdar 3'))

    type('Miqdar 3', '1')
    expect(invalid(field('Miqdar 3'))).toBe(false)
    expect(within(alert).getAllByRole('button')).toHaveLength(2)
    // The rest is still marked, listed and clickable.
    expect(invalid(field('Endirim (%) 2'))).toBe(true)
    expect(invalid(screen.getByRole('button', { name: 'Məhsul 3' }))).toBe(true)
    fireEvent.click(within(alert).getByRole('button', { name: /^Endirim \(%\) \(sətir 2\)/ }))
    expect(document.activeElement).toBe(field('Endirim (%) 2'))

    // A line of the box stands on its row and not on a number: another row does not unsettle it (GH #822).
    fireEvent.click(screen.getByRole('button', { name: 'Sətir əlavə et' }))
    expect(within(screen.getByRole('alert')).getAllByRole('button')).toHaveLength(2)
    expect(invalid(field('Endirim (%) 2'))).toBe(true)
  })

  it('says a quantity is too fine or too large, not that it has to be above 0 (ERPCO-971, 992)', async () => {
    await newOrder(() =>
      json(400, {
        title: 'Refused',
        code: 'sales.lines_invalid',
        errors: { '/lines/0/quantity': ['Refused'], '/lines/1/quantity': ['Refused'], '/lines/1/unitPrice': ['Refused'] },
      }),
    )
    type('Miqdar 2', '1,00005')
    type('Miqdar 3', '100000000000000')
    type('Qiymət 3', '100000000000000')
    save()
    const alert = await screen.findByRole('alert')

    expect(within(alert).getAllByRole('button').map((item) => item.textContent)).toEqual([
      'Miqdar (sətir 2): Süd 1 L: «1,00005». Vergüldən sonra ən çoxu 4 rəqəm yazın.',
      'Miqdar (sətir 3): Süd 1 L: «100000000000000». 99999999999999,9999-dan böyük olmayan ədəd yazın.',
      'Qiymət (sətir 3): Süd 1 L: «100000000000000». 99999999999999,9999-dan böyük olmayan ədəd yazın.',
    ])
  })

  it('says an amount is too large and what to do about it (ERPCO-992)', async () => {
    await newOrder(refusal(400, '/lines/1/quantity', 'sales.amount_too_large'))
    save()

    expect((await screen.findByRole('alert')).textContent).toContain(
      'Miqdarı və ya qiyməti azaldın, yaxud sənədi bölün.',
    )
    expect(invalid(field('Miqdar 3'))).toBe(true)
  })

  it('lists every line refused for its price, each with its own reason, and goes to the one clicked', async () => {
    await newOrder(twoPrices)
    save()
    const alert = await screen.findByRole('alert')

    expect(alert.textContent).toContain('Yadda saxlanmadı. Düzəldiləcək: 2')
    const items = within(alert).getAllByRole('button').map((item) => item.textContent)
    expect(items).toHaveLength(2)
    expect(items[0]).toBe(`Qiymət (sətir 2): ${LOW_WORDS}`)
    expect(items[1]).toContain('Məhsul (sətir 3): ')
    expect(items[1]).toContain(NONE_WORDS)
    expect(invalid(field('Qiymət 2'))).toBe(true)
    expect(invalid(screen.getByRole('button', { name: 'Məhsul 3' }))).toBe(true)

    fireEvent.click(within(alert).getByRole('button', { name: /^Qiymət \(sətir 2\)/ }))
    expect(document.activeElement).toBe(field('Qiymət 2'))
  })

  it('drops the mark when the form is edited', async () => {
    await newOrder(refusal(409, '/lines/1/unitPrice'))
    save()
    await screen.findByRole('alert')
    type('Qiymət 3', '11')

    expect(invalid(field('Qiymət 3'))).toBe(false)
  })
})

/** Saves the stored invoice against `answer`, after `edit`, and answers the text of the box at the top. */
async function refusedSave(answer: () => Response, edit: () => void) {
  stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()), 'PUT /api/sales/invoices/i-1': answer, ...PREVIEW })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
  edit()
  save()
  return (await screen.findByRole('alert')).textContent
}

/** Posts the stored invoice of `lines` into a shortage of its goods that points at no line. */
async function shortPost(lines = [line]) {
  const shortage = () =>
    json(409, {
      title: 'Refused',
      code: 'inventory.insufficient_stock',
      productId: 'p-1',
      productCode: 'P-1',
      productName: 'Süd 1 L',
      available: '1',
      requested: '3',
      stateId: '',
      stateName: 'New',
      otherStates: [{ stateId: 's-2', stateName: 'İşlənmiş', quantity: '4' }],
    })
  stubApi({
    'GET /api/sales/invoices/i-1': () => json(200, stored({ lines })),
    'PUT /api/sales/invoices/i-1': () => json(200, stored({ lines, version: 4 })),
    'POST /api/sales/invoices/i-1/post': shortage,
    ...PREVIEW,
  })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
  fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
  fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
}

describe('what a refused line says (decision 174)', () => {
  it('names the product and the value typed in an order line', async () => {
    await newOrder(refusal(409, '/lines/1/quantity'))
    type('Miqdar 3', '0')
    save()
    await screen.findByRole('alert')

    expect(alerts()[0]).toContain(
      'Yadda saxlanmadı. Miqdar (sətir 3): Süd 1 L: «0». 0-dan böyük ədədi boşluqsuz yazın.',
    )
  })

  it.each([
    ['sales.amount_format', 'unitPrice', 'Qiymət 1', '1 000', '«1 000». 0 və ya daha böyük ədədi boşluqsuz yazın.'],
    ['sales.lines_invalid', 'discountPercent', 'Endirim (%) 1', '120', '«120». 0-dan 100-ə qədər ədəd yazın.'],
  ])('says what is allowed for %s at %s', async (code, name, label, typed, words) => {
    const said = await refusedSave(refusal(400, `/lines/0/${name}`, code), () => type(label, typed))

    expect(said).toContain(`(sətir 1): Süd 1 L: ${words}`)
  })

  it('puts the product before a sentence that does not name it', async () => {
    const said = await refusedSave(refusal(400, '/lines/0/productId', 'sales.product_invalid'), () => type('Miqdar 1', '3'))

    expect(said).toContain('(sətir 1): Süd 1 L: Bu məhsul aktiv deyil')
  })

  it('marks the only row of the short goods and says under it the stock in other states, with no window', async () => {
    await shortPost()

    await waitFor(() => expect(document.querySelector('.line-short p')).not.toBeNull())
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(document.querySelector('.line-short p')!.textContent).toMatch(/Başqa vəziyyətlərdə anbarda var: İşlənmiş 4( L)?\.$/)
    expect(invalid(field('Miqdar 1'))).toBe(true)
  })

  it('names no row when two rows hold the short goods', async () => {
    await shortPost([line, { ...line, id: 'l-2', lineNo: 2 }])

    const box = await screen.findByRole('alertdialog', { name: 'Xəta' })
    expect(box.textContent).toContain('Sənəd təsdiqlənmədi: Süd 1 L (P-1)')
  })
})

describe('a refused invoice line', () => {
  it('marks the row and names it in the box after a save', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': refusal(409, '/lines/0/unitPrice'),
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    type('Miqdar 1', '3')
    save()
    const box = await screen.findByRole('alert')

    expect(box.textContent).toContain('Yadda saxlanmadı. Qiymət (sətir 1): ')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.click(within(box).getByRole('button'))
    expect(invalid(field('Qiymət 1'))).toBe(true)
  })

  it.each(['save', 'post'])('lists every line refused for its price on a %s and goes to the one clicked', async (when) => {
    const lines = [line, { ...line, id: 'l-2', lineNo: 2 }]
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines })),
      'PUT /api/sales/invoices/i-1': twoPrices,
      'POST /api/sales/invoices/i-1/post': twoPrices,
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    if (when === 'save') {
      type('Miqdar 1', '3')
      save()
    } else {
      fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
      fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    }
    const box = await screen.findByRole('alert')

    expect(box.textContent).toContain(`${when === 'save' ? 'Yadda saxlanmadı' : 'Sənəd təsdiqlənmədi'}. Düzəldiləcək: 2`)
    expect(box.textContent).toContain(`Qiymət (sətir 1): ${LOW_WORDS}`)
    expect(box.textContent).toContain(NONE_WORDS)
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.click(within(box).getByRole('button', { name: /^Qiymət \(sətir 1\)/ }))
    expect(invalid(field('Qiymət 1'))).toBe(true)
    expect(invalid(screen.getByRole('button', { name: 'Məhsul 2' }))).toBe(true)
    await waitFor(() => expect(document.activeElement).toBe(field('Qiymət 1')))
  })

  it('lists every line refused for the earlier date and goes to the field of the one clicked (GH #889)', async () => {
    const goods = { productCode: 'P-1', productName: 'Süd 1 L', characteristic: null, issueDate: '2026-12-20', creditNote: false }
    const counted = { ...goods, line: 0, code: 'inventory.sold_before_count', countedOn: '2026-12-22', countedToday: false }
    const short = {
      ...goods,
      line: 1,
      code: 'inventory.short_on_date',
      available: '2',
      requested: '5',
      missing: '3',
      onDate: '2026-12-21',
      enoughFrom: null,
      receiptByDate: true,
      state: null,
      newState: false,
    }
    const lines = [line, { ...line, id: 'l-2', lineNo: 2 }]
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines })),
      'PUT /api/sales/invoices/i-1': () => json(200, stored({ lines, version: 4 })),
      'POST /api/sales/invoices/i-1/post': () =>
        json(409, {
          title: 'Refused',
          ...counted,
          dateFaults: [counted, short],
          errors: { '/lines/0/productId': ['Refused'], '/lines/1/quantity': ['Refused'] },
        }),
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    const box = await screen.findByRole('alert')

    expect(box.textContent).toContain('Məhsul (sətir 1): P-1 Süd 1 L 22.12.2026 tarixində sayılıb')
    expect(box.textContent).toContain('Miqdar (sətir 2): P-1 Süd 1 L: 21.12.2026 tarixində qalıq 2')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.click(within(box).getByRole('button', { name: /^Miqdar \(sətir 2\)/ }))
    expect(invalid(field('Miqdar 2'))).toBe(true)
    await waitFor(() => expect(document.activeElement).toBe(field('Miqdar 2')))
  })

  it('marks the issue date for its pointer', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': refusal(409, '/issueDate', 'sales.price_date_not_allowed'),
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    type('Miqdar 1', '3')
    save()
    await screen.findByRole('alert')

    expect(invalid(screen.getByLabelText('Tarix'))).toBe(true)
  })

  it('marks the row when posting is refused, after the draft was saved', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': () => json(200, stored({ version: 4 })),
      'POST /api/sales/invoices/i-1/post': refusal(400, '/lines/0/productId', 'sales.product_invalid'),
      ...PREVIEW,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    type('Miqdar 1', '3')
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    const box = await screen.findByRole('alert')

    expect(box.textContent).toContain('Sənəd təsdiqlənmədi. Məhsul (sətir 1): ')
    fireEvent.click(within(box).getByRole('button'))
    expect(invalid(screen.getByRole('button', { name: 'Məhsul 1' }))).toBe(true)
  })
})
