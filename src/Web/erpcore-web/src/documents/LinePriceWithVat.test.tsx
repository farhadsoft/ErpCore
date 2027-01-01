import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { DocumentLines, type LineAmounts } from './DocumentLines'
import { blankLine, type LineDraft } from './draft'

vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))

afterEach(cleanup)

/* The price field is without VAT; under it stands what one costs with VAT, the number the product choice shows (decision 197). */

const line = (unitPrice: string, productId = 'p-1'): LineDraft => ({ ...blankLine(), key: 'one', productId, unitPrice })
const at = (vatPercent: string | null) => (): LineAmounts | null =>
  vatPercent === null ? null : { net: '0', vat: '0', gross: '0', vatPercent }

const table = (of: LineDraft, percent: string | null, vatFree = false, readOnly = false) => (
  <DocumentLines lines={[of]} amounts={at(percent)} totals={null} currency="AZN" readOnly={readOnly} vatFree={vatFree} onChange={() => undefined} />
)

const show = (node: ReactNode) =>
  render(node, {
    wrapper: ({ children }) => (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        {children}
      </IntlProvider>
    ),
  })

const under = () => screen.queryByText(/^ƏDV ilə:/)?.textContent ?? null

describe('the price with VAT under the price of a line', () => {
  it('stands under the price field, for one unit and before the discount', () => {
    show(table({ ...line('10.0000'), quantity: '3', discountPercent: '50' }, '18'))

    expect(under()).toBe('ƏDV ilə: 11,80')
    const cell = screen.getByRole('textbox', { name: 'Qiymət 1' }).closest('td')!
    expect(cell.querySelector('.with-vat')!.textContent).toBe('ƏDV ilə: 11,80')
  })

  it.each([
    ['0,75', '18', '0,89'],
    ['0.125', '18', '0,15'],
    ['10,40', '0', '10,40'],
    ['1234.5', '23.00', '1 518,44'],
  ])('is the server’s rounding: %s at %s%% is %s', (price, percent, shown) => {
    show(table(line(price), percent))

    expect(under()?.replace(/\s/g, ' ')).toBe(`ƏDV ilə: ${shown}`)
  })

  it('follows the price as typed while the line is not yet priced again', () => {
    const view = show(table(line('10'), '18'))

    view.rerender(table(line('20'), null))
    expect(under()).toBe('ƏDV ilə: 23,60')

    view.rerender(table(line(''), null))
    expect(under()).toBeNull()
  })

  it('does not take the rate of the product that was on the line before', () => {
    const view = show(table(line('10'), '18'))

    view.rerender(table(line('10', 'p-2'), null))
    expect(under()).toBeNull()
  })

  it('goes with the amounts when the document can no longer be edited (GH #1636)', () => {
    const view = show(table(line('10'), '18'))

    view.rerender(table(line('10'), null, false, true))
    expect(under()).toBeNull()
  })

  it('is not shown by a company that pays no VAT', () => {
    show(table(line('10'), '0', true))

    expect(under()).toBeNull()
  })
})

/* A price the seller cannot type, on a phone: the figure to tell the buyer is the large one (ERPCO-993). */
describe('a locked price of a line', () => {
  const screenIs = (phone: boolean) =>
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)' && phone,
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
  afterEach(() => vi.unstubAllGlobals())

  const locked = (lock: boolean) => (
    <DocumentLines
      lines={[line('10')]}
      amounts={at('18')}
      totals={null}
      currency="AZN"
      readOnly={false}
      priceLock={lock ? { line: null, why: 'Price list' } : null}
      onChange={() => undefined}
    />
  )
  const quantity = () => screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })
  const price = () => screen.getByRole('textbox', { name: 'Qiymət 1' })
  const figure = () => screen.getByText(/^ƏDV ilə:/)
  const largeFirst = () =>
    figure().classList.contains('large') && !!(figure().compareDocumentPosition(price()) & Node.DOCUMENT_POSITION_FOLLOWING)

  it('says the price with VAT large and first on a phone, and Enter after the quantity closes the keyboard', () => {
    screenIs(true)
    show(locked(true))

    expect(largeFirst()).toBe(true)
    expect(quantity().getAttribute('enterkeyhint')).toBe('done')
    quantity().focus()
    fireEvent.keyDown(quantity(), { key: 'Enter' })
    expect(document.activeElement).not.toBe(quantity())
  })

  it.each([
    ['on a computer', false, true],
    ['on a phone, a price that can be typed', true, false],
  ])('is as before %s', (_, phone, lock) => {
    screenIs(phone)
    show(locked(lock))

    expect(largeFirst()).toBe(false)
    expect(quantity().getAttribute('enterkeyhint')).toBeNull()
    quantity().focus()
    fireEvent.keyDown(quantity(), { key: 'Enter' })
    expect(document.activeElement).toBe(quantity())
  })
})
