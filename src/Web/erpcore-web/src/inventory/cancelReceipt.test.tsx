import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { formatDate, formatMoney } from '../i18n/format'
import { presetOf } from '../i18n/presets'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { resetUnsavedChanges } from '../unsaved'
import { StockDocumentView } from './StockDocumentView'

/* ERPCO-713: cancel a posted goods receipt. */

vi.setConfig({ testTimeout: 15_000 })

const auth = vi.hoisted(() => ({ permissions: ['*'] as string[] }))

const products = vi.hoisted(() => ({
  'p-detail': { name: 'Detal', code: 'DT-1', unit: 'C62' },
  'p-oil': { name: 'Yağ filtri', code: 'YF-1', unit: 'C62' },
}))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: auth.permissions } }),
}))

vi.mock('../metadata/useRecordNames', () => ({ useRecordSummaries: () => products }))

const LANGUAGES = { az, en, uk, pl } as const
type Language = keyof typeof LANGUAGES
const LOCALES = Object.keys(LANGUAGES) as Language[]

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const money = (amount: string) => ({ amount, currency: 'AZN' })
const posted = {
  id: 'd-1',
  kind: 'receipt',
  number: 'MQ/2026/0007',
  documentDate: '2026-12-21',
  status: 'posted',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  supplierName: 'Bakı Təchizat',
  lines: [
    { lineNo: 1, productId: 'p-detail', quantity: '100.0000', unitCost: '2.0000', totalCost: money('200.00') },
    { lineNo: 2, productId: 'p-oil', quantity: '20.0000', unitCost: '6.5000', totalCost: money('130.00') },
    { lineNo: 3, productId: 'p-oil', quantity: '4.0000', unitCost: '6.5000', totalCost: money('26.00') },
  ],
}
const cancelled = {
  ...posted,
  cancelledAt: '2026-12-22T09:00:00Z',
  cancelledBy: 'u-1',
  cancelReason: 'Səhv təchizatçı',
}

type Sent = { path: string; body: unknown; key: string | null }
let sent: Sent[] = []
let document_: object = posted
let answer: () => Response
/** Set by a test that holds the list of warehouses back. */
let warehousesHeld: Promise<void> | null = null

beforeEach(() => {
  resetUnsavedChanges()
  openItem.mockClear()
  auth.permissions = ['*']
  sent = []
  document_ = posted
  warehousesHeld = null
  localStorage.clear()
  answer = () => json(200, cancelled)
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (init?.method === 'POST') {
        sent.push({
          path: pathname,
          body: init.body ? JSON.parse(String(init.body)) : null,
          key: new Headers(init.headers).get('Idempotency-Key'),
        })
        return answer()
      }
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/identity/members') return json(200, [{ userId: 'u-1', email: 'a@example.com' }])
      if (pathname === '/api/inventory/warehouses') {
        await warehousesHeld
        return json(200, [{ id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 }])
      }
      if (pathname === '/api/inventory/documents/d-1') return json(200, document_)
      if (pathname === '/api/inventory/documents') return json(200, { items: [{ ...posted, lineCount: 3 }], nextCursor: null })
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const openItem = vi.fn()
const show = (locale: Language = 'az') =>
  render(
    <IntlProvider locale={locale} messages={LANGUAGES[locale]} defaultLocale="en">
      <main>
        <StockDocumentView kind="receipt" id="d-1" onClose={() => {}} openItem={openItem} />
      </main>
    </IntlProvider>,
  )

const plain = (text: string) => text.replace(/\s+/g, ' ').trim()
const said = (element: Element) => plain(element.textContent!)
const fill = (template: string, values: Record<string, string>) =>
  plain(template.replace(/\{(\w+)\}/g, (_, name: string) => values[name]))
/** The line under a short-stock refusal, with the warehouse by name or without one. */
const returnFirst = (locale: Language, warehouse?: string) => {
  const [, named, rest] = /^\{hasName, select, yes \{(.*)\} other \{\}\}(.*)$/.exec(LANGUAGES[locale]['cancelReceipt.returnFirst'])!
  return warehouse ? named.replace('{warehouse}', warehouse) + rest : rest.trim()
}

/** Opens the receipt, then the dialog. */
async function ask(locale: Language = 'az') {
  show(locale)
  fireEvent.click(await screen.findByRole('button', { name: LANGUAGES[locale]['openingStock.cancel'] }))
  return screen.getByRole('dialog')
}

const reasonBox = (dialog: HTMLElement, locale: Language = 'az') =>
  within(dialog).getByLabelText(LANGUAGES[locale]['journal.reverse.reason'])
// The title bar's cross bears the same name as "Close", so the footer is asked for by its place.
const footer = (dialog: HTMLElement) => [...dialog.querySelectorAll('.modal-actions button')].map(said)
const submit = (dialog: HTMLElement, locale: Language = 'az') =>
  within(dialog).getByRole('button', { name: LANGUAGES[locale]['openingStock.cancel'] }) as HTMLButtonElement

async function send(locale: Language = 'az', reason = 'Səhv təchizatçı') {
  const dialog = await ask(locale)
  fireEvent.change(reasonBox(dialog, locale), { target: { value: reason } })
  fireEvent.click(submit(dialog, locale))
  return dialog
}

describe('the question before a receipt is cancelled', () => {
  it.each(LOCALES)('says what goes back, in %s', async (locale) => {
    const messages = LANGUAGES[locale]
    const format = presetOf(locale)
    const total = formatMoney('356.00', 'AZN', format)
    const dialog = await ask(locale)

    expect(said(within(dialog).getByRole('heading'))).toBe(messages['openingStock.cancel.title'])
    // The other button only closes the box: it must not read as a second "cancel" (GH #1692).
    expect(within(dialog).getByRole('button', { name: messages['form.close'] })).toBeTruthy()
    expect(within(dialog).queryByRole('button', { name: messages['journal.confirm.cancel'] })).toBeNull()
    const head = said(dialog.querySelector('.cancel-receipt-head')!)
    expect(head).toContain(plain(total))
    expect(head).toContain(`MQ/2026/0007 · Bakı Təchizat · ${formatDate('2026-12-21', format)}`)
    expect(within(dialog).getAllByRole('listitem').map(said)).toEqual([
      fill(messages['cancelReceipt.leaves'], { product: 'Detal', quantity: `100 ${messages['unit.C62']}` }),
      // Two lines of one product are said once.
      fill(messages['cancelReceipt.leaves'], { product: 'Yağ filtri', quantity: `24 ${messages['unit.C62']}` }),
      fill(messages['cancelReceipt.owed'], { supplier: 'Bakı Təchizat', total: plain(total) }),
      messages['cancelReceipt.kept'],
    ])
  })

  it('has no debt line without a supplier', async () => {
    document_ = { ...posted, supplierName: null }
    const dialog = await ask()

    expect(within(dialog).getAllByRole('listitem')).toHaveLength(3)
    expect(said(dialog)).not.toContain('borcumuz')
  })

  it('states no sum and no debt to a user who is not shown costs', async () => {
    document_ = { ...posted, lines: posted.lines.map((line) => ({ ...line, unitCost: null, totalCost: null })) }
    const dialog = await ask()

    expect(dialog.querySelector('.cancel-receipt-head strong')).toBeNull()
    expect(within(dialog).getAllByRole('listitem')).toHaveLength(3)
  })

  it('asks for a reason before it sends anything', async () => {
    const dialog = await ask()
    fireEvent.change(reasonBox(dialog), { target: { value: '   ' } })
    fireEvent.click(submit(dialog))

    expect(said(within(dialog).getByRole('alert'))).toBe(az['cancelReceipt.reasonMissing'])
    expect(sent).toHaveLength(0)
  })

  it('sends one request for a double press, with the reason and a key, and then shows the cancelled receipt', async () => {
    const dialog = await ask()
    fireEvent.change(reasonBox(dialog), { target: { value: '  Səhv təchizatçı ' } })
    const button = submit(dialog)
    const form = button.form!
    // Both presses land before the screen is drawn again.
    fireEvent.submit(form)
    fireEvent.submit(form)

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(sent).toHaveLength(1)
    expect(sent[0].path).toBe('/api/inventory/receipts/d-1/cancel')
    expect(sent[0].body).toEqual({ reason: 'Səhv təchizatçı' })
    expect(sent[0].key).toBeTruthy()
    await waitFor(() => expect(said(screen.getByRole('status'))).toContain('Səbəb: Səhv təchizatçı'))
    expect(screen.queryByRole('button', { name: az['openingStock.cancel'] })).toBeNull()
  })

  // The server refuses a line break in a reason as a control character.
  it('sends a reason typed on two lines as one line', async () => {
    await send('az', 'Səhv təchizatçı\n\nyenidən yazılacaq\n')

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(sent[0].body).toEqual({ reason: 'Səhv təchizatçı yenidən yazılacaq' })
  })

  it('offers no cancel without the right', async () => {
    auth.permissions = ['inventory.read']
    show()

    await screen.findByText(az['sales.status.posted'])
    expect(screen.queryByRole('button', { name: az['openingStock.cancel'] })).toBeNull()
  })

  it('says who cancelled a cancelled receipt and why, and offers nothing more', async () => {
    document_ = cancelled
    show()

    await waitFor(() => expect(said(screen.getByRole('status'))).toContain('(a@example.com)'))
    expect(said(screen.getByRole('status'))).toContain('Səbəb: Səhv təchizatçı')
    expect(screen.queryByRole('button', { name: az['openingStock.cancel'] })).toBeNull()
  })
})

const lack = [
  { productName: 'Yağ filtri', unit: 'C62', received: '24.0000', available: '10.0000' },
  { productName: 'Detal', unit: 'C62', received: '100.0000', available: '0.0000' },
]
// A product name often holds a comma of its own.
const named = [{ productName: 'Yağ filtri, 1,6 l', productCode: 'FL-1' }, { productName: 'Detal' }]

/** The line that says how short one product is. */
const short = (locale: Language, product: string, received: string, available: string) => {
  const unit = LANGUAGES[locale]['unit.C62']
  return fill(LANGUAGES[locale]['refusalFacts.inventory.cancel_not_enough_stock.line'], {
    product,
    received: `${received} ${unit}`,
    available: `${available} ${unit}`,
  })
}

type Refusal = [code: string, facts: object, expected: (locale: Language) => string]

const plainRefusal = (code: string): Refusal => [
  code,
  {},
  (locale) => LANGUAGES[locale][`refusal.${code}` as keyof typeof az],
]
const namingRefusal = (code: 'inventory.cancel_counted_after' | 'inventory.cancel_no_value'): Refusal => [
  code,
  { products: named },
  (locale) => fill(LANGUAGES[locale][`refusalFacts.${code}`], { products: 'Yağ filtri, 1,6 l, FL-1; Detal' }),
]

const REFUSALS: Refusal[] = [
  [
    'inventory.cancel_not_enough_stock',
    { products: [lack[0]] },
    // One product is said in one sentence.
    (locale) => `${LANGUAGES[locale]['refusalFacts.inventory.cancel_not_enough_stock.lead']} ${short(locale, 'Yağ filtri', '24', '10')}`,
  ],
  namingRefusal('inventory.cancel_counted_after'),
  namingRefusal('inventory.cancel_no_value'),
  [
    'inventory.cancel_period_closed',
    { closedUntil: '2026-11-30' },
    (locale) =>
      fill(LANGUAGES[locale]['refusalFacts.inventory.cancel_period_closed'], {
        date: formatDate('2026-11-30', presetOf(locale)),
      }),
  ],
  plainRefusal('inventory.cancel_already_cancelled'),
  plainRefusal('inventory.cancel_not_receipt'),
  plainRefusal('inventory.cancel_entry_reversed'),
  plainRefusal('inventory.cancel_paid'),
  plainRefusal('inventory.cancel_debt_unknown'),
]

describe('a refused cancellation', () => {
  it.each(LOCALES)('lists the products one by one under one opening when several are short, in %s', async (locale) => {
    answer = () => json(409, { title: 'Refused', code: 'inventory.cancel_not_enough_stock', products: lack })
    const dialog = await send(locale)

    await waitFor(() => expect(dialog.querySelector('.cancel-receipt-refusal')).not.toBeNull())
    const refusal = dialog.querySelector('.cancel-receipt-refusal') as HTMLElement
    expect(within(refusal).getAllByRole('listitem').map(said)).toEqual([
      short(locale, 'Yağ filtri', '24', '10'),
      short(locale, 'Detal', '100', '0'),
    ])
    const lead = LANGUAGES[locale]['refusalFacts.inventory.cancel_not_enough_stock.lead']
    expect(said(refusal).split(lead)).toHaveLength(2)
    // Where the goods are missing from, and what to do about it. The list of warehouses has its own answer.
    await waitFor(() => expect(refusal.querySelector('.problem-next')?.textContent).toBe(returnFirst(locale, 'Əsas anbar')))
  })

  it('names the warehouse when its list answers after the refusal', async () => {
    let release = () => {}
    warehousesHeld = new Promise<void>((resolve) => (release = resolve))
    answer = () => json(409, { title: 'Refused', code: 'inventory.cancel_not_enough_stock', products: lack })
    const dialog = await send()
    await waitFor(() => expect(dialog.querySelector('.problem-next')?.textContent).toBe(returnFirst('az')))

    release()

    await waitFor(() => expect(dialog.querySelector('.problem-next')?.textContent).toBe(returnFirst('az', 'Əsas anbar')))
  })

  it.each(LOCALES.flatMap((locale) => REFUSALS.map((refusal) => [locale, refusal[0], refusal] as const)))(
    'is said in %s for %s, and only Close is left',
    async (locale, code, [, facts, expected]) => {
      answer = () => json(409, { title: 'Refused', code, ...facts })
      const dialog = await send(locale)

      await waitFor(() => expect(dialog.querySelector('.cancel-receipt-refusal')).not.toBeNull())
      const refusal = dialog.querySelector('.cancel-receipt-refusal')!
      expect(said(refusal)).toContain(expected(locale))
      expect(within(dialog).queryByRole('button', { name: LANGUAGES[locale]['openingStock.cancel'] })).toBeNull()
      expect(within(dialog).queryByRole('textbox')).toBeNull()
      expect(footer(dialog)).toEqual([`${LANGUAGES[locale]['form.close']}Esc`])
    },
  )

  const paidBy = [
    { id: 'm-2', number: 'TO/2026/0002', date: '2026-12-30' },
    { id: 'm-1', number: 'TO/2026/0001', date: '2026-12-28' },
  ]
  const paid = (locale: Language, index: number) =>
    fill(LANGUAGES[locale]['refusalFacts.inventory.cancel_paid.payment'], {
      number: paidBy[index].number,
      date: formatDate(paidBy[index].date, presetOf(locale)),
    })

  it.each(LOCALES)('names every payment to reverse, and a press leads to the payments of its day, in %s', async (locale) => {
    answer = () => json(409, { title: 'Refused', code: 'inventory.cancel_paid', payments: paidBy, paymentCount: 2 })
    const dialog = await send(locale)

    const second = await within(dialog).findByRole('button', { name: paid(locale, 1) })
    expect(within(dialog).getAllByRole('listitem').map(said)).toEqual([paid(locale, 0), paid(locale, 1)])
    expect(dialog.querySelector('.problem-next')).toBeNull()
    // The sentence for who may not see the payments gives way.
    expect(said(dialog)).not.toContain(LANGUAGES[locale]['refusal.inventory.cancel_paid'])

    fireEvent.click(second)

    expect(openItem.mock.calls).toEqual([['cash', 'cash.supplierPayments', '2026-12-28']])
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('says how many payments are not listed', async () => {
    answer = () => json(409, { title: 'Refused', code: 'inventory.cancel_paid', payments: paidBy, paymentCount: 5 })
    const dialog = await send('en')

    await waitFor(() => expect(dialog.querySelector('.problem-next')?.textContent).toBe('And 3 earlier payments.'))
    expect(said(dialog)).toContain('Reverse these 5 payments to the supplier first:')
  })

  it('falls back to the plain sentence when a payment is not well formed', async () => {
    answer = () => json(409, { title: 'Refused', code: 'inventory.cancel_paid', payments: [paidBy[0], { number: 'TO/2026/0001' }], paymentCount: 2 })
    const dialog = await send()

    await waitFor(() => expect(said(dialog)).toContain(az['refusal.inventory.cancel_paid']))
    expect(within(dialog).queryAllByRole('listitem')).toHaveLength(0)
  })

  it('reads the receipt again on Close when somebody else cancelled it', async () => {
    answer = () => json(409, { title: 'Refused', code: 'inventory.cancel_already_cancelled' })
    const dialog = await send()
    await waitFor(() => expect(dialog.querySelector('.cancel-receipt-refusal')).not.toBeNull())

    document_ = cancelled
    fireEvent.click(dialog.querySelector('.modal-actions button')!)

    await waitFor(() => expect(said(screen.getByRole('status'))).toContain('Səbəb: Səhv təchizatçı'))
  })

  it('keeps its key while no answer comes, and takes a new one after a refusal', async () => {
    answer = () => {
      throw new TypeError('Failed to fetch')
    }
    const dialog = await send()
    const again = async (count: number) => {
      await waitFor(() => expect(submit(dialog).disabled).toBe(false))
      fireEvent.click(submit(dialog))
      await waitFor(() => expect(sent).toHaveLength(count))
    }
    await waitFor(() => expect(said(within(dialog).getByRole('alert'))).toBeTruthy())

    answer = () => json(400, { title: 'Refused', code: 'request.invalid' })
    await again(2)
    answer = () => json(200, cancelled)
    await again(3)

    expect(sent[1].key).toBe(sent[0].key)
    expect(sent[2].key).not.toBe(sent[1].key)
  })
})

describe('a receipt cancel refused for a later count (decision 174)', () => {
  it('names the count with its number and date', async () => {
    const counts = [{ number: 'IV/2026/0004', date: '2026-12-03' }]
    answer = () =>
      json(409, { title: 'Refused', code: 'inventory.cancel_counted_after', products: [{ productName: 'Detal', counts }] })
    const dialog = await send('az')

    await waitFor(() => expect(dialog.querySelector('.cancel-receipt-refusal')).not.toBeNull())
    expect(said(dialog.querySelector('.cancel-receipt-refusal') as HTMLElement)).toContain(
      `Detal (IV/2026/0004, ${formatDate('2026-12-03', presetOf('az'))})`,
    )
  })
})
