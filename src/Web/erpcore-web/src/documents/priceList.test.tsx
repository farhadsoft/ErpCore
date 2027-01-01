import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'
import { choiceOf, withPriceList } from './priceList'
import { blankLine } from './draft'
import { json, line, posted, preview, stored, stubApi, wrap } from './testing'

/* The price list of a sales order and invoice (GH #841): which list, what it fills in, and what it leaves alone. */

const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: session.permissions } }),
}))
// A product can be chosen, changed and cleared, as typing in the real field clears it.
vi.mock('./ReferenceSelect', () => ({
  ReferenceSelect: ({
    entity,
    ariaLabel,
    value,
    onChange,
  }: {
    entity: string
    ariaLabel: string
    value: string
    onChange: (id: string, label: string) => void
  }) =>
    entity === 'product' ? (
      <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, event.target.value)}>
        <option value="">…</option>
        <option value="p-1">A</option>
        <option value="p-2">B</option>
        <option value="p-9">C</option>
      </select>
    ) : (
      <button type="button" aria-label={ariaLabel} onClick={() => onChange('c-1', 'Demo Müştəri MMC')}>
        {value}
      </button>
    ),
}))

beforeEach(() => {
  session.permissions = ['*']
  resetUnsavedChanges()
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const LISTS = '/api/sales/price-lists'
const pricesOf = (list: string) => `${LISTS}/${list}/prices`
// The default is not the first, so preselecting the first would be seen.
const lists = [
  { id: 'topdan', name: 'Topdan', isDefault: false, currency: 'AZN' },
  { id: 'satis', name: 'Satış', isDefault: true, currency: 'AZN' },
]
const answer = (...prices: [string, string][]) =>
  json(200, { currency: 'AZN', prices: prices.map(([productId, unitPrice]) => ({ productId, unitPrice, validFrom: '2026-01-01' })) })

const order = (patch: object = {}) => ({
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  status: 'draft',
  invoiceId: null,
  markedForDeletion: false,
  version: 2,
  lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '2.000', unitPrice: '10.00', discountPercent: '0' }],
  ...patch,
})

/** Satış has a price for A and B, Topdan for A alone; nobody has one for C. */
const api = (answers: Parameters<typeof stubApi>[0] = {}) =>
  stubApi({
    [`GET ${LISTS}`]: () => json(200, lists),
    [`GET ${pricesOf('satis')}`]: () => answer(['p-1', '8.5'], ['p-2', '38']),
    [`GET ${pricesOf('topdan')}`]: () => answer(['p-1', '7.2']),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    ...answers,
  })

const newOrder = (onClose = () => undefined) => wrap(<OrderForm id={null} onClose={onClose} onOpenInvoice={() => undefined} />)
const storedOrder = () => wrap(<OrderForm id="o-1" onClose={() => undefined} onOpenInvoice={() => undefined} />)

const listBox = () => screen.getByRole<HTMLSelectElement>('combobox', { name: 'Qiymət növü' })
/** The field once the lists are read and the default, if any, is in it. */
async function ready(value = 'satis') {
  await waitFor(() => expect(listBox().value).toBe(value))
  await waitFor(() => expect(date().value).not.toBe(''))
}
const date = () => screen.getByLabelText<HTMLInputElement>('Tarix')
const price = (n = 1) => screen.getByRole<HTMLInputElement>('textbox', { name: `Qiymət ${n}` })
const choose = (productId: string, n = 1) =>
  fireEvent.change(screen.getByRole('combobox', { name: `Məhsul ${n}` }), { target: { value: productId } })
const chooseList = (id: string) => fireEvent.change(listBox(), { target: { value: id } })
const setPrice = (value: string) => fireEvent.change(price(), { target: { value } })
const button = (name: string) => screen.getByRole('button', { name })
const pause = () => new Promise((resolve) => setTimeout(resolve, 50))
// What is typed and not recorded: the kept line, which takes the place of the unsaved one once the device holds it.
const unsaved = () => screen.queryByText(/^(Dəyişikliklər yadda saxlanılmayıb|Bu cihazda saxlanılır, hələ qeydə alınmayıb\.)$/)

describe('the list a document starts with', () => {
  it('is the default list on a new order, and the untouched order is not changed', async () => {
    api()
    const onClose = vi.fn()
    newOrder(onClose)
    await ready()

    expect([...listBox().options].map((option) => option.textContent)).toEqual(['Seçilməyib', 'Topdan', 'Satış'])
    expect(unsaved()).toBeNull()
    fireEvent.click(button('Bağla'))
    expect(onClose).toHaveBeenCalled()
  })

  it('is the default list on a new invoice, and the untouched invoice is not changed', async () => {
    api()
    const onClose = vi.fn()
    wrap(<InvoiceForm id={null} onClose={onClose} />)
    await ready()

    expect(unsaved()).toBeNull()
    fireEvent.click(button('Bağla'))
    expect(onClose).toHaveBeenCalled()
  })

  it('is left out where the company has no list', async () => {
    const { sent } = api({ [`GET ${LISTS}`]: () => json(200, []) })
    newOrder()
    await waitFor(() => expect(sent('GET', LISTS)).toHaveLength(1))
    await pause()

    expect(screen.queryByRole('combobox', { name: 'Qiymət növü' })).toBeNull()
  })

  it('is the saved one on a reopened order, which sends it again', async () => {
    const { sent } = api({
      'GET /api/sales/orders/o-1': () => json(200, order({ priceListId: 'topdan', priceListName: 'Topdan' })),
      'PUT /api/sales/orders/o-1': () => json(200, order({ priceListId: 'topdan', priceListName: 'Topdan' })),
    })
    storedOrder()
    await waitFor(() => expect(listBox().options).toHaveLength(3))

    expect(listBox().value).toBe('topdan')
    expect(unsaved()).toBeNull()
    fireEvent.click(button('Yadda saxla'))
    await waitFor(() => expect(sent('PUT', '/api/sales/orders/o-1')).toHaveLength(1))
    expect(sent('PUT', '/api/sales/orders/o-1')[0].body).toMatchObject({ priceListId: 'topdan' })
  })

  it('stays empty on a reopened invoice that has none', async () => {
    api({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await waitFor(() => expect(listBox().options).toHaveLength(3))

    expect(listBox().value).toBe('')
    expect(unsaved()).toBeNull()
  })

  it('is the saved one on a reopened invoice, which sends it again', async () => {
    const named = { priceListId: 'topdan', priceListName: 'Topdan' }
    const { sent } = api({
      'GET /api/sales/invoices/i-1': () => json(200, stored(named)),
      'PUT /api/sales/invoices/i-1': () => json(200, stored(named)),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await waitFor(() => expect(listBox().options).toHaveLength(3))

    expect(listBox().value).toBe('topdan')
    expect(unsaved()).toBeNull()
    fireEvent.click(button('Yadda saxla'))
    await waitFor(() => expect(sent('PUT', '/api/sales/invoices/i-1')).toHaveLength(1))
    expect(sent('PUT', '/api/sales/invoices/i-1')[0].body).toMatchObject({ priceListId: 'topdan' })
  })

  it('is kept by a copy, with its prices', async () => {
    const { sent } = api({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ priceListId: 'topdan', priceListName: 'Topdan' })),
      'POST /api/sales/invoices': () => json(201, stored({ id: 'i-2', priceListId: 'topdan' })),
    })
    wrap(<InvoiceForm id={null} copyOf="i-1" onClose={() => undefined} />)
    await ready('topdan')

    expect(price().value).toBe('10,00')
    fireEvent.click(button('Yadda saxla'))
    await waitFor(() => expect(sent('POST', '/api/sales/invoices')).toHaveLength(1))
    expect(sent('POST', '/api/sales/invoices')[0].body).toMatchObject({ priceListId: 'topdan' })
  })
})

describe('the price a chosen product takes', () => {
  it('is the list price, asked for on the document date', async () => {
    const { sent } = api()
    newOrder()
    await ready()
    choose('p-1')

    await waitFor(() => expect(price().value).toBe('8,50'))
    const asked = sent('GET', pricesOf('satis'))[0].query
    expect(asked.get('on')).toBe(date().value)
    expect(asked.getAll('productId')).toEqual(['p-1'])
  })

  it('is left empty, with a note, when the list has none; saving asks for it', async () => {
    const { sent } = api()
    newOrder()
    await ready()
    fireEvent.click(button('Müştəri'))
    choose('p-9')

    await screen.findByText('«Satış» üzrə qiymət yoxdur')
    expect(price().value).toBe('')
    fireEvent.click(button('Yadda saxla'))
    expect((await screen.findByRole('alert')).textContent).toContain('Qiymət (sətir 1)')
    expect(sent('POST', '/api/sales/orders')).toHaveLength(0)
  })

  it('does not replace a typed price, on the first choice or after list and date changes', async () => {
    const { sent } = api()
    newOrder()
    await ready()
    setPrice('11')
    choose('p-1')
    chooseList('topdan')
    fireEvent.change(date(), { target: { value: '2026-12-01' } })
    await pause()

    expect(price().value).toBe('11,00')
    expect(sent('GET', pricesOf('satis'))).toHaveLength(0)
    expect(sent('GET', pricesOf('topdan'))).toHaveLength(0)
  })

  it('replaces the price of another product on a reopened line', async () => {
    api({ 'GET /api/sales/orders/o-1': () => json(200, order({ priceListId: 'satis', priceListName: 'Satış' })) })
    storedOrder()
    await waitFor(() => expect(listBox().options).toHaveLength(3))
    choose('p-2')

    await waitFor(() => expect(price().value).toBe('38,00'))
  })

  it('remembers the product through a cleared field', async () => {
    const { sent } = api({ 'GET /api/sales/orders/o-1': () => json(200, order({ priceListId: 'satis', priceListName: 'Satış' })) })
    storedOrder()
    await waitFor(() => expect(listBox().options).toHaveLength(3))

    choose('')
    choose('p-1')
    await pause()
    // The same product again changes nothing.
    expect(price().value).toBe('10,00')
    expect(sent('GET', pricesOf('satis'))).toHaveLength(0)

    choose('')
    choose('p-2')
    await waitFor(() => expect(price().value).toBe('38,00'))
  })

  it('clears the old price when the new product has none', async () => {
    api()
    newOrder()
    await ready()
    choose('p-1')
    await waitFor(() => expect(price().value).toBe('8,50'))
    choose('p-9')

    await screen.findByText('«Satış» üzrə qiymət yoxdur')
    expect(price().value).toBe('')
  })

  it('is as before without a list: typed, never looked up', async () => {
    const { sent } = api()
    newOrder()
    await ready()
    chooseList('')
    setPrice('11')
    choose('p-1')
    choose('p-2')
    await pause()

    expect(price().value).toBe('11,00')
    expect(sent('GET', pricesOf('satis'))).toHaveLength(0)
  })

  /** Holds the first answer of the Satış list back until `release`. */
  function held() {
    let release: () => void = () => undefined
    let first = true
    return {
      release: () => release(),
      prices: () => {
        if (!first) return answer(['p-2', '38'])
        first = false
        return new Promise<Response>((resolve) => (release = () => resolve(answer(['p-1', '8.5']))))
      },
    }
  }

  it.each([
    ['the product', () => choose('p-9')],
    ['the list', () => chooseList('topdan')],
    ['the date', () => fireEvent.change(date(), { target: { value: '2026-12-01' } })],
  ])('ignores an answer that arrives after %s changed', async (_, move) => {
    const slow = held()
    const { sent } = api({ [`GET ${pricesOf('satis')}`]: slow.prices })
    newOrder()
    await ready()
    choose('p-1')
    await waitFor(() => expect(sent('GET', pricesOf('satis'))).toHaveLength(1))

    move()
    slow.release()
    await pause()

    expect(price().value).toBe('')
  })
})

describe('after the list or the date changes', () => {
  it('leaves the lines alone until the button replaces the prices the list has', async () => {
    api({
      'GET /api/sales/orders/o-1': () =>
        json(
          200,
          order({
            priceListId: 'satis',
            priceListName: 'Satış',
            lines: [
              { id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '1', unitPrice: '10.00', discountPercent: '0' },
              { id: 'ol-2', lineNo: 2, productId: 'p-2', quantity: '1', unitPrice: '12.00', discountPercent: '0' },
            ],
          }),
        ),
    })
    storedOrder()
    await waitFor(() => expect(listBox().options).toHaveLength(3))

    chooseList('topdan')
    screen.getByText('Qiymət növü və ya tarix dəyişdi. Sətirlərdəki qiymətlər dəyişməyib.')
    expect(price().value).toBe('10,00')

    fireEvent.click(button('Qiymətləri yenilə'))
    await waitFor(() => expect(price().value).toBe('7,20'))
    expect(price(2).value).toBe('12,00')
    screen.getByText('«Topdan» üzrə qiymət yoxdur; əvvəlki qiymət qalıb')
    screen.getByText('«Topdan» üzrə qiymət yoxdur: 1 sətir dəyişməyib.')
    expect(screen.queryByText('Qiymət növü və ya tarix dəyişdi. Sətirlərdəki qiymətlər dəyişməyib.')).toBeNull()
  })

  it('does the same for the date', async () => {
    const { sent } = api({ 'GET /api/sales/orders/o-1': () => json(200, order({ priceListId: 'satis', priceListName: 'Satış' })) })
    storedOrder()
    await waitFor(() => expect(listBox().options).toHaveLength(3))

    fireEvent.change(date(), { target: { value: '2026-12-01' } })
    await pause()
    screen.getByText('Qiymət növü və ya tarix dəyişdi. Sətirlərdəki qiymətlər dəyişməyib.')
    expect(price().value).toBe('10,00')
    expect(sent('GET', pricesOf('satis'))).toHaveLength(0)

    fireEvent.click(button('Qiymətləri yenilə'))
    await waitFor(() => expect(price().value).toBe('8,50'))
    expect(sent('GET', pricesOf('satis'))[0].query.get('on')).toBe('2026-12-01')
    screen.getByText('Qiymətlər yeniləndi.')
  })

  it('asks for 101 products in two requests', async () => {
    const many = Array.from({ length: 101 }, (_, n) => ({ ...line, id: `l-${n}`, lineNo: n + 1, productId: `q-${n}` }))
    const { sent } = api({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ priceListId: 'satis', priceListName: 'Satış', lines: many })),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Qiymətləri yenilə' }))

    await waitFor(() => expect(sent('GET', pricesOf('satis'))).toHaveLength(2))
    expect(sent('GET', pricesOf('satis')).map((call) => call.query.getAll('productId').length)).toEqual([100, 1])
  })
})

describe('a price that could not be read (GH #1064)', () => {
  const failed = /^Qiymət oxunmadı:/
  const twoLines = order({
    priceListId: 'satis',
    priceListName: 'Satış',
    lines: [
      { id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '1', unitPrice: '10.00', discountPercent: '0' },
      { id: 'ol-2', lineNo: 2, productId: 'p-2', quantity: '1', unitPrice: '12.00', discountPercent: '0' },
    ],
  })
  /** A lookup that stays open until the test refuses it. */
  function held() {
    let refuse: () => void = () => undefined
    const answer = () => new Promise<Response>((resolve) => (refuse = () => resolve(json(500, { title: 'Boom' }))))
    return { answer, refuse: () => refuse() }
  }

  it('is still said after another line’s price was read, until that line has a price', async () => {
    let asked = 0
    api({
      'GET /api/sales/orders/o-1': () => json(200, twoLines),
      [`GET ${pricesOf('satis')}`]: () => (++asked === 1 ? json(500, { title: 'Boom' }) : answer(['p-1', '8.5'])),
    })
    storedOrder()
    await waitFor(() => expect(listBox().options).toHaveLength(3))
    choose('p-9', 1)
    await screen.findByText(failed)

    choose('p-1', 2)
    await waitFor(() => expect(price(2).value).toBe('8,50'))
    screen.getByText(failed)

    setPrice('11')
    expect(screen.queryByText(failed)).toBeNull()
  })

  const byProduct = () => choose('p-2')
  const byButton = () => fireEvent.click(button('Qiymətləri yenilə'))
  const otherList = () => chooseList('topdan')
  const otherDate = () => fireEvent.change(date(), { target: { value: '2026-12-01' } })

  it.each([
    ['list', 'a chosen product', otherList, byProduct],
    ['list', 'the button', otherList, byButton],
    ['date', 'a chosen product', otherDate, byProduct],
    ['date', 'the button', otherDate, byButton],
  ])('is not said when it was asked of an old %s by %s', async (_, _by, move, ask) => {
    const lookup = held()
    api({
      'GET /api/sales/orders/o-1': () => json(200, order({ priceListId: 'satis', priceListName: 'Satış' })),
      [`GET ${pricesOf('satis')}`]: lookup.answer,
    })
    storedOrder()
    await waitFor(() => expect(listBox().options).toHaveLength(3))
    ask()
    move()

    lookup.refuse()
    await pause()

    expect(screen.queryByText(failed)).toBeNull()
  })
})

describe('who sees what', () => {
  const named = { priceListId: 'topdan', priceListName: 'Topdan' }

  it.each([
    ['a posted invoice', ['*'], posted(named)],
    ['a member who cannot write sales documents', ['sales.read'], stored(named)],
  ])('shows the name to %s and asks for no list or price', async (_, permissions, detail) => {
    session.permissions = permissions
    const { calls } = api({ 'GET /api/sales/invoices/i-1': () => json(200, detail) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    expect((await screen.findByRole<HTMLInputElement>('textbox', { name: 'Qiymət növü' })).value).toBe('Topdan')
    await pause()
    expect(calls.filter((call) => call.path.startsWith(LISTS))).toHaveLength(0)
    expect(screen.queryByRole('button', { name: 'Qiymətləri yenilə' })).toBeNull()
  })

  it('says a price could not be read and still saves the typed one', async () => {
    const { sent } = api({
      [`GET ${pricesOf('satis')}`]: () => json(500, { title: 'Boom' }),
      'POST /api/sales/orders': () => json(201, order()),
    })
    newOrder()
    await ready()
    fireEvent.click(button('Müştəri'))
    choose('p-1')

    await screen.findByText(/^Qiymət oxunmadı:/)
    setPrice('11')
    fireEvent.click(button('Yadda saxla'))
    await waitFor(() => expect(sent('POST', '/api/sales/orders')).toHaveLength(1))
    expect(sent('POST', '/api/sales/orders')[0].body).toMatchObject({ priceListId: 'satis', lines: [{ unitPrice: '11' }] })
  })

  it('sends the chosen list with a new invoice', async () => {
    const { sent } = api({ 'POST /api/sales/invoices': () => json(201, stored(named)) })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)
    await ready()
    chooseList('topdan')
    fireEvent.click(button('Müştəri'))
    fireEvent.change(screen.getByRole('combobox', { name: 'Anbar' }), { target: { value: 'Əsas' } })
    fireEvent.click(await screen.findByRole('option', { name: 'Əsas anbar' }))
    choose('p-1')
    await waitFor(() => expect(price().value).toBe('7,20'))

    fireEvent.click(button('Yadda saxla'))
    await waitFor(() => expect(sent('POST', '/api/sales/invoices')).toHaveLength(1))
    expect(sent('POST', '/api/sales/invoices')[0].body).toMatchObject({ priceListId: 'topdan' })
  })
})

describe('the saved text and the choice rule', () => {
  it('sets the list in the saved text whichever arrives first, it or the date', () => {
    const saved = JSON.stringify({ lines: [] })
    expect(withPriceList(saved, 'satis')).toBe(JSON.stringify({ lines: [], priceListId: 'satis' }))
    expect(withPriceList(withPriceList(saved, 'satis'), '')).toBe(saved)
  })

  it('does not look up a price over a typed one on a line’s first product', () => {
    expect(choiceOf({ ...blankLine(), unitPrice: '11' }, 'p-1', true)).toEqual({ patch: { lastProductId: 'p-1' }, ask: false })
  })
})
