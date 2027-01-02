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
  'sales.price_list_change_not_allowed',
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

const TILL = { code: 'payments.till_not_enough' as const, shopName: 'Sədərək', amount: '999999.00', currency: 'AZN', available: '137.12' }

describe('a price refusal in the app language', () => {
  it('says what the till holds when the server told it, and only that it is not enough otherwise', async () => {
    const told = await said(TILL, 'az')
    expect(told).toContain('Sədərək: kassada')
    expect(told).toContain('137,12')

    const hidden = await said({ ...TILL, available: undefined }, 'az')
    expect(hidden).toContain('Sədərək: kassada')
    expect(hidden).toContain('yoxdur')
    expect(hidden).not.toContain('137')
  })

  it('adds no digit to the fraction to write, or with 3 money decimals it would be refused again (decision 217)', async () => {
    const three: DisplayFormat = { ...presetOf('az'), money: { ...presetOf('az').money, decimals: 3 } }
    const told = await said({ code: 'payments.amount_mark', typed: '1.250', whole: '1250', fraction: '1.25' }, 'az', three)

    expect(told).toContain(
      az['refusalFacts.payments.amount_mark'].replace('{typed}', '1.250').replace('{whole}', '1250').replace('{fraction}', '1,25'),
    )
    expect(told).not.toContain('1,250')
  })

  it('says the product and the lowest price a limited member may sell it at, with every decimal', async () => {
    const two: DisplayFormat = { ...presetOf('az'), money: { ...presetOf('az').money, decimals: 2 } }

    expect(await said(BELOW, 'az', two)).toBe('«Yağ filtri» üçün ən aşağı qiymətiniz: 7,125.')
    expect(await said(BELOW)).toBe('Your lowest price for “Yağ filtri” is 7.125.')
    // Without the price the plain sentence stands.
    expect(await said({ ...BELOW, lowestPrice: undefined })).toBe(en['refusal.sales.price_below_minimum'])
  })

  it('keeps the one sentence when a listed line is not well formed', async () => {
    const lines = [{ ...BELOW, line: 0 }, { ...MISSING, line: 1 }]
    expect(await said({ ...BELOW, priceLines: lines })).toBe(en['lineRefusal.several'])
    for (const broken of [{ ...MISSING, line: -1 }, { ...MISSING, line: 1, on: 'x' }, null]) {
      expect(await said({ ...BELOW, priceLines: [lines[0], broken] })).toBe('Your lowest price for “Yağ filtri” is 7.125.')
    }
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

  it('names the product whose discount was refused, in every language', async () => {
    const DISCOUNT = { code: 'sales.discount_change_not_allowed', productCode: 'P-1', productName: 'Yağ filtri' }

    expect(await said(DISCOUNT)).toBe('You cannot give a discount: the discount on "Yağ filtri" (P-1) must be 0.')
    for (const locale of ['az', 'uk', 'pl'] as const) {
      const sentence = await said(DISCOUNT, locale)
      expect(sentence, locale).toContain('Yağ filtri')
      expect(sentence, locale).not.toMatch(/[{}]/)
    }
  })

  it('names the price list a seller may use, in every language', async () => {
    const OTHER = { code: 'sales.price_list_change_not_allowed', listName: 'Satış' }

    expect(await said(OTHER)).toContain('another price list: use "Satış".')
    for (const locale of ['az', 'uk', 'pl'] as const) {
      const sentence = await said(OTHER, locale)
      expect(sentence, locale).toContain('Satış')
      expect(sentence, locale).not.toMatch(/[{}]/)
    }
  })

  it('says which date has no price, in the company date format', async () => {
    expect(await said(MISSING)).toContain('has no price for "Yağ filtri" (P-1) on 2026-12-22.')
    expect(await said(MISSING, 'az')).toContain('«Satış» qiymət növündə 22.12.2026 tarixinə «Yağ filtri» (P-1) üçün qiymət yoxdur.')
  })

  it('names both dates of a range, and one date when they are the same', async () => {
    expect(await said(DATE)).toBe('To add or change a line, the document date must be from 2026-12-22 to 2026-12-23.')
    expect(await said({ ...DATE, to: DATE.from })).toBe(
      'To add or change a line, the document date must be 2026-12-22. Change the date.',
    )
  })

  it('says the date the document carries, and the product code of a price too low (decision 174)', async () => {
    const today = { ...DATE, to: DATE.from, date: '2026-12-20' }

    expect(await said(today)).toBe(
      'To add or change a line, the document date must be 2026-12-22, not 2026-12-20. Change the date.',
    )
    expect(await said(today, 'az')).toContain('sənədin tarixi 22.12.2026 olmalıdır, 20.12.2026 yox.')
    expect(await said({ ...BELOW, productCode: 'P-1' })).toBe('Your lowest price for “Yağ filtri” (P-1) is 7.125.')
    for (const locale of ['uk', 'pl'] as const) {
      expect(await said(today, locale), locale).not.toMatch(/[{}]/)
    }
  })

  it.each(['az', 'en', 'uk', 'pl'] as const)('says every code in %s, never the server title or an empty placeholder', async (locale) => {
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
    for (const code of ['sales.retail_buyer_other_shop', 'sales.retail_buyer_not_offered', 'payments.retail_buyer_no_debt', 'payments.retail_buyer_no_advance'] as const) {
      for (const locale of ['az', 'en', 'uk', 'pl'] as const) {
        expect(await said({ code, customerName: NAME }, locale), `${code} ${locale}`).toContain(NAME)
        expect(await said({ code }, locale), `${code} ${locale}`).toBe(catalogs[locale][`refusal.${code}`])
      }
    }
  })

  it('names the switched-off customer of a saved draft and what can be done about it', async () => {
    const code = 'sales.invoice_customer_off'

    expect(await said({ code, customerName: NAME, fromOrder: false })).toBe(
      `“${NAME}” is switched off. Choose another customer and save the draft, or turn “${NAME}” on again and post it.`,
    )
    expect(await said({ code, customerName: NAME, fromOrder: true })).toBe(
      `“${NAME}” is switched off. The invoice keeps the order’s customer: turn “${NAME}” on again, or ask an administrator to, then post it.`,
    )
    for (const locale of ['az', 'en', 'uk', 'pl'] as const) {
      for (const fromOrder of [false, true]) {
        expect(await said({ code, customerName: NAME, fromOrder }, locale), locale).toContain(NAME)
      }
      expect(await said({ code }, locale), locale).toBe(catalogs[locale][`refusal.${code}`])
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

describe('a sales refusal that names what was typed against what is allowed (GH #1446)', () => {
  const az: DisplayFormat = presetOf('az')
  const LATE = { code: 'sales.sale_date_out_of_range', saleDate: '2027-01-28', issueDate: '2026-11-28', latestSaleDate: '2027-01-27' }
  const MONEY = { code: 'sales.price_list_currency', listCurrency: 'EUR', baseCurrency: 'PLN' }

  it('says the sale date, the document date and the latest day allowed, as the company writes dates', async () => {
    const text = await said(LATE, 'en', az)

    expect(text).toContain('28.01.2027')
    expect(text).toContain('28.11.2026')
    expect(text).toContain('27.01.2027')
  })

  it('says the currency of the price list and of the documents', async () => {
    expect(await said(MONEY)).toBe(
      "The chosen price list is in EUR, and the company's documents are in PLN. Choose another price list.",
    )
  })

  it.each(Object.keys(catalogs) as (keyof typeof catalogs)[])('keeps every value in %s', async (locale) => {
    const late = await said(LATE, locale, az)
    const money = await said(MONEY, locale)

    for (const value of ['28.01.2027', '28.11.2026', '27.01.2027']) expect(late).toContain(value)
    for (const value of ['EUR', 'PLN']) expect(money).toContain(value)
  })

  it('says the plain sentence when a value is missing', async () => {
    expect(await said({ ...LATE, latestSaleDate: undefined })).toBe(en['refusal.sales.sale_date_out_of_range'])
    expect(await said({ ...MONEY, listCurrency: '<b>' })).toBe(en['refusal.sales.price_list_currency'])
  })
})

describe('a sales document dated far ahead (ERPCO-1008)', () => {
  const az: DisplayFormat = presetOf('az')
  const FAR = { code: 'sales.date_too_far', latestDate: '2100-12-31', issueDate: '9999-12-31', dueDate: '2101-02-03' }

  it('names every faulty date with its value and the latest day allowed, and no other date', async () => {
    const text = await said(FAR, 'en', az)

    expect(text).toContain('Document date: 31.12.9999 is after the latest date allowed, 31.12.2100.')
    expect(text).toContain('Due date: 03.02.2101 is after')
    expect(text).not.toContain('Sale date')
    expect(text).not.toContain('Order date')
  })

  it.each(Object.keys(catalogs) as (keyof typeof catalogs)[])('keeps every value in %s', async (locale) => {
    const text = await said(FAR, locale, az)

    for (const value of ['31.12.9999', '03.02.2101', '31.12.2100']) expect(text).toContain(value)
  })

  it('says the plain sentence when the latest day is missing', async () => {
    expect(await said({ ...FAR, latestDate: undefined })).toBe(en['refusal.sales.date_too_far'])
  })
})

describe('an account the ledger cannot use (decision 174)', () => {
  const UNKNOWN = { code: 'ledger.account_unknown', account: '543' }

  it('names the account and who can fix it', async () => {
    expect(await said(UNKNOWN)).toBe(
      'Account 543 is not in the chart of accounts or is not active. Ask the accountant to add it or switch it on in the chart of accounts.',
    )
  })

  it.each(Object.keys(catalogs) as (keyof typeof catalogs)[])('keeps the account in %s', async (locale) => {
    expect(await said(UNKNOWN, locale)).toContain('543')
  })

  it('says the plain sentence when the answer names no account', async () => {
    expect(await said({ code: UNKNOWN.code })).toBe(en['refusal.ledger.account_unknown'])
  })
})

describe('a sale refused for its earlier date (GH #889)', () => {
  const GOODS = { productCode: 'P-1', productName: 'Yağ filtri', characteristic: null, issueDate: '2026-12-20', creditNote: false }
  const COUNTED = { ...GOODS, code: 'inventory.sold_before_count', countedOn: '2026-12-22', countedToday: false }
  const OPENED = { ...GOODS, code: 'inventory.sold_before_opening', openedOn: '2026-12-23' }
  const SHORT = {
    ...GOODS,
    code: 'inventory.short_on_date',
    available: '2',
    requested: '5',
    missing: '3',
    onDate: '2026-12-21',
    enoughFrom: '2026-12-24',
    state: null,
    newState: false,
    receiptByDate: true,
  }

  it('names the product, both dates and what to do', async () => {
    expect(await said(COUNTED)).toBe(
      'P-1 Yağ filtri was counted on 2026-12-22, so it cannot leave stock on 2026-12-20. Date the invoice later than the count; today is always allowed.',
    )
    expect(await said({ ...COUNTED, creditNote: true })).toContain('Create a new credit note dated later than the count')
    expect(await said(OPENED)).toBe(
      'P-1 Yağ filtri has opening stock from 2026-12-23, so it cannot leave stock on 2026-12-20. Date the invoice 2026-12-23 or later.',
    )
    expect(await said({ ...OPENED, creditNote: true })).toContain('Create a new credit note dated 2026-12-23 or later')
  })

  it('says what is missing on which day, with every way out', async () => {
    const lead = 'P-1 Yağ filtri: on 2026-12-21 there were 2 in stock, 5 needed, 3 missing. '
    expect(await said(SHORT)).toBe(`${lead}Date the invoice 2026-12-24 or later, or lower the quantity to 2.`)
    expect(await said({ ...SHORT, enoughFrom: null })).toBe(
      `${lead}Lower the quantity to 2, or first enter the missing goods with a receipt dated 2026-12-20 or earlier.`,
    )
    expect(await said({ ...SHORT, available: '0', missing: '5' })).toContain('or remove the line.')
    expect(await said({ ...SHORT, available: '-1', missing: '6', enoughFrom: null })).toContain(
      'First enter the goods with a receipt dated 2026-12-20 or earlier, or remove the line.',
    )
  })

  it('names no receipt date before the start of the records', async () => {
    const early = { ...SHORT, enoughFrom: null, receiptByDate: false }

    expect(await said(early)).toContain(
      'Lower the quantity to 2, or first enter the missing goods with a receipt and date the invoice on its date or later.',
    )
    expect(await said({ ...early, available: '0', missing: '5' })).toContain(
      'First enter the goods with a receipt and date the invoice on its date or later, or remove the line.',
    )
    for (const locale of ['az', 'pl', 'uk'] as const) {
      expect(await said(early, locale)).not.toBe(await said({ ...early, receiptByDate: true }, locale))
    }
  })

  it('names the series and the goods state', async () => {
    const text = await said({ ...SHORT, characteristic: 'L-7', state: 'New', newState: true }, 'az')

    expect(text).toContain('L-7')
    expect(text).toContain(`“${az['settings.inventory.states.new']}”`)
    expect(await said({ ...SHORT, state: 'Zədəli' })).toContain(', state “Zədəli”')
  })

  it('lists every refused line', async () => {
    const dateFaults = [{ ...SHORT, line: 0 }, { ...COUNTED, line: 1 }]

    expect(await said({ ...SHORT, dateFaults })).toBe(en['lineRefusal.several'])
  })

  it.each(Object.keys(catalogs) as (keyof typeof catalogs)[])('keeps every value in %s', async (locale) => {
    for (const creditNote of [false, true]) {
      for (const [body, values] of [
        [COUNTED, ['P-1', 'Yağ filtri', '22.12.2026', '20.12.2026']],
        [OPENED, ['P-1', 'Yağ filtri', '23.12.2026', '20.12.2026']],
      ] as const) {
        const text = await said({ ...body, creditNote }, locale, presetOf('az'))
        for (const value of values) expect(text).toContain(value)
      }
    }
    for (const enoughFrom of ['2026-12-24', null]) {
      const text = await said({ ...SHORT, enoughFrom }, locale, presetOf('az'))
      for (const value of ['P-1', 'Yağ filtri', '21.12.2026', enoughFrom ? '24.12.2026' : '20.12.2026']) expect(text).toContain(value)
    }
  })

  it('names today alone when the goods were counted today', async () => {
    const today = { ...COUNTED, countedToday: true }

    expect(await said(today)).toMatch(/Date the invoice today\.$/)
    expect(await said({ ...today, creditNote: true })).toContain('Create a new credit note dated today and mark')
  })

  it('says the plain sentence when a value is missing', async () => {
    expect(await said({ ...SHORT, onDate: undefined })).toBe(en['refusal.inventory.short_on_date'])
    expect(await said({ ...COUNTED, creditNote: undefined })).toBe(en['refusal.inventory.sold_before_count'])
  })
})

describe('an advance from the old program (decision 227)', () => {
  const facts = { advance: 'AV-17', customer: 'Sahil Market', invoice: 'INV/2026/000007' }
  const BODIES = [
    { code: 'payments.opening_advance_in_use', advance: 'AV-17', customer: 'Sahil Market', invoices: ['INV/2026/000007', 'INV/2026/000009'] },
    { code: 'payments.opening_advance_other_customer', ...facts, invoiceCustomer: 'Tikinti MMC' },
    { code: 'payments.opening_advance_exceeds_left', ...facts, aboveInvoice: false },
    { code: 'payments.opening_advance_exceeds_left', ...facts, aboveInvoice: true },
    { code: 'payments.opening_advance_exceeds_invoice', ...facts, aboveInvoice: true },
  ]

  it.each(Object.keys(catalogs) as (keyof typeof catalogs)[])('names the advance, the customer and the invoices in %s', async (locale) => {
    for (const body of BODIES) {
      const text = await said(body, locale)
      const { code, ...named } = body
      for (const value of Object.values(named).flat()) if (typeof value === 'string') expect(text, code).toContain(value)
      expect(text).not.toMatch(/[{}]/)
    }
  })

  it('says both faults when the amount is above what is left and above what is owed', async () => {
    expect(await said(BODIES[3])).toContain('and more than invoice INV/2026/000007 still owes')
    expect(await said(BODIES[2])).not.toContain('still owes')
  })

  const BACK = { code: 'payments.opening_advance_exceeds_left', advance: 'AV-17', customer: 'Sahil Market' }

  it.each(Object.keys(catalogs) as (keyof typeof catalogs)[])('names the days it was given back, with the invoices it paid, in %s', async (locale) => {
    const used = { ...BODIES[0], invoices: [] as string[], givenBackOn: ['2026-12-21', '2026-12-23'] }
    const days = await said(used, locale, presetOf('az'))
    for (const fact of ['AV-17', 'Sahil Market', '21.12.2026', '23.12.2026']) expect(days).toContain(fact)
    const both = await said({ ...used, invoices: ['INV/2026/000007'] }, locale, presetOf('az'))
    for (const fact of ['INV/2026/000007', '21.12.2026', '23.12.2026']) expect(both).toContain(fact)
    expect(both).not.toMatch(/[{}]/)
  })

  it.each(Object.keys(catalogs) as (keyof typeof catalogs)[])('says the cash that may not be given back, alone and with the amount, in %s', async (locale) => {
    const cash = await said({ ...BACK, code: 'payments.opening_advance_cash_right', cashRefused: true }, locale)
    const above = await said({ ...BACK, cashRefused: false }, locale)
    for (const text of [cash, above]) {
      for (const fact of ['AV-17', 'Sahil Market']) expect(text).toContain(fact)
      expect(text).not.toMatch(/[{}]/)
    }
    expect(above).not.toContain(cash)
    expect(await said({ ...BACK, cashRefused: true }, locale)).toBe(`${above} ${cash}`)
  })

  it('says the plain sentence when a fact is missing', async () => {
    for (const { code } of [...BODIES, { code: 'payments.opening_advance_cash_right' }]) expect(await said({ code })).toBe(en[`refusal.${code}` as keyof typeof en])
    expect(await said({ code: 'payments.opening_advance_is_undo' })).toBe(en['refusal.payments.opening_advance_is_undo'])
  })
})
