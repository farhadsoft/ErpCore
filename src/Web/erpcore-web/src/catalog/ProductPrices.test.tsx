import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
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
  setPrice: vi.fn(),
}))

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ProductPrices productId="p-1" />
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
