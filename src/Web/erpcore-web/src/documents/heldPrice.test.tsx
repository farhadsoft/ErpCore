import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'
import { json, line, preview, stored, stubApi, wrap } from './testing'

/* A seller without the right to change prices (GH #841): the list prices every line, and the form says why and what to do. */

const session = vi.hoisted(() => ({ permissions: ['sales.read', 'sales.write'] }))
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
      <button type="button" aria-label={ariaLabel} onClick={() => onChange('c-2', 'Başqa Müştəri')}>
        {value}
      </button>
    ),
}))

beforeEach(() => {
  session.permissions = ['sales.read', 'sales.write']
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

const RULE = 'GET /api/sales/price-rule'
const today = new Date().toISOString().slice(0, 10)

/** Satış has a price for A and B, Topdan for A alone; nobody has one for C. */
const api = (answers: Parameters<typeof stubApi>[0] = {}) =>
  stubApi({
    [RULE]: () => json(200, { rule: 'list' }),
    [`GET ${LISTS}`]: () => json(200, lists),
    [`GET ${pricesOf('satis')}`]: () => answer(['p-1', '8.5'], ['p-2', '38']),
    [`GET ${pricesOf('topdan')}`]: () => answer(['p-1', '7.2']),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    ...answers,
  })

const newOrder = () => wrap(<OrderForm id={null} onClose={() => undefined} onOpenInvoice={() => undefined} />)
const openInvoice = () => wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
/** A draft kept at today's price of the list it names, unless the patch says otherwise. */
const draft = (patch: Parameters<typeof stored>[0] = {}) =>
  stored({ issueDate: today, saleDate: today, priceListId: 'satis', priceListName: 'Satış', lines: [{ ...line, unitPrice: '8.50' }], ...patch })
const withDraft = (patch: Parameters<typeof stored>[0] = {}, answers: Parameters<typeof stubApi>[0] = {}) =>
  api({ 'GET /api/sales/invoices/i-1': () => json(200, draft(patch)), ...answers })

const date = () => screen.getByLabelText<HTMLInputElement>('Tarix')
const price = (n = 1) => screen.getByRole<HTMLInputElement>('textbox', { name: `Qiymət ${n}` })
const discount = (n = 1) => screen.getByRole<HTMLInputElement>('textbox', { name: `Endirim (%) ${n}` })
const choose = (productId: string, n = 1) =>
  fireEvent.change(screen.getByRole('combobox', { name: `Məhsul ${n}` }), { target: { value: productId } })
const button = (name: string) => screen.getByRole('button', { name })
const locked = () => screen.findByText(/^Qiymət, endirim və qiymət növü yalnız oxunur/)
const said = (text: string | RegExp) => screen.findByText(text)
const OLD = /^Saxlanmış qiymətlər qalır/

describe('a new document of a seller held to the list', () => {
  it.each(['order', 'invoice'])('takes the price of the default list and lets nobody type another (%s)', async (kind) => {
    api()
    if (kind === 'order') newOrder()
    else wrap(<InvoiceForm id={null} onClose={() => undefined} />)

    expect((await locked()).textContent).toContain('«Qiymət redaktoru» rolu lazımdır; onu Administrator verir.')
    const list = screen.getByRole<HTMLInputElement>('textbox', { name: 'Qiymət növü' })
    expect([list.value, list.readOnly]).toEqual(['Satış', true])
    expect(screen.queryByRole('combobox', { name: 'Qiymət növü' })).toBeNull()

    choose('p-1')
    await waitFor(() => expect(price().value).toBe('8,50'))
    expect([price().readOnly, discount().readOnly, discount().value]).toEqual([true, true, '0'])
    choose('p-2')
    await waitFor(() => expect(price().value).toBe('38,00'))
  })

  it('prices a second line of the same product added before the first answer', async () => {
    const waiting: (() => void)[] = []
    api({
      [`GET ${pricesOf('satis')}`]: () => new Promise<Response>((resolve) => waiting.push(() => resolve(answer(['p-1', '8.5'])))),
    })
    newOrder()
    await locked()
    choose('p-1')
    await waitFor(() => expect(waiting).toHaveLength(1))
    fireEvent.click(button('Sətir əlavə et'))
    choose('p-1', 2)
    await act(async () => waiting.forEach((release) => release()))
    await act(async () => waiting.forEach((release) => release()))

    await waitFor(() => expect([price(1).value, price(2).value]).toEqual(['8,50', '8,50']))
  })

  it('says why on a press on the price, until Esc', async () => {
    api()
    newOrder()
    await locked()

    fireEvent.click(price())
    expect(screen.getByText('Qiyməti dəyişmək üçün «Qiymət redaktoru» rolu lazımdır.')).toBeTruthy()
    fireEvent.keyDown(window, { key: 'Escape' })
    expect(screen.queryByText('Qiyməti dəyişmək üçün «Qiymət redaktoru» rolu lazımdır.')).toBeNull()
  })

  it('names the line without a price and what to do, and does not save it', async () => {
    const { sent } = api()
    newOrder()
    await locked()
    choose('p-9')

    const words = 'Sətir 1 (p-9): «Satış» üzrə qiymət yoxdur. Administratordan qiyməti əlavə etməsini istəyin və ya sətri silin.'
    expect(await said(words)).toBeTruthy()
    expect(price().value).toBe('')
    fireEvent.click(button('Yadda saxla'))
    await waitFor(() => expect(screen.getAllByText((_, node) => node?.getAttribute('role') === 'alert' && !!node.textContent?.includes(words))).toHaveLength(1))
    expect(screen.queryByText(/Qiymət \(sətir 1\)/)).toBeNull()
    // The sentence is a line of the box (GH #822), and it goes to what this member can change: the product.
    ;(document.activeElement as HTMLElement).blur()
    const link = screen.getByRole('button', { name: words })
    // The field is described by the line of the box: `aria-describedby` splits at a space, so the id has none.
    expect(link.id).not.toContain(' ')
    expect(screen.getByRole('combobox', { name: 'Məhsul 1' }).getAttribute('aria-describedby')?.split(' ')).toContain(link.id)
    fireEvent.click(link)
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('combobox', { name: 'Məhsul 1' })))
    expect(sent('POST', '/api/sales/orders')).toHaveLength(0)
  })

  it('says that the company has no price list', async () => {
    api({ [`GET ${LISTS}`]: () => json(200, []) })
    newOrder()
    expect(await said(/^Qiymət və endirim yalnız oxunur/)).toBeTruthy()
    choose('p-1')

    expect(await said(/^Sətir 1 \(p-1\): şirkətdə qiymət növü yoxdur/)).toBeTruthy()
  })

  it('offers to read a price again that was not read', async () => {
    let down = true
    api({ [`GET ${pricesOf('satis')}`]: () => (down ? json(503, { title: 'down' }) : answer(['p-1', '8.5'])) })
    newOrder()
    await locked()
    choose('p-1')

    expect(await said('Qiymət oxunmadı. Qiyməti olmayan sətir yadda saxlanmır.')).toBeTruthy()
    down = false
    fireEvent.click(button('Yenidən cəhd et'))
    await waitFor(() => expect(price().value).toBe('8,50'))
    expect(screen.queryByText(/^Qiymət oxunmadı/)).toBeNull()
  })

  it('keeps the prices closed while it is not known whether the seller is held', async () => {
    let down = true
    api({ [RULE]: () => (down ? json(503, { title: 'down' }) : json(200, { rule: 'limit' })) })
    newOrder()

    expect(await said(/^Qiymət oxunmadı/)).toBeTruthy()
    expect(price().readOnly).toBe(true)
    down = false
    fireEvent.click(button('Yenidən cəhd et'))
    await waitFor(() => expect(price().readOnly).toBe(false))
  })
})

describe('who is not held to the list', () => {
  it.each([['sales.price.edit'], ['sales.price.override'], ['*']])('%s types prices, and the rule is not asked', async (right) => {
    session.permissions = right === '*' ? ['*'] : ['sales.read', 'sales.write', right]
    const { calls } = api()
    newOrder()
    await screen.findByRole('combobox', { name: 'Qiymət növü' })

    expect(price().readOnly).toBe(false)
    expect(screen.queryByText(/yalnız oxunur/)).toBeNull()
    expect(calls.filter((call) => call.path === '/api/sales/price-rule')).toHaveLength(0)
  })

  it('a member with a selling limit types prices', async () => {
    api({ [RULE]: () => json(200, { rule: 'limit' }) })
    newOrder()

    await waitFor(() => expect(price().readOnly).toBe(false))
    expect(await screen.findByRole('combobox', { name: 'Qiymət növü' })).toBeTruthy()
  })
})

describe('the price lists offered to a member with a selling limit', () => {
  const three = [...lists, { id: 'aksiya', name: 'Aksiya', isDefault: false, currency: 'AZN' }]
  const limited = { [RULE]: () => json(200, { rule: 'limit', priceListId: 'topdan' }), [`GET ${LISTS}`]: () => json(200, three) }
  const offered = async () => {
    const field = await screen.findByRole<HTMLSelectElement>('combobox', { name: 'Qiymət növü' })
    return [...field.options].map((option) => option.value)
  }

  it('are their own and the default one', async () => {
    api(limited)
    newOrder()

    expect(await offered()).toEqual(['', 'topdan', 'satis'])
  })

  it('keep the one on the document after another was chosen, until the buyer changes', async () => {
    withDraft({ priceListId: 'aksiya', priceListName: 'Aksiya' }, limited)
    openInvoice()
    expect(await offered()).toEqual(['', 'topdan', 'satis', 'aksiya'])

    fireEvent.change(screen.getByRole('combobox', { name: 'Qiymət növü' }), { target: { value: 'satis' } })
    expect(await offered()).toEqual(['', 'topdan', 'satis', 'aksiya'])
    fireEvent.click(button('Müştəri'))
    expect(await offered()).toEqual(['', 'topdan', 'satis'])
  })

  it('take the place of the saved one when the buyer changes, and the typed prices stay', async () => {
    withDraft({ priceListId: 'aksiya', priceListName: 'Aksiya' }, limited)
    openInvoice()
    await offered()
    const field = () => screen.getByRole<HTMLSelectElement>('combobox', { name: 'Qiymət növü' })
    expect(field().value).toBe('aksiya')

    fireEvent.click(button('Müştəri'))
    await waitFor(() => expect(field().value).toBe('topdan'))
    expect(await offered()).toEqual(['', 'topdan', 'satis'])
    expect(price().value).toBe('8,50')
  })

  it('take the place of another one on a copy: the default when none is their own', async () => {
    withDraft(
      { priceListId: 'aksiya', priceListName: 'Aksiya' },
      { ...limited, [RULE]: () => json(200, { rule: 'limit', priceListId: null }) },
    )
    wrap(<InvoiceForm id={null} copyOf="i-1" onClose={() => undefined} />)
    await offered()

    await waitFor(() => expect(screen.getByRole<HTMLSelectElement>('combobox', { name: 'Qiymət növü' }).value).toBe('satis'))
    expect(price().value).toBe('8,50')
  })

  it('are all of them for a price editor with a limit', async () => {
    session.permissions = ['sales.read', 'sales.write', 'sales.price.edit']
    api(limited)
    newOrder()

    expect(await offered()).toEqual(['', 'topdan', 'satis', 'aksiya'])
  })
})

describe('a stored draft of a seller held to the list', () => {
  it('says nothing while its prices are those of today', async () => {
    const { sent } = withDraft()
    openInvoice()
    await locked()
    await waitFor(() => expect(sent('GET', pricesOf('satis')).length).toBeGreaterThan(0))

    expect(price().value).toBe('8,50')
    expect(screen.queryByText(OLD)).toBeNull()
  })

  it('keeps an older price, shows the one of today and takes it on request', async () => {
    withDraft({ lines: [{ ...line, unitPrice: '10.00', discountPercent: '5' }] })
    openInvoice()

    expect(await said(OLD)).toBeTruthy()
    expect(await said('«Satış» indi: 8,50')).toBeTruthy()
    expect([price().value, discount().value]).toEqual(['10,00', '5'])
    fireEvent.click(button('Qiymətləri yenilə'))
    await waitFor(() => expect(price().value).toBe('8,50'))
    expect(discount().value).toBe('0')
    expect(screen.queryByText(OLD)).toBeNull()
  })

  it('of an earlier day moves to today with its update', async () => {
    withDraft({ issueDate: '2026-01-05', saleDate: '2026-01-05' })
    openInvoice()

    expect(await said(OLD)).toBeTruthy()
    fireEvent.click(button('Qiymətləri yenilə'))
    await waitFor(() => expect(date().value).toBe(today))
    await waitFor(() => expect(price().value).toBe('8,50'))
  })

  it('takes the default list with another customer, and says so', async () => {
    withDraft({ priceListId: 'topdan', priceListName: 'Topdan', lines: [{ ...line, unitPrice: '7.20' }] })
    openInvoice()
    await locked()
    fireEvent.click(button('Müştəri'))

    expect(await said('Müştəri dəyişdi: qiymət növü «Topdan» əvəzinə «Satış» oldu, qiymətlər yeniləndi.')).toBeTruthy()
    await waitFor(() => expect(price().value).toBe('8,50'))
  })

  it('reads the prices of another date, and offers to come back to today', async () => {
    const { sent } = withDraft()
    openInvoice()
    await locked()
    fireEvent.change(date(), { target: { value: '2026-12-01' } })

    expect(await said(/^Tarix dəyişdi: qiymətlər 01\.12\.2026 tarixinə görə yeniləndi/)).toBeTruthy()
    await waitFor(() => expect(sent('GET', pricesOf('satis')).at(-1)!.query.get('on')).toBe('2026-12-01'))
    fireEvent.click(button('Tarixi bu günə qoy'))
    await waitFor(() => expect(date().value).toBe(today))
    expect(screen.queryByText(/^Tarix dəyişdi/)).toBeNull()
  })

  it('without a list takes the default one when a line is added', async () => {
    withDraft({ priceListId: null, priceListName: null, lines: [{ ...line, unitPrice: '10.00' }] })
    openInvoice()
    await said(/^Qiymət və endirim yalnız oxunur/)
    fireEvent.click(button('Sətir əlavə et'))
    choose('p-2', 2)

    expect(await said(/^Sətir əlavə edildi: bütün sətirlərin qiyməti «Satış» üzrə yeniləndi/)).toBeTruthy()
    await waitFor(() => expect([price(1).value, price(2).value]).toEqual(['8,50', '38,00']))
  })
})

it('a copy takes the prices of today from the default list, without a discount', async () => {
  withDraft({ issueDate: '2026-01-05', priceListId: 'topdan', priceListName: 'Topdan', lines: [{ ...line, unitPrice: '7.20', discountPercent: '5' }] })
  wrap(<InvoiceForm id={null} copyOf="i-1" onClose={() => undefined} />)

  expect(await said('Surət: qiymətlər bu gün üçün «Satış» üzrə yazıldı, endirim 0% oldu.')).toBeTruthy()
  await waitFor(() => expect(price().value).toBe('8,50'))
  expect([discount().value, date().value]).toEqual(['0', today])
})
