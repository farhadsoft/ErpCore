import { renderHook } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { describe, expect, it } from 'vitest'
import { useFailureText } from '../documents/useFailureText'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { priceOf, readProblem } from '../metadata/api'
import { DisplayFormatProvider } from './displayFormat'
import type { DisplayFormat } from './format'
import { presetOf } from './presets'

/* The refusals a price rule answers with (GH #841): the sentence carries the facts the server sent, and only those. */

const catalogs = { az, en, uk, pl }

const CHANGE = {
  code: 'sales.price_change_not_allowed' as const,
  productCode: 'P-1',
  productName: 'Yağ filtri',
  listName: 'Satış',
  listPrice: '8.5',
}
const MISSING = { code: 'sales.price_not_in_list' as const, productCode: 'P-1', productName: 'Yağ filtri', listName: 'Satış', on: '2026-12-22' }
const DATE = { code: 'sales.price_date_not_allowed' as const, from: '2026-12-22', to: '2026-12-23' }
const CODES = [
  CHANGE.code,
  MISSING.code,
  DATE.code,
  'sales.discount_change_not_allowed',
  'sales.price_list_missing',
] as const

/** What the form shows for an answer with this body, read the way every API file reads it. */
async function said(body: object, locale: keyof typeof catalogs = 'en', company: DisplayFormat | null = null): Promise<string> {
  const response = new Response(JSON.stringify({ title: 'English title from the server.', ...body }), {
    status: 409,
    headers: { 'Content-Type': 'application/problem+json' },
  })
  const problem = await readProblem(response)
  const wrapper = ({ children }: { children: ReactNode }) => (
    <IntlProvider locale={locale} messages={catalogs[locale]} defaultLocale="en">
      <DisplayFormatProvider companyFormat={company}>{children}</DisplayFormatProvider>
    </IntlProvider>
  )
  return renderHook(() => useFailureText(), { wrapper }).result.current(problem).text
}

const BELOW = { code: 'sales.price_below_minimum' as const, productName: 'Yağ filtri', lowestPrice: '7.125' }

describe('a price refusal in the app language', () => {
  it('says the product and the lowest price a limited member may sell it at, with every decimal', async () => {
    const two: DisplayFormat = { ...presetOf('az'), money: { ...presetOf('az').money, decimals: 2 } }

    expect(await said(BELOW, 'az', two)).toBe('«Yağ filtri» üçün ən aşağı qiymətiniz: 7,125.')
    expect(await said(BELOW)).toBe('Your lowest price for “Yağ filtri” is 7.125.')
    // Without the price the plain sentence stands.
    expect(await said({ ...BELOW, lowestPrice: undefined })).toBe(en['refusal.sales.price_below_minimum'])
  })

  it('says which product, price list and price, in en and az', async () => {
    expect(await said(CHANGE)).toBe('You cannot change prices. The price of "Yağ filtri" in the price list "Satış" is 8.50.')
    expect(await said(CHANGE, 'az')).toBe('Qiymətləri dəyişə bilməzsiniz. «Yağ filtri» üçün «Satış» qiyməti: 8,50.')
  })

  it('shows every decimal of a unit price, also when the company rounds money to two', async () => {
    const two: DisplayFormat = { ...presetOf('az'), money: { ...presetOf('az').money, decimals: 2 } }

    expect(await said({ ...CHANGE, listPrice: '1234.56789' }, 'az', two)).toContain(': 1\u00a0234,56789.')
    expect(await said(CHANGE, 'az', two)).toContain(': 8,50.')
  })

  it('says which date has no price, in the company date format', async () => {
    expect(await said(MISSING)).toContain('has no price for "Yağ filtri" (P-1) on 2026-12-22.')
    expect(await said(MISSING, 'az')).toContain('«Satış» qiymət növündə 22.12.2026 tarixinə «Yağ filtri» (P-1) üçün qiymət yoxdur.')
  })

  it('names both dates of a range, and one date when they are the same', async () => {
    expect(await said(DATE)).toBe('To add or change a line, the document date must be from 2026-12-22 to 2026-12-23.')
    expect(await said({ ...DATE, to: DATE.from })).toBe(
      'Your prices are limited, so the document date must be 2026-12-22. Change the date.',
    )
  })

  it('says the date the document carries, and the product code of a price too low (decision 174)', async () => {
    const today = { ...DATE, to: DATE.from, date: '2026-12-20' }

    expect(await said(today)).toBe(
      'Your prices are limited, so the document date must be 2026-12-22, not 2026-12-20. Change the date.',
    )
    expect(await said(today, 'az')).toContain('sənədin tarixi 22.12.2026 olmalıdır, 20.12.2026 yox.')
    expect(await said({ ...BELOW, productCode: 'P-1' })).toBe('Your lowest price for “Yağ filtri” (P-1) is 7.125.')
    for (const locale of ['uk', 'pl'] as const) {
      expect(await said(today, locale), locale).not.toMatch(/[{}]/)
    }
  })

  it.each(['az', 'en', 'uk', 'pl'] as const)('says all five codes in %s, never the server title or an empty placeholder', async (locale) => {
    for (const code of CODES) {
      const sentence = await said({ code }, locale)
      expect(sentence, code).toBe(catalogs[locale][`refusal.${code}`])
      expect(sentence, code).not.toMatch(/[{}]|English|faiz|sələm|interest/)
    }
  })

  it.each([
    ['a number for a name', { ...CHANGE, productName: 5 }],
    ['a missing price list', { ...CHANGE, listName: undefined }],
    ['an empty name', { ...CHANGE, productName: '' }],
    ['a name longer than any the server stores', { ...CHANGE, productName: 'x'.repeat(401) }],
    ['a code longer than any', { ...CHANGE, productCode: 'x'.repeat(129) }],
    ['a list name longer than any', { ...CHANGE, listName: 'x'.repeat(201) }],
    ['a price that is not a decimal', { ...CHANGE, listPrice: '8,50 AZN' }],
    ['an endless price', { ...CHANGE, listPrice: '9'.repeat(41) }],
    ['a date in another format', { ...MISSING, on: '22.12.2026' }],
    ['an instant for a date', { ...DATE, from: '2026-12-22T00:00:00Z' }],
    ['a date that is an object', { ...DATE, to: { at: 1 } }],
  ])('keeps the sentence without facts for %s', async (_name, body) => {
    expect(await said(body)).toBe(en[`refusal.${body.code as (typeof CODES)[number]}`])
  })

  it('takes a name as long as the server stores one, markup included, and shows it as text', async () => {
    // 200 characters that JavaScript counts twice.
    const long = '🔧'.repeat(200)
    expect(await said({ ...CHANGE, productName: long, productCode: 'c'.repeat(64), listName: 'l'.repeat(100) })).toContain(long)
    const markup = 'Tube <20 mm> <img src=x onerror=alert(1)> {price}'
    expect(await said({ ...CHANGE, productName: markup })).toContain(`The price of "${markup}" in the price list`)
  })

  it('reads the facts only for the codes that have them', () => {
    expect(priceOf({ ...CHANGE, code: 'sales.lines_invalid' })).toBeUndefined()
    expect(priceOf(null)).toBeUndefined()
    expect(priceOf(CHANGE)).toEqual(CHANGE)
    expect(priceOf({ ...DATE, extra: 'no' })).toEqual(DATE)
  })
})

describe('a counter sale refusal in the app language', () => {
  const NAME = 'Nizami satışı'

  it('names the retail buyer, and keeps the plain sentence without a name', async () => {
    for (const code of ['sales.retail_buyer_other_shop', 'sales.retail_buyer_not_offered', 'payments.retail_buyer_no_debt'] as const) {
      for (const locale of ['az', 'en', 'uk', 'pl'] as const) {
        expect(await said({ code, customerName: NAME }, locale), `${code} ${locale}`).toContain(NAME)
        expect(await said({ code }, locale), `${code} ${locale}`).toBe(catalogs[locale][`refusal.${code}`])
      }
    }
  })

  it('says which days a payment may carry, or the one day there is', async () => {
    const code = 'sales.retail_payment_date_invalid'

    expect(await said({ code, from: '2026-12-20', to: '2026-12-26' })).toMatch(/^Choose a payment date from .*20.* to .*26.*: /)
    expect(await said({ code, from: '2026-12-26', to: '2026-12-26' })).toMatch(/^The payment date must be .*26.*: the invoice is dated today\.$/)
  })

  it('says what the retail buyer’s invoice still owes', async () => {
    expect(await said({ code: 'payments.retail_buyer_full_amount_required', owed: '12.75' })).toContain('take all it still owes, 12.75.')
  })
})

