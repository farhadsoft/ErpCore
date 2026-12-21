import { createIntl } from 'react-intl'
import { describe, expect, it } from 'vitest'
import { PRESETS } from '../i18n/presets'
import en from '../locales/en.json'
import { amount, reconciliationBanner, type Reconciliation } from './api'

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
    expect(sentence(reconciliation({ notPostedToLedger: '-1.10' }))).toContain('transfers, count adjustments')
  })

  it('stays silent when the not-posted value is zero at any wire scale', () => {
    for (const zero of ['0', '0.0', '0.00', '0.000']) {
      expect(sentence(reconciliation({ notPostedToLedger: zero }))).toBeNull()
    }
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
