import { createIntl } from 'react-intl'
import { describe, expect, it } from 'vitest'
import { PRESETS } from '../i18n/presets'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { amount, reconciliationBanner, stockReconciliationLine, type Reconciliation } from './api'

const intl = createIntl({ locale: 'en', messages: en })

/** The English sentence the page prints for this reconciliation. */
function sentence(reconciliation: Reconciliation): string | null {
  const banner = reconciliationBanner(reconciliation, PRESETS.en)
  return banner ? intl.formatMessage({ id: banner.key }, banner.values) : null
}

function reconciliation(overrides: Partial<Reconciliation> = {}): Reconciliation {
  return {
    matches: true,
    subLedger: '0.00',
    ledger: '0.00',
    difference: '0.00',
    pendingPostings: 0,
    unresolvedFailures: 0,
    notPostedToLedger: '0.00',
    currency: 'PLN',
    note: null,
    ...overrides,
  }
}

describe('reconciliationBanner', () => {
  it('says nothing when the report agrees with the ledger', () => {
    expect(sentence(reconciliation())).toBeNull()
  })

  it('names a refused posting first, because it needs a person', () => {
    expect(sentence(reconciliation({ unresolvedFailures: 2, pendingPostings: 1 }))).toBe(
      "2 postings failed — see the ledger's posting failures",
    )
  })

  it('names a posting in flight before a difference it causes', () => {
    expect(
      sentence(reconciliation({ matches: false, difference: '123.00', pendingPostings: 1 })),
    ).toBe('Posting in progress (1 document)')
  })

  it('names a real difference when nothing is in flight', () => {
    expect(sentence(reconciliation({ matches: false, difference: '-10.20' }))).toBe(
      'Sub-ledger and ledger differ by \u221210.20 PLN',
    )
  })

  it('explains the value the ledger never posts itself', () => {
    const text = sentence(reconciliation({ notPostedToLedger: '-1.10' }))
    expect(text).toContain('from stock counts is not in the journal. Counts posted before this was added are never booked.')
    expect(text).not.toContain('transfers')
  })

  it('stays silent when the not-posted value is zero at any wire scale', () => {
    for (const zero of ['0', '0.0', '0.00', '0.000']) {
      expect(sentence(reconciliation({ notPostedToLedger: zero }))).toBeNull()
    }
  })
})

/** What the stock tab prints above its table, in English: tone, heading and text. */
function stockLine(overrides: Partial<Reconciliation>, filtered = false) {
  const line = stockReconciliationLine(reconciliation({ currency: 'AZN', ...overrides }), PRESETS.en, filtered)
  if (!line) return null
  const words = (banner: { key: string; values: Record<string, string | number> }) =>
    String(intl.formatMessage({ id: banner.key }, banner.values)).replaceAll('\u00a0', ' ')
  return { tone: line.tone, heading: line.heading ? words(line.heading) : null, text: words(line.text) }
}

const differs = (subLedger: string, ledger: string, difference: string, notPostedToLedger: string) => ({
  matches: false,
  subLedger,
  ledger,
  difference,
  notPostedToLedger,
})

describe('stockReconciliationLine (GH #42)', () => {
  it('says the stock value matches the journal', () => {
    expect(stockLine({ subLedger: '705.00', ledger: '705.00' })).toEqual({
      tone: 'match',
      heading: null,
      text: 'Stock value matches the journal: 705.00 AZN',
    })
  })

  it('blames a count when the whole difference is the count amount, at any wire scale', () => {
    expect(stockLine(differs('705.00', '710.00', '-5.00', '-5.0000'))).toEqual({
      tone: 'calm',
      heading: 'The difference of \u22125.00 AZN comes from stock counts',
      text: 'Stock 705.00 AZN, journal 710.00 AZN. Your count is already in the stock figures, so there is nothing to correct here. The journal does not record this difference, and counts posted before this was added are never booked: tell your accountant.',
    })
  })

  it('names both parts when a count explains only some of it', () => {
    expect(stockLine(differs('705.00', '722.00', '-17.00', '-5.00'))).toEqual({
      tone: 'warn',
      heading: 'Stock and journal differ by \u221217.00 AZN',
      text: 'Stock 705.00 AZN, journal 722.00 AZN. Stock counts account for \u22125.00 AZN, which is not in the journal: counts posted before this was added are never booked. The cause of the remaining \u221212.00 AZN is not shown here. Open the report again in a few minutes; if it stays, tell your accountant.',
    })
  })

  it('says the cause is not shown when no count stands behind the difference', () => {
    expect(stockLine(differs('705.00', '717.00', '-12.00', '0.00'))).toEqual({
      tone: 'warn',
      heading: 'Stock and journal differ by \u221212.00 AZN',
      text: 'Stock 705.00 AZN, journal 717.00 AZN. The cause is not shown here. A recent sale may not be in the journal yet: open the report again in a few minutes. If the difference stays, tell your accountant.',
    })
  })

  it('does not take a count of the opposite sign for the difference', () => {
    expect(stockLine(differs('705.00', '700.00', '5.00', '-5.00'))?.text).toContain('remaining 10.00 AZN')
  })

  it('subtracts the wire strings exactly, past what a float can hold', () => {
    const line = stockLine(differs('0.00', '0.00', '9007199254740993.10', '9007199254740993.00'))
    expect(line?.tone).toBe('warn')
    expect(line?.text).toContain('remaining 0.10 AZN')
  })

  it('names refused and pending postings first, filtered or not', () => {
    const difference = differs('705.00', '710.00', '-5.00', '-5.00')
    expect(stockLine({ ...difference, unresolvedFailures: 2, pendingPostings: 1 }, true)).toEqual({
      tone: 'warn',
      heading: null,
      text: "2 postings failed \u2014 see the ledger's posting failures",
    })
    expect(stockLine({ ...difference, pendingPostings: 1 })?.text).toBe('Posting in progress (1 document)')
  })

  it('compares nothing on a filtered report: the figures are the whole company\u2019s', () => {
    expect(stockLine({ subLedger: '705.00', ledger: '705.00' }, true)).toBeNull()
    expect(stockLine(differs('705.00', '717.00', '-12.00', '0.00'), true)).toBeNull()
  })
})

describe('amount', () => {
  it('delegates to the shared formatter: the display format decides the layout, no float is involved', () => {
    expect(amount('1234.5', PRESETS.en, 'PLN')).toBe('PLN\u00a01,234.50')
    expect(amount('-24.6', PRESETS.en)).toBe('\u221224.60')
    expect(amount('1234.5', PRESETS.az, 'AZN')).toBe('1\u00a0234,50\u00a0₼')
    expect(amount('9007199254740993.10', PRESETS.en)).toBe('9,007,199,254,740,993.10')
  })
})

// GH #42: counts are posted now, so no text about an old count may promise that the journal will record it later.
// "unexplained" is left out: its "yet" is about a sale still in flight.
describe('texts about counts that are not in the journal', () => {
  it.each([
    ['en', 'yet', en],
    ['az', 'hələ', az],
    ['uk', 'ще', uk],
    ['pl', 'jeszcze', pl],
  ] as const)('%s does not say "%s"', (_, word, messages) => {
    const whole = new RegExp(`(?<!\\p{L})${word}(?!\\p{L})`, 'iu')
    for (const key of ['reports.banner.notPosted', 'reports.stock.ledger.counts', 'reports.stock.ledger.partly'] as const) {
      expect(messages[key]).not.toMatch(whole)
    }
  })
})
