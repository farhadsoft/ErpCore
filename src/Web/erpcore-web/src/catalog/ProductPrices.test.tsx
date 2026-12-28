import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { priceFaultsOf, ProblemError } from '../metadata/api'
import { ProductPrices } from './ProductPrices'

vi.setConfig({ testTimeout: 15_000 })

const permissions = { current: ['catalog.read', 'catalog.write', 'catalog.prices.post'] }

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-1', permissions: permissions.current } }),
}))

vi.mock('../today', () => ({
  useCompanyDate: () => ({ today: '2026-12-24', error: null, retry: () => undefined }),
}))

vi.mock('./prices', () => ({
  readProductPrices: async () => ({ lists: [{ id: 'l-1', name: 'Satış', isDefault: true, currency: 'AZN' }], prices: [] }),
  readPriceHistory: async (_: string, offset: number) => history.read(offset),
  setPrice: async () => setPrice.answer(),
  HISTORY_PAGE: 50,
}))
vi.mock('../journal/useMemberNames', () => ({ useMemberNames: () => new Map([['u-2', 'anar@example.com']]) }))

type History = { total: number; rows: object[] }
const history: { read: (offset: number) => History } = { read: () => ({ total: 0, rows: [] }) }
const setPrice: { answer: () => void } = { answer: () => undefined }

function show(openItem?: (section: string, item: string, record?: string) => void) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ProductPrices productId="p-1" openItem={openItem} />
    </IntlProvider>,
  )
}

const addButton = () => screen.queryByRole('button', { name: new RegExp(az['product.price.add']) })

describe('a price on the product card needs catalog.prices.post (GH #775 PR B1)', () => {
  afterEach(() => {
    cleanup()
    permissions.current = ['catalog.read', 'catalog.write', 'catalog.prices.post']
  })

  it('offers the button and opens the dialog on Insert with the permission', async () => {
    show()
    expect(await screen.findByRole('button', { name: new RegExp(az['product.price.add']) })).toBeTruthy()
    fireEvent.keyDown(window, { key: 'Insert' })
    expect(await screen.findByRole('dialog')).toBeTruthy()
  })

  it('shows no button and does nothing on Insert without the permission, even with catalog.write', async () => {
    permissions.current = ['catalog.read', 'catalog.write']
    show()
    await screen.findByRole('heading', { name: new RegExp(az['product.prices']) })
    await screen.findByText(az['product.price.none'])
    expect(addButton()).toBeNull()
    fireEvent.keyDown(window, { key: 'Insert' })
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})

describe('the note on the product card says what a price means (ERPCO-700)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const answer = (isVatPayer: boolean) =>
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ today: '2026-12-25', isVatPayer, since: null, nextChange: null }))))

  it('is what the buyer pays for a company that is not a VAT payer', async () => {
    answer(false)
    show()
    expect(await screen.findByText('Hər qiymət növü üzrə bu gün qüvvədə olan qiymət. Qiymət alıcının ödədiyi qiymətdir.')).toBeTruthy()
  })

  it('stays "without VAT" for a payer', async () => {
    answer(true)
    show()
    await screen.findByText(az['product.price.none'])
    expect(screen.getByText(az['product.price.note'])).toBeTruthy()
  })
})

const row = (extra: object = {}) => ({
  kind: 'document',
  documentId: 'd-2',
  number: 'PRS/2026/0002',
  status: 'posted',
  validFrom: '2026-12-20',
  setAt: '2026-12-19T08:30:00Z',
  setBy: 'u-2',
  prices: [{ priceListId: 'l-1', price: '12.5', inForce: true }],
  ...extra,
})

describe('the price history on the product card (decision 172)', () => {
  afterEach(() => {
    cleanup()
    permissions.current = ['catalog.read', 'catalog.write', 'catalog.prices.post']
    history.read = () => ({ total: 0, rows: [] })
    setPrice.answer = () => undefined
  })

  const table = async () => within((await screen.findByRole('heading', { name: /^Qiymət tarixçəsi/ })).closest('section')!)
  const texts = (line: HTMLElement) => within(line).getAllByRole('cell').map((cell) => cell.textContent)

  it('shows documents and card prices, what is in force and what was unposted', async () => {
    history.read = () => ({
      total: 3,
      rows: [
        row(),
        row({ documentId: 'd-1', number: 'PRS/2026/0001', status: 'unposted', prices: [{ priceListId: 'l-1', price: '11', inForce: false }] }),
        row({ kind: 'card', documentId: null, number: null, status: null, setAt: null, setBy: null, prices: [] }),
      ],
    })
    const openItem = vi.fn()
    show(openItem)

    const shown = await table()
    expect(shown.getByRole('heading').textContent).toBe('Qiymət tarixçəsi (3)')
    const [, first, second, third] = shown.getAllByRole('row')
    expect(texts(first)[0]).toBe('20.12.2026')
    // A phone's card has no header row: the date takes its name from here.
    expect(within(first).getAllByRole('cell')[0].getAttribute('data-label')).toBe('Qüvvədədir')
    expect(texts(first).slice(2)).toEqual(['PRS/2026/0002', '12,50 qüvvədə olan', 'anar@example.com'])
    expect(texts(second).slice(2, 4)).toEqual(['PRS/2026/0001 Ləğv edilib', '11,00'])
    expect(second.className).toBe('muted')
    const dash = az['sales.missing']
    expect(texts(third).slice(1)).toEqual([dash, 'Məhsul kartı', dash, dash])

    fireEvent.click(shown.getByRole('button', { name: 'PRS/2026/0002' }))
    expect(openItem).toHaveBeenCalledWith('sales', 'sales.priceSetting', 'd-2')
  })

  it('shows a number as text to a member who cannot open the documents', async () => {
    permissions.current = ['catalog.read']
    history.read = () => ({ total: 1, rows: [row()] })
    show(vi.fn())

    const shown = await table()
    expect(shown.getByText('PRS/2026/0002')).toBeTruthy()
    expect(shown.queryByRole('button')).toBeNull()
  })

  it('reads the next page', async () => {
    const offsets: number[] = []
    history.read = (offset) => {
      offsets.push(offset)
      return { total: 51, rows: offset === 0 ? Array.from({ length: 50 }, () => row()) : [row({ number: 'PRS/2025/0001' })] }
    }
    show()

    const shown = await table()
    fireEvent.click(shown.getByRole('button', { name: new RegExp(az['records.pager.next']) }))

    await waitFor(() => expect(shown.getByText('PRS/2025/0001')).toBeTruthy())
    expect(offsets).toEqual([0, 50])
  })

  it('says when it could not be read and reads again, with the prices still shown', async () => {
    let reads = 0
    history.read = () => {
      reads += 1
      if (reads === 1) throw new Error('offline')
      return { total: 1, rows: [row()] }
    }
    show()

    const failed = await screen.findByRole('alert')
    expect(screen.getByText(az['product.price.none'])).toBeTruthy()
    fireEvent.click(within(failed).getByRole('button', { name: az['record.reload'] }))

    expect(await screen.findByText('PRS/2026/0002')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('names the document that already set the price, and leads to it', async () => {
    setPrice.answer = () => {
      const body = {
        faults: [
          {
            kind: 'already_set',
            productCode: 'M-1',
            productName: 'Süd 1 L',
            priceListId: 'l-1',
            priceListName: 'Satış',
            date: '2026-12-24',
            setPrice: '9.5',
            documentId: 'd-9',
            documentNumber: 'PRS/2026/0009',
            fix: 'document',
          },
        ],
      }
      const none = undefined
      const faults = priceFaultsOf(body)
      throw new ProblemError(409, 'Set.', 'catalog.price_setting.already_set', {}, none, {}, none, none, none, none, none, none, none, faults)
    }
    const openItem = vi.fn()
    show(openItem)
    fireEvent.click(await screen.findByRole('button', { name: new RegExp(az['product.price.add']) }))
    const dialog = within(await screen.findByRole('dialog'))
    fireEvent.change(dialog.getByRole('textbox'), { target: { value: '12' } })
    fireEvent.click(dialog.getByRole('button', { name: new RegExp(az['record.save']) }))

    expect((await dialog.findByRole('alert')).textContent).toBe(
      'Süd 1 L (M-1): Satış qiyməti 24.12.2026 tarixinə artıq qoyulub, 9,50 (PRS/2026/0009). Həmin sənədin təsdiqini ləğv edin.',
    )
    fireEvent.click(dialog.getByRole('button', { name: 'PRS/2026/0009' }))
    expect(openItem).toHaveBeenCalledWith('sales', 'sales.priceSetting', 'd-9')
  })
})
