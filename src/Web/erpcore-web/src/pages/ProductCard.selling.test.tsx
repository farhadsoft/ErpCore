import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { RecordCard } from './RecordCard'


let user = { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] }
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user }) }))

const TODAY = '2026-12-30'
const option = (value: string, name: string) => ({ value, label: { en: name, az: name } })
const definition = {
  name: 'product',
  label: { en: 'Product', az: 'Məhsul' },
  fields: [
    { name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' } },
    { name: 'article', type: 'string', label: { en: 'Article', az: 'Artikul' } },
    { name: 'name', type: 'string', required: true, label: { en: 'Name', az: 'Ad' } },
    { name: 'kind', type: 'enum', required: true, label: { en: 'Kind', az: 'Növ' }, options: [option('goods', 'Mal'), option('service', 'Xidmət')] },
    { name: 'unit', type: 'enum', required: true, label: { en: 'Unit', az: 'Vahid' }, options: [option('KGM', 'Kiloqram'), option('C62', 'Ədəd')] },
  ],
}
const shop = { id: 'w-1', code: 'M1', name: 'Sahil mağazası', isActive: true }
const store = { id: 'w-2', code: 'A1', name: 'Mərkəzi anbar', isActive: true }

type Write = { method: string; path: string; body: Record<string, unknown>; key: string | null }
type Answer = () => Response | Promise<Response>
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const refuse = (code: string, status = 409) => json({ code, title: code }, status)

function stub(over: { warehouses?: unknown[]; country?: string; lists?: unknown[]; product?: Record<string, unknown>; price?: Answer[]; stock?: Answer[] } = {}) {
  const writes: Write[] = []
  let record: { id: string; version: number; data: Record<string, unknown> } = { id: 'p-0', version: 1, data: over.product ?? {} }
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(String(input), 'http://localhost').pathname
      const method = init?.method ?? 'GET'
      if (method !== 'GET') {
        const body = JSON.parse(String(init?.body))
        writes.push({ method, path, body, key: new Headers(init?.headers).get('Idempotency-Key') })
        if (path.endsWith('/items')) return (over.price?.shift() ?? (() => json({})))()
        if (path.endsWith('/opening-stock')) return (over.stock?.shift() ?? (() => json({ documentId: 'd-1', number: 'IQ-1', movements: [] })))()
        record = { id: 'p-1', version: record.version + 1, data: body.data }
        return json(record)
      }
      if (path.endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: TODAY })
      if (path === '/api/identity/company') return json({ countryCode: over.country ?? 'AZ', baseCurrency: 'AZN' })
      if (path === '/api/metadata/entities/product') return json(definition)
      if (path.startsWith('/api/metadata/records/product/')) return json(record)
      if (path === '/api/sales/vat-status') return json({ isVatPayer: false })
      if (path === '/api/inventory/warehouses') return json(over.warehouses ?? [shop, { ...store, isActive: false }])
      if (path === '/api/catalog/price-lists')
        return json(
          over.lists ?? [
            { id: 'l-cost', name: 'Maya', isDefault: true, currency: 'AZN', standardKind: 'cost' },
            { id: 'l-sale', name: 'Satış', isDefault: false, currency: 'AZN' },
          ],
        )
      if (path.endsWith('/price')) return json({ code: 'catalog.price_not_found' }, 404)
      return json({ items: [], rows: [], total: 0, nextCursor: null })
    }),
  )
  return writes
}

const onClose = vi.fn()
const openItem = vi.fn()
const say = (key: keyof typeof az) => az[key]
const box = (name: RegExp | string) => screen.getByLabelText<HTMLInputElement>(name)
const type = (name: RegExp | string, value: string) => fireEvent.change(box(name), { target: { value } })
const press = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }))
const save = () => press(new RegExp(`^${say('product.saveClose')}`))
const answer = (key: 'journal.confirm.yes' | 'journal.confirm.no') =>
  fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: new RegExp(`^${say(key)}`) }))
const PRICE = /^Satış qiyməti/
const COUNT = say('sell.quantity')
const PAID = /^Alış qiyməti/
const paths = (writes: Write[]) => writes.map((write) => write.path)
const PRODUCT = '/api/metadata/records/product'
const ITEMS = '/api/catalog/price-lists/l-sale/items'
const OPENING = '/api/inventory/opening-stock'

async function open(copyOf?: string) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <RecordCard entity="product" id={null} copyOf={copyOf} openItem={openItem} onClose={onClose} onCopy={() => {}} />
    </IntlProvider>,
  )
  await waitFor(() => expect(document.querySelector('form.card-form')).not.toBeNull())
}

/** A tea at 2,50, twenty of them bought at 1,60. */
async function fill() {
  await screen.findByLabelText(PRICE)
  type(/^Ad/, 'Çay')
  type(PRICE, '2,50')
  type(COUNT, '20')
  type(PAID, '1,60')
}

describe('a new product made ready to sell (ERPCO-936)', () => {
  beforeEach(() => {
    user = { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] }
    onClose.mockClear()
    openItem.mockClear()
  })
  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  it('starts as goods in pieces, and saves with the block left empty as before', async () => {
    const writes = stub()
    await open()
    await screen.findByLabelText(PRICE)
    type(/^Ad/, 'Çay')
    save()

    await waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(writes).toHaveLength(1)
    expect(writes[0]).toMatchObject({ path: PRODUCT, body: { data: { name: 'Çay', kind: 'goods', unit: 'C62' } } })
  })

  it('keeps the kind and the unit of the product it copies', async () => {
    stub({ product: { name: 'Quraşdırma', kind: 'service', unit: 'KGM' } })
    await open('p-0')
    await screen.findByLabelText(PRICE)

    expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Xidmət' }).checked).toBe(true)
    expect(box(/^Vahid/).value).toBe('KGM')
    expect(screen.queryByLabelText(COUNT)).toBeNull()
  })

  it('writes the product, then its price today in the selling list, then the opening stock dated today', async () => {
    const writes = stub()
    await open()
    await fill()
    save()
    const question = await screen.findByRole('alertdialog', { name: say('sell.confirm.title') })
    for (const fact of ['Çay', 'Sahil mağazası', '20 Ədəd × 1,60']) expect(within(question).getByText(fact)).toBeTruthy()
    expect(question.textContent!.replace(/\s/g, ' ')).toMatch(/2,50.*32,00/)
    expect(writes).toEqual([])
    answer('journal.confirm.yes')

    await waitFor(() => expect(onClose).toHaveBeenCalledTimes(1))
    expect(paths(writes)).toEqual([PRODUCT, ITEMS, OPENING])
    expect(writes[1].body).toEqual({ productId: 'p-1', unitPrice: '2.50', validFrom: TODAY })
    expect(writes[2].body).toMatchObject({ warehouseId: 'w-1', asOf: TODAY, lines: [{ productId: 'p-1', quantity: '20', unitCost: '1.60' }] })
    expect(writes[2].key).toBeTruthy()
  })

  it('saves nothing on No, and keeps what was typed', async () => {
    const writes = stub()
    await open()
    await fill()
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.no')

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes).toEqual([])
    expect(box(COUNT).value).toBe('20')
  })

  it('asks nothing for a price alone', async () => {
    const writes = stub()
    await open()
    await screen.findByLabelText(PRICE)
    type(/^Ad/, 'Çay')
    type(PRICE, '2,50')
    save()

    await waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(paths(writes)).toEqual([PRODUCT, ITEMS])
  })

  it.each([
    ['a quantity without what was paid', '', '20', '', say('sell.together.cost')],
    ['what was paid without a quantity', '', '', '1,60', say('sell.together.quantity')],
    ['a price of zero', '0', '', '', say('openingStock.note.positive')],
    ['a cost with five decimals', '', '20', '1,60001', say('openingStock.note.decimals')],
    ['a quantity that is no number', '', 'iyirmi', '1,60', say('record.decimal')],
  ])('does not save %s', async (_, price, quantity, paid, said) => {
    const writes = stub()
    await open()
    await screen.findByLabelText(PRICE)
    type(/^Ad/, 'Çay')
    type(PRICE, price)
    type(COUNT, quantity)
    type(PAID, paid)
    save()

    expect((await screen.findByRole('alert')).textContent).toContain(said)
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes).toEqual([])
  })

  it('takes the stock fields away for a service, and what was typed in them with it', async () => {
    const writes = stub()
    await open()
    await fill()
    fireEvent.click(screen.getByRole('radio', { name: 'Xidmət' }))
    expect(screen.queryByLabelText(COUNT)).toBeNull()
    save()

    await waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(paths(writes)).toEqual([PRODUCT, ITEMS])
  })

  it('asks for the warehouse where there are several', async () => {
    const writes = stub({ warehouses: [shop, store] })
    await open()
    await fill()
    save()
    expect((await screen.findByRole('alert')).textContent).toContain(`${say('form.field.warehouse')}: ${say('validation.required')}`)

    const field = screen.getByRole('combobox', { name: say('form.field.warehouse') })
    fireEvent.focus(field)
    fireEvent.change(field, { target: { value: 'Mərkəzi' } })
    fireEvent.click(await screen.findByRole('option', { name: /Mərkəzi anbar/ }))
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.yes')
    await waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(writes[2].body).toMatchObject({ warehouseId: 'w-2' })
  })

  it.each([
    ['the right to enter opening stock', ['catalog.read', 'catalog.write', 'catalog.prices.post', 'inventory.read'], {}, true],
    ['a country with opening balances', ['*'], { country: 'PL' }, true],
    ['the right to set prices', ['catalog.read', 'catalog.write', 'inventory.read', 'inventory.opening'], {}, false],
  ])('does not offer what needs %s', async (_, granted, over, priced) => {
    user = { ...user, permissions: granted }
    stub(over)
    await open()
    await screen.findByLabelText(priced ? PRICE : COUNT)

    expect(screen.queryByLabelText(PRICE) !== null).toBe(priced)
    expect(screen.queryByLabelText(COUNT) !== null).toBe(!priced)
  })

  it('says the product and the price are saved and the stock is not, and writes only the stock on the next try', async () => {
    const writes = stub({ stock: [() => refuse('inventory.opening_chart_unready')] })
    await open()
    await fill()
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.yes')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('Məhsul və satış qiyməti yadda saxlanıldı: «Çay».')
    expect(alert.textContent).toContain(`Qalıq yazılmadı (20 Ədəd, «Sahil mağazası»): ${say('refusal.inventory.opening_chart_unready')}`)
    expect(alert.textContent).toContain(say('sell.left.where.stock'))
    expect(onClose).not.toHaveBeenCalled()
    fireEvent.click(within(alert).getByRole('button', { name: say('nav.item.openingStock') }))
    expect(openItem).toHaveBeenCalledWith('warehouse', 'warehouse.opening')

    press(say('sell.left.button'))
    await screen.findByText(say('form.saved'))
    expect(screen.queryByRole('alert')).toBeNull()
    expect(paths(writes)).toEqual([PRODUCT, ITEMS, OPENING, OPENING])
  })

  it('stops at a refused price: the stock waits, and both are written on the next try', async () => {
    const writes = stub({ price: [() => refuse('catalog.price_list_not_found', 404)] })
    await open()
    await fill()
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.yes')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('Məhsul yadda saxlanıldı: «Çay».')
    expect(alert.textContent).toMatch(/Satış qiyməti 2,50.* yazılmadı/)
    expect(alert.textContent).toContain('Qalıq hələ yazılmayıb (20 Ədəd, «Sahil mağazası»).')
    expect(paths(writes)).toEqual([PRODUCT, ITEMS])

    press(say('sell.left.button'))
    await screen.findByText(say('form.saved'))
    expect(paths(writes)).toEqual([PRODUCT, ITEMS, ITEMS, OPENING])
  })

  it('does not know after a lost answer, and a second save sends the same stock under the same key, with no second product', async () => {
    const lost = () => Promise.reject(new TypeError('Failed to fetch'))
    const writes = stub({ stock: [lost] })
    await open()
    await fill()
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.yes')
    expect((await screen.findByRole('alert')).textContent).toContain('Qalığın yazılıb-yazılmadığı bilinmir')

    save()
    await waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(writes.map((write) => `${write.method} ${write.path}`)).toEqual([
      `POST ${PRODUCT}`,
      `PUT ${ITEMS}`,
      `POST ${OPENING}`,
      `PUT ${PRODUCT}/p-1`,
      `POST ${OPENING}`,
    ])
    expect(writes[4].key).toBe(writes[2].key)
    expect(writes[4].body).toEqual(writes[2].body)
  })

  it('asks before a card that still has stock to write is closed', async () => {
    stub({ stock: [() => refuse('inventory.opening_chart_unready')] })
    await open()
    await fill()
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.yes')
    await screen.findByRole('alert')

    press(new RegExp(`^${say('product.close')}`))
    expect(screen.getByRole('alertdialog', { name: say('form.leave.confirm') })).toBeTruthy()
    expect(onClose).not.toHaveBeenCalled()
  })

  it('asks before a card that is still writing its price and stock is closed', async () => {
    let arrive: (answer: Response) => void = () => {}
    stub({ stock: [() => new Promise<Response>((resolve) => (arrive = resolve))] })
    await open()
    await fill()
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.yes')
    await waitFor(() => expect(vi.mocked(fetch).mock.calls.some(([path]) => String(path).endsWith('/opening-stock'))).toBe(true))

    press(new RegExp(`^${say('product.close')}`))
    expect(screen.getByRole('alertdialog', { name: say('form.leave.confirm') })).toBeTruthy()
    expect(onClose).not.toHaveBeenCalled()

    arrive(json({ documentId: 'd-1', number: 'IQ-1', movements: [] }))
    await waitFor(() => expect(onClose).toHaveBeenCalledTimes(1))
  })

  /** The selling price was refused; a price of 3 is then added under "Prices" and "Try again" pressed. */
  async function addByHand(list: string, from: string) {
    const writes = stub({ price: [() => refuse('catalog.price_list_not_found', 404)] })
    await open()
    await fill()
    save()
    await screen.findByRole('alertdialog')
    answer('journal.confirm.yes')
    await screen.findByRole('alert')

    fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${say('product.price.add')}`) }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText(say('product.price.list')), { target: { value: list } })
    fireEvent.change(within(dialog).getByLabelText(say('product.price.price')), { target: { value: '3' } })
    fireEvent.change(within(dialog).getByLabelText(say('product.price.from')), { target: { value: from } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${say('record.save')}`) }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    // The page under the window is reachable again a moment after the window has gone.
    const again = await screen.findByRole('button', { name: say('sell.left.button') })
    const told = screen.getByRole('alert').textContent
    fireEvent.click(again)
    await screen.findByText(say('form.saved'))
    return { told, after: writes.slice(2).map((write) => [write.path, write.body.unitPrice ?? null, write.body.validFrom ?? null]) }
  }

  it.each([TODAY, '2026-12-01'])('does not write the waiting price over one added to its list by hand from %s', async (from) => {
    const { told, after } = await addByHand('l-sale', from)

    expect(told).toContain('Məhsul və satış qiyməti yadda saxlanıldı: «Çay».')
    expect(told).not.toContain('2,50')
    expect(told).toContain('Qalıq hələ yazılmayıb (20 Ədəd, «Sahil mağazası»).')
    expect(after).toEqual([
      [ITEMS, '3', from],
      [OPENING, null, null],
    ])
  })

  it.each([
    ['in another list', 'l-cost', TODAY],
    ['from a later date', 'l-sale', '2027-01-15'],
  ])('still writes the waiting price after one added by hand %s', async (_, list, from) => {
    const { told, after } = await addByHand(list, from)

    expect(told).toMatch(/Satış qiyməti 2,50.* yazılmadı/)
    expect(after).toEqual([
      [`/api/catalog/price-lists/${list}/items`, '3', from],
      [ITEMS, '2.50', TODAY],
      [OPENING, null, null],
    ])
  })
})
