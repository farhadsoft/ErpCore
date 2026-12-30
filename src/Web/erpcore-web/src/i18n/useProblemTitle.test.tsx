import { renderHook } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { describe, expect, it } from 'vitest'
import { ForbiddenError } from '../auth/apiFetch'
import { useFailureText } from '../documents/useFailureText'
import { useInventoryFailure } from '../inventory/useInventoryFailure'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { priceOf, ProblemError, readProblem } from '../metadata/api'
import { useProblemDetail, useProblemTitle, useReason } from './useProblemTitle'

const catalogs = { az, en, uk }
const inLocale =
  (locale: keyof typeof catalogs) =>
  ({ children }: { children: ReactNode }) => (
    <IntlProvider locale={locale} messages={catalogs[locale]} defaultLocale="en">
      {children}
    </IntlProvider>
  )

const problem = (code: string | undefined, title = 'The server says so.', errors: Record<string, string[]> = {}) =>
  new ProblemError(409, title, code, errors)

/** The refusal codes this bundle words, by the module whose endpoint sends them. */
const CODES = Object.keys(en)
  .filter((key) => key.startsWith('refusal.'))
  .map((key) => key.slice('refusal.'.length))

describe('a refusal in the app language, by its code (GH #591)', () => {
  it('words at least twenty codes of Sales, Payments, Inventory, Catalog, Ledger, Numbering, Identity, Idempotency and the app, and the location limit', () => {
    expect(CODES.length).toBeGreaterThanOrEqual(20)
    for (const code of CODES) expect(code).toMatch(/^(access|app|sales|payments|inventory|catalog|ledger|numbering|identity|idempotency)\.[a-z_]+$/)
  })

  it.each(['az', 'en', 'uk'] as const)('says every code in %s, without the server\'s sentence, its field messages or the code', (locale) => {
    const { result } = renderHook(() => useFailureText(), { wrapper: inLocale(locale) })

    for (const code of CODES) {
      const { text: said } = result.current(problem(code, 'English title from the server.', { '/lines/0': ['English field message.'] }))

      expect(said, code).toBe(catalogs[locale][`refusal.${code}` as keyof typeof en])
      expect(said, code).not.toContain('English')
    }
  })

  it.each([
    'sales.sale_date_out_of_range',
    'sales.exemption_basis_invalid',
    'sales.price_list_currency',
    'sales.price_list_unknown',
    'sales.price_list_not_found',
    'numbering.year_invalid',
    'ledger.write_contended',
    'ledger.entry_not_found',
    'ledger.posting_failure_not_found',
    'ledger.opening_not_reversible',
    'inventory.not_found',
    'inventory.transfer_needs_document',
    'sales.invoice_not_found',
    'sales.order_not_found',
    'sales.comment_invalid',
    'sales.due_date_invalid',
    'sales.document_integrity',
    'sales.print_form_not_allowed',
    'sales.print_busy',
    'sales.print_rate_limited',
    'payments.advance_date_today',
  ])('says %s in Azerbaijani, not in the server\'s English (decision 174)', (code) => {
    const { result } = renderHook(() => useFailureText(), { wrapper: inLocale('az') })

    expect(result.current(problem(code, 'English title from the server.')).text).toBe(az[`refusal.${code}` as keyof typeof az])
    expect(CODES).toContain(code)
  })

  it.each(['az', 'en', 'uk'] as const)('says in %s that a customer or supplier was changed at the same time', (locale) => {
    const { result } = renderHook(() => useFailureText(), { wrapper: inLocale(locale) })

    expect(result.current(problem('parties.write_contended', 'English title from the server.')).text).toBe(
      catalogs[locale]['record.refusal.parties.write_contended'],
    )
  })

  it('says nothing of the date when only the amount cannot be read (GH #1411)', () => {
    for (const locale of [az, en, uk, pl]) expect(locale['refusal.payments.amount_format']).not.toMatch(/tarix|date|дат|dat[aęy]/i)
  })

  it('words the same code differently in each language, so no locale keeps the English sentence by accident', () => {
    for (const code of CODES) {
      const key = `refusal.${code}` as keyof typeof en
      expect(az[key], code).not.toBe(en[key])
      expect(uk[key], code).not.toBe(en[key])
    }
  })

  it('names the screen that fixes a missing seller tax ID (decision 181)', () => {
    const { result } = renderHook(() => useProblemDetail(), { wrapper: inLocale('en') })

    expect(result.current(problem('sales.seller_tax_id_missing')).screen).toBe('settings.company')
  })

  it('keeps no interest wording in a message', () => {
    for (const locale of [az, en, uk])
      for (const code of CODES) expect(locale[`refusal.${code}` as keyof typeof en], code).not.toMatch(/faiz|sələm|interest|відсотк|odsetk|Zinsen/i)
  })

  it('shows an unknown code as the server\'s title, its field messages and the code', () => {
    const { result } = renderHook(() => useFailureText(), { wrapper: inLocale('az') })

    expect(result.current(problem('sales.brand_new', 'A brand new refusal.', { '/a': ['One.'], '/b': ['Two.'] })).text).toBe(
      'A brand new refusal. One. Two. (sales.brand_new)',
    )
  })

  it('shows a problem with no code as the server\'s title and field messages only', () => {
    const { result } = renderHook(() => useFailureText(), { wrapper: inLocale('az') })

    expect(result.current(problem(undefined, 'Validation failed', { '/a': ['One.'] })).text).toBe('Validation failed One.')
  })

  it('does not take a code that is only an inherited object name for a message', () => {
    const { result } = renderHook(() => useProblemTitle(), { wrapper: inLocale('az') })

    expect(result.current(problem('constructor', 'Odd.'))).toBe('Odd. (constructor)')
    expect(result.current(problem('toString', 'Odd.'))).toBe('Odd. (toString)')
  })

  it('also words a code the record pages know, so a shared refusal reads the same on every screen', () => {
    const { result } = renderHook(() => useProblemTitle(), { wrapper: inLocale('az') })

    expect(result.current(problem('tenancy.membership_inactive'))).toBe(az['record.refusal.tenancy.membership_inactive'])
  })

  it('words the headline of a journal action and the inventory screens by the same code', () => {
    const wrapper = inLocale('az')
    const title = renderHook(() => useProblemTitle(), { wrapper }).result.current
    const inventory = renderHook(() => useInventoryFailure(), { wrapper }).result.current
    const detail = renderHook(() => useProblemDetail(), { wrapper }).result.current

    const refusal = problem('inventory.count_posted', 'The stock count is already posted.')
    expect(title(refusal)).toBe(az['refusal.inventory.count_posted'])
    expect(inventory(refusal).text).toBe(az['refusal.inventory.count_posted'])
    expect(detail(refusal).text).toBe(az['refusal.inventory.count_posted'])
  })

  it.each([
    ['az', '30.11.2026'],
    ['en', '2026-11-30'],
    ['uk', '30.11.2026'],
  ] as const)('words a closed period with its date in %s (GH #786)', (locale, date) => {
    const { result } = renderHook(() => useProblemTitle(), { wrapper: inLocale(locale) })
    const closed = new ProblemError(
      409, 'English title from the server.', 'identity.period_closed', {}, undefined, {}, undefined, undefined,
      priceOf({ code: 'identity.period_closed', closedUntil: '2026-11-30' }),
    )

    const said = result.current(closed)
    expect(said).toContain(date)
    expect(said).not.toContain('{date}')
    expect(said).not.toContain('English')
    expect(said).not.toBe(catalogs[locale]['refusal.identity.period_closed' as keyof typeof en])
  })

  it('keeps the inventory limit sentences and the missing-right sentences', () => {
    const { result } = renderHook(() => useInventoryFailure(), { wrapper: inLocale('az') })

    expect(result.current(new ForbiddenError('No.'))).toEqual({ text: az['inventory.forbidden'] })
  })
})

describe('a warehouse with goods on the way (decision 174)', () => {
  it('names the transfers that are still open', async () => {
    const body = { title: 'English.', code: 'inventory.warehouse_has_open_transfers', documents: ['TR-2026-000007', 'TR-2026-000009'] }
    const refused = await readProblem(
      new Response(JSON.stringify(body), { status: 409, headers: { 'Content-Type': 'application/problem+json' } }),
    )
    const { result } = renderHook(() => useProblemDetail(), { wrapper: inLocale('az') })

    expect(result.current(refused).text).toContain('TR-2026-000007, TR-2026-000009')
  })
})

describe('why a request failed, whatever it threw (GH #1660)', () => {
  it.each(['az', 'en', 'uk'] as const)('says it in %s for a refusal, a missing right and no answer', (locale) => {
    const { result } = renderHook(() => useReason(), { wrapper: inLocale(locale) })

    expect(result.current(problem('sales.invoice_posted', 'English.'))).toBe(catalogs[locale]['refusal.sales.invoice_posted' as keyof typeof en])
    expect(result.current(new ForbiddenError('Access denied'))).toBe(catalogs[locale]['inventory.forbidden'])
    expect(result.current(new TypeError('Failed to fetch'))).toBe(catalogs[locale]['problem.noAnswer'])
  })

  it('takes the screen\'s own sentence for a missing right', () => {
    const { result } = renderHook(() => useReason('sales.forbidden'), { wrapper: inLocale('az') })

    expect(result.current(new ForbiddenError('Access denied'))).toBe(az['sales.forbidden'])
  })

  it('says no answer in the document and stock screens too', () => {
    const lost = new TypeError('Failed to fetch')

    expect(renderHook(() => useFailureText(), { wrapper: inLocale('az') }).result.current(lost)).toEqual({ text: az['problem.noAnswer'] })
    expect(renderHook(() => useInventoryFailure(), { wrapper: inLocale('az') }).result.current(lost)).toEqual({ text: az['problem.noAnswer'] })
  })
})
