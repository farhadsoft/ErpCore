import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { watchScrolling } from '../testingScroll'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import type { PostingKind } from './api'
import { StockPostingForm } from './StockPostingForm'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

// Nobody is signed in, as in the app's default context, unless a case gives itself rights.
const rights = vi.hoisted(() => [] as string[])
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: rights.length ? { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: rights } : null,
  }),
}))

// The reference fields have their own tests; here a choice is one click.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    label,
    value,
    disabled,
    onChange,
  }: {
    ariaLabel: string
    label: string
    value: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <button type="button" aria-label={ariaLabel} disabled={disabled} onClick={() => onChange('p-1', 'Süd 1 L')}>
      {value ? label : '…'}
    </button>
  ),
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({
    ariaLabel,
    value,
    disabled,
    onChange,
  }: {
    ariaLabel: string
    value: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <select aria-label={ariaLabel} value={value} disabled={disabled} onChange={(event) => onChange(event.target.value, '')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const posted = () => json(201, { documentId: 'd-1', movements: [] })

const TODAY = '2026-12-22'

/** What the server answers as the company's date; a test moves it to cross midnight. */
let calendarToday = TODAY

/** Whether the company pays VAT, as the server says it today. */
let vatPayer = true

type Call = { method: string; path: string; key: string | null; body: Record<string, unknown> }

/** Answers each request with the next of `answers` (the last one repeats) and keeps every call. */
function stubApi(...answers: (() => Response | Promise<Response>)[]) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      // Which words the cost takes: not a call of the posting either.
      if (String(input).endsWith('/api/sales/vat-status')) return json(200, { isVatPayer: vatPayer })
      // The receipt form asks for the company's date; that read is not one of the calls a test counts.
      if (String(input).endsWith('/api/identity/company/calendar')) return json(200, { today: calendarToday })
      // The receipt form reads the company's currency for the question before posting: not a call of the posting.
      if (String(input).includes('/api/identity/company')) return json(200, { baseCurrency: 'AZN' })
      // The posted document and its warehouses are read for its paper: not calls of the posting.
      if (/\/api\/inventory\/(documents\/d-1|warehouses)$/.test(String(input))) return json(404, { title: 'Not stubbed' })
      calls.push({
        method: init?.method ?? 'GET',
        path: new URL(String(input), window.location.origin).pathname,
        key: new Headers(init?.headers).get('Idempotency-Key'),
        body: JSON.parse(String(init?.body ?? '{}')) as Record<string, unknown>,
      })
      return (answers[calls.length - 1] ?? answers.at(-1) ?? posted)()
    }),
  )
  return calls
}

function show(kind: PostingKind) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockPostingForm kind={kind} onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
}

const field = (label: string) => screen.getByLabelText(label)
const type = (label: string, value: string) => fireEvent.change(field(label), { target: { value } })
const quantity = `${az['posting.quantity']} (sətir 1)`
const unitCost = `${az['posting.unitCost']} (sətir 1)`
const post = () => within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] })
const maybePost = () => within(screen.getByRole('toolbar')).queryByRole('button', { name: az['journal.action.post'] })
const dialog = () => screen.queryByRole('alertdialog')
const confirm = () => fireEvent.click(within(dialog()!).getByRole('button', { name: az['journal.confirm.yes'] }))
const violations = async () =>
  (await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })).violations.map((v) => v.id)

function fill(kind: PostingKind) {
  type(kind === 'transfer' ? az['posting.from'] : az['form.field.warehouse'], 'w-1')
  if (kind === 'transfer') type(az['posting.to'], 'w-2')
  fireEvent.click(field('Məhsul (sətir 1)'))
  type(quantity, '2,5')
  if (kind === 'receipt') type(unitCost, '1,2')
}

function postFilled(kind: PostingKind) {
  show(kind)
  fill(kind)
  fireEvent.click(post())
  confirm()
}

/** A request that stays open until `answer` is called. */
function held() {
  let answer!: (response: Response) => void
  const response = new Promise<Response>((resolve) => (answer = resolve))
  return { response: () => response, answer }
}

afterEach(() => {
  rights.length = 0
  cleanup()
  vi.unstubAllGlobals()
})
beforeEach(() => resetUnsavedChanges())

describe('stock posting forms (ERPCO-249)', () => {
  it.each([
    ['receipt', '/api/inventory/receipts', null, '1.2', 'nav.item.goodsReceipt'],
    ['issue', '/api/inventory/issues', null, null, 'nav.item.goodsIssue'],
    ['transfer', '/api/inventory/transfers', 'w-2', null, 'nav.item.transfer'],
  ] as const)('posts a %s with decimal strings and its own keys', async (kind, path, targetWarehouseId, cost, journal) => {
    const calls = stubApi(posted)

    postFilled(kind)

    // It points to the document's own journal, not to the stock movements.
    expect((await screen.findByRole('status')).textContent).toBe(az['posting.done'].replace('{journal}', az[journal]))
    expect(calls).toHaveLength(1)
    expect([calls[0].method, calls[0].path]).toEqual(['POST', path])
    expect(calls[0].key).toBeTruthy()
    expect(calls[0].body).toEqual({
      warehouseId: 'w-1',
      targetWarehouseId,
      lines: [{ productId: 'p-1', quantity: '2.5', unitCost: cost }],
      sourceKey: expect.stringMatching(new RegExp(`^web:${kind}:.{36}$`)),
    })
    expect(maybePost()).toBeNull()
  })

  it.each(['receipt', 'issue'] as const)('keeps the line table (%s) in the box that scrolls it (GH #1003)', (kind) => {
    stubApi()
    show(kind)

    const lines = document.querySelector('.document-lines')!
    expect(lines.parentElement!.className).toBe('line-panel')
    expect(lines.closest('section')!.className).toBe('records document')
  })

  it('says the unit cost of a receipt is without VAT, and an issue asks for none', () => {
    stubApi()
    show('receipt')
    expect(field(unitCost)).toBeTruthy()
    expect(screen.getByText(az['posting.unitCost.hint']).textContent).toContain('ƏDV-siz')
    cleanup()

    show('issue')
    expect(screen.queryByLabelText(unitCost)).toBeNull()
  })

  it('asks before posting, and cancelling sends nothing', () => {
    const calls = stubApi()
    show('issue')
    fill('issue')

    fireEvent.click(post())
    expect(dialog()!.textContent).toContain(az['posting.confirm.ledger'])
    expect(calls).toHaveLength(0)

    fireEvent.click(within(dialog()!).getByRole('button', { name: az['journal.confirm.no'] }))
    expect(dialog()).toBeNull()
    expect(calls).toHaveLength(0)
  })

  it('cannot post twice by a double submit', async () => {
    const request = held()
    const calls = stubApi(request.response)
    postFilled('receipt')

    // A second go while the first is still out.
    fireEvent.click(post())
    if (dialog()) confirm()

    expect(calls).toHaveLength(1)
    request.answer(posted())
    await screen.findByRole('status')
    expect(maybePost()).toBeNull()
    expect(calls).toHaveLength(1)
  })

  it('sends one request when the confirm button is clicked twice before the dialog closes', async () => {
    const request = held()
    const calls = stubApi(request.response)
    show('receipt')
    fill('receipt')
    fireEvent.click(post())
    const button = within(dialog()!).getByRole('button', { name: 'Bəli' })

    // Both clicks in one act(): React has not re-rendered between them, as in a browser that queues both.
    act(() => {
      button.click()
      button.click()
    })

    expect(calls).toHaveLength(1)
    request.answer(posted())
    await screen.findByRole('status')
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('retries a lost answer with the same keys, so the server records it once', async () => {
    const calls = stubApi(() => Promise.reject(new TypeError('Failed to fetch')), posted)
    show('receipt')
    // The date box has the company's today before the first try, so both tries send the same body.
    await act(async () => {})
    fill('receipt')
    fireEvent.click(post())
    confirm()
    expect((await screen.findByRole('alert')).textContent).toContain('Serverdən aydın cavab gəlmədi')

    fireEvent.click(post())
    confirm()
    await screen.findByRole('status')

    expect(calls).toHaveLength(2)
    expect(calls[1].key).toBe(calls[0].key)
    expect(calls[1].body.sourceKey).toBe(calls[0].body.sourceKey)
  })

  it('keeps the source key when the lines change after a lost answer, and stops on already_posted', async () => {
    const calls = stubApi(
      () => json(500, { title: 'Server error' }),
      () => json(409, { title: 'Recorded', code: 'inventory.already_posted' }),
    )
    postFilled('receipt')
    await screen.findByRole('alert')

    type(quantity, '4')
    fireEvent.click(post())
    confirm()

    expect(await screen.findByText(az['posting.alreadyPosted'].replace('{journal}', az['nav.item.goodsReceipt']))).toBeTruthy()
    // A new idempotency key, or the server would replay the first answer for the changed lines.
    expect(calls[1].key).not.toBe(calls[0].key)
    expect(calls[1].body.sourceKey).toBe(calls[0].body.sourceKey)
    expect(maybePost()).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: `+ ${az['journal.action.create']}` }))
    expect((field(quantity) as HTMLInputElement).value).toBe('')
    fill('receipt')
    fireEvent.click(post())
    confirm()
    await vi.waitFor(() => expect(calls).toHaveLength(3))
    expect(calls[2].body.sourceKey).not.toBe(calls[0].body.sourceKey)
  })

  it('says what is short and lets the user correct it', async () => {
    stubApi(() =>
      json(409, {
        title: 'Only 1 of A-1 Süd in stock; 2.5 requested.',
        code: 'inventory.insufficient_stock',
        productCode: 'A-1',
        productName: 'Süd',
        available: '1',
        requested: '2.5',
      }),
    )
    postFilled('issue')

    const alert = (await screen.findByRole('alert')).textContent
    expect(alert).toContain('Süd (A-1)')
    expect(alert).not.toContain('Only')
    expect(post().matches(':disabled')).toBe(false)
    expect((field(quantity) as HTMLInputElement).disabled).toBe(false)
  })

  it('drops the lack-of-stock refusal once the line it speaks of changes (GH #886)', async () => {
    stubApi(() =>
      json(409, {
        title: 'Only 1 of A-1 Süd in stock; 2.5 requested.',
        code: 'inventory.insufficient_stock',
        productCode: 'A-1',
        productName: 'Süd',
        available: '1',
        requested: '2.5',
      }),
    )
    postFilled('issue')
    await screen.findByRole('alert')

    type(quantity, '1')

    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('stops asking for a unit cost once the receipt is posted (GH #886)', async () => {
    stubApi(posted)
    postFilled('receipt')
    await screen.findByRole('status')

    expect(screen.queryByText(az['posting.unitCost.hint'])).toBeNull()
  })

  it('says which line is beyond the stored bound in the user\'s language', async () => {
    stubApi(() =>
      json(400, {
        title: 'Validation failed',
        code: 'inventory.posting_invalid',
        errors: { '/lines/0/quantity': ['The value is larger than 99999999999999.9999.'] },
        limit: { rule: 'amount_range', max: '99999999999999.9999' },
      }),
    )
    postFilled('issue')

    const alert = (await screen.findByRole('alert')).textContent
    expect(alert).toContain('Sətir 1: dəyər ən çox')
    expect(alert).not.toContain('larger than')
  })

  it('names the line limit of a document', async () => {
    stubApi(() =>
      json(400, {
        title: 'Validation failed',
        code: 'inventory.posting_invalid',
        errors: { '/lines': ['A posting has at most 500 lines.'] },
        limit: { rule: 'line_count', max: '500' },
      }),
    )
    postFilled('issue')

    const alert = (await screen.findByRole('alert')).textContent
    expect(alert).toContain(az['inventory.limit.lines'].replace('{max}', '500'))
    expect(alert).not.toContain('at most')
  })

  it('lists every short line under its number, each with its own figures (decision 174)', async () => {
    const short = (line: number, productName: string, available: string) => ({
      line,
      productId: 'p-1',
      productCode: `P-${line + 1}`,
      productName,
      available,
      requested: '2.5',
    })
    stubApi(() =>
      json(409, {
        title: 'x',
        code: 'inventory.insufficient_stock',
        ...short(0, 'Süd', '1'),
        errors: { '/lines/0/quantity': ['x'], '/lines/1/quantity': ['x'] },
        shortages: [short(0, 'Süd', '1'), short(1, 'Çay', '2')],
      }),
    )
    show('issue')
    fill('issue')
    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    fireEvent.click(field('Məhsul (sətir 2)'))
    type(`${az['posting.quantity']} (sətir 2)`, '2,5')
    fireEvent.click(post())
    confirm()

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(az['stock.shortage.several'])
    const items = within(alert).getAllByRole('listitem').map((item) => item.textContent)
    expect(items).toHaveLength(2)
    expect(items[0]).toContain('Sətir 1: Süd (P-1)')
    expect(items[1]).toContain('Sətir 2: Çay (P-2)')
  })

  it('locks the form for a user without the write permission', async () => {
    stubApi(() => json(403, {}))
    postFilled('transfer')

    expect((await screen.findByRole('alert')).textContent).toContain(az['inventory.forbidden'])
    expect(post().matches(':disabled')).toBe(true)
    expect(field(quantity).matches(':disabled')).toBe(true)
    await vi.waitFor(() => expect(hasUnsavedChanges()).toBe(false))
  })

  it.each([
    ['receipt', ['Sətir 1, Süd 1 L: miqdarı yazın.', 'Sətir 1, Süd 1 L: vahidin maya dəyərini yazın.']],
    ['issue', ['Sətir 1, Süd 1 L: miqdarı yazın.']],
    ['transfer', ['Sətir 1, Süd 1 L: miqdarı yazın.']],
  ] as const)('names the product of an empty box on a %s, and a click goes to it (decision 174)', (kind, expected) => {
    stubApi()
    show(kind)
    fireEvent.click(field('Məhsul (sətir 1)'))

    fireEvent.click(post())

    for (const said of expected) expect(within(screen.getByRole('alert')).getByRole('button', { name: said })).toBeTruthy()
    const last = expected[expected.length - 1]
    fireEvent.click(within(screen.getByRole('alert')).getByRole('button', { name: last }))
    expect(document.activeElement).toBe(field(expected.length > 1 ? unitCost : quantity))
    expect(dialog()).toBeNull()
  })

  it('names what is missing or wrong and asks nothing', () => {
    const calls = stubApi()
    show('receipt')

    fireEvent.click(post())
    const gaps = screen.getByRole('alert').textContent
    for (const part of ['Anbar', 'Məhsul (sətir 1)', quantity, unitCost]) expect(gaps).toContain(part)

    fill('receipt')
    type(quantity, '0')
    type(unitCost, '1,23456')
    fireEvent.click(post())

    const wrong = screen.getByRole('alert').textContent
    expect(wrong).toContain('Sətir 1, Süd 1 L: miqdar «0». Sıfırdan böyük rəqəm yazın')
    expect(wrong).toContain('vahidin maya dəyəri «1,23456». 0 və ya müsbət rəqəm yazın')
    expect(dialog()).toBeNull()
    expect(calls).toHaveLength(0)
  })

  it('brings a refusal and the list of what is missing into view, and stays put while typing (GH #946)', async () => {
    const view = watchScrolling()
    stubApi(() =>
      json(409, {
        title: 'Only 1 of A-1 Süd in stock; 2.5 requested.',
        code: 'inventory.insufficient_stock',
        productCode: 'A-1',
        productName: 'Süd',
        available: '1',
        requested: '2.5',
      }),
    )
    show('transfer')
    fireEvent.click(post())
    expect(view.scrolled).toHaveBeenLastCalledWith(screen.getByRole('alert'))

    // Pressed again further down the page: the list comes back into view.
    view.scrolled.mockClear()
    fireEvent.click(post())
    expect(view.scrolled).toHaveBeenLastCalledWith(screen.getByRole('alert'))

    view.scrolled.mockClear()
    fill('transfer')
    expect(view.scrolled).not.toHaveBeenCalled()

    fireEvent.click(post())
    confirm()
    await screen.findByRole('alert')
    expect(view.scrolled).toHaveBeenLastCalledWith(screen.getByRole('alert'))
    view.restore()
  })

  it('refuses a transfer into its own warehouse', () => {
    const calls = stubApi()
    show('transfer')
    fill('transfer')
    type(az['posting.to'], 'w-1')

    fireEvent.click(post())

    expect(screen.getByRole('alert').textContent).toContain(az['posting.sameWarehouse'])
    expect(dialog()).toBeNull()
    expect(calls).toHaveLength(0)
  })

  it('holds unsaved work until it is posted', async () => {
    stubApi(posted)
    show('issue')
    expect(hasUnsavedChanges()).toBe(false)

    fill('issue')
    expect(hasUnsavedChanges()).toBe(true)

    fireEvent.click(post())
    confirm()
    await screen.findByRole('status')
    await vi.waitFor(() => expect(hasUnsavedChanges()).toBe(false))
  })

  it('has no accessibility violations', async () => {
    stubApi()
    show('transfer')

    expect(await violations()).toEqual([])
  })
})

/** The post's answer as the server gives it: a number, a date, warnings, and two movements per moved line of a transfer. */
const movement = (quantity: string, unitCost: string, total: string) => ({
  quantity,
  unitCost,
  totalCost: { amount: total, currency: 'AZN' },
})

const ANSWERS = {
  receipt: {
    number: 'MD/2026/0007',
    title: az['nav.item.goodsReceipt'],
    warning: 'unit_cost_zero',
    sentence: az['stockDoc.zeroCost.receipt'],
    movements: [movement('2.5', '1.2', '3.00'), movement('2.5', '0.0000', '0.00')],
  },
  issue: {
    number: 'MX/2026/0007',
    title: az['nav.item.goodsIssue'],
    warning: 'issue_cost_zero',
    sentence: az['stockDoc.zeroCost.issue'],
    movements: [movement('-2.5', '1.2', '-3.00'), movement('-2.5', '0', '0.00')],
  },
  transfer: {
    number: 'YR/2026/0007',
    title: az['nav.item.transfer'],
    warning: 'issue_cost_zero',
    sentence: az['stockDoc.zeroCost.issue'],
    movements: [
      movement('-2.5', '1.2', '-3.00'),
      movement('2.5', '1.2', '3.00'),
      movement('-2.5', '0', '0.00'),
      movement('2.5', '0', '0.00'),
    ],
  },
} as const

describe.each(['receipt', 'issue', 'transfer'] as const)('what a posted %s says about itself (GH #772)', (kind) => {
  const answer = ANSWERS[kind]
  const box = (label: string) => screen.queryByLabelText<HTMLInputElement>(label)
  const fieldValue = (label: string) => screen.getByLabelText<HTMLInputElement>(label).value

  function postTwoLines(body: Record<string, unknown>) {
    stubApi(() => json(201, { documentId: 'd-1', ...body }))
    show(kind)
    fill(kind)
    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    fireEvent.click(field('Məhsul (sətir 2)'))
    type(`${az['posting.quantity']} (sətir 2)`, '2,5')
    if (kind === 'receipt') type(`${az['posting.unitCost']} (sətir 2)`, '0')
    // A new document has no number yet; only a receipt's date is chosen before posting (GH #786).
    expect(box(az['journal.column.number'])).toBeNull()
    expect(box(az['journal.column.date']) !== null).toBe(kind === 'receipt')
    fireEvent.click(post())
    confirm()
  }

  it('shows the number and date after posting, and names the line that cost 0', async () => {
    postTwoLines({
      number: answer.number,
      documentDate: '2026-12-22',
      status: 'posted',
      warnings: [answer.warning],
      movements: answer.movements,
    })
    await screen.findByRole('status')

    expect(fieldValue(az['journal.column.number'])).toBe(answer.number)
    // With no type the stylesheet's input rule misses the box and the browser draws its own (GH #881).
    expect(screen.getByLabelText(az['journal.column.number']).getAttribute('type')).toBe('text')
    expect(fieldValue(az['journal.column.date'])).toContain('2026')
    expect(screen.getByRole('heading', { level: 2 }).textContent).toBe(`${answer.title} ${answer.number}`)
    expect(screen.getAllByRole('alert').map((alert) => alert.textContent)).toEqual([
      answer.sentence.replace('{line}', '2').replace('{product}', 'Süd 1 L'),
    ])
  })

  it('names the row as on screen and its product when a blank line stands above the line that cost 0 (GH #1769)', async () => {
    let narrow = false
    const turned = new Set<() => void>()
    vi.stubGlobal('matchMedia', (query: string) => ({
      get matches() {
        return narrow && query === 'screen and (max-width: 600px)'
      },
      addEventListener: (_: string, changed: () => void) => turned.add(changed),
      removeEventListener: (_: string, changed: () => void) => turned.delete(changed),
    }))
    stubApi(() => json(201, { documentId: 'd-1', warnings: [answer.warning], movements: answer.movements }))
    show(kind)
    fill(kind)
    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    fireEvent.click(field('Məhsul (sətir 3)'))
    type(`${az['posting.quantity']} (sətir 3)`, '2,5')
    if (kind === 'receipt') type(`${az['posting.unitCost']} (sətir 3)`, '0')
    // Narrowed to a phone, where the blank row stays on screen and is not sent.
    narrow = true
    act(() => turned.forEach((changed) => changed()))
    fireEvent.click(post())
    confirm()
    await screen.findByRole('status')

    expect(screen.getAllByRole('alert').map((alert) => alert.textContent)).toEqual([
      answer.sentence.replace('{line}', '3').replace('{product}', 'Süd 1 L'),
    ])
  })

  it('shows no number or date box and no warning for a stored answer from before numbering', async () => {
    postTwoLines({ movements: answer.movements })
    await screen.findByRole('status')

    expect([box(az['journal.column.number']), box(az['journal.column.date'])]).toEqual([null, null])
    expect(screen.getByRole('status').textContent).toBe(az['posting.done'].replace('{journal}', answer.title))
    expect(screen.getByRole('heading', { level: 2 }).textContent).toBe(answer.title)
    expect(screen.queryAllByRole('alert')).toEqual([])
  })
})

describe('the date of a goods receipt (GH #786)', () => {
  const dateBox = () => screen.getByLabelText(az['journal.column.date']) as HTMLInputElement
  const shownToday = () => waitFor(() => expect(dateBox().value).not.toBe(''))
  afterEach(() => {
    calendarToday = TODAY
  })

  it('reads the date again on Post and leaves an untouched one to the server', async () => {
    const calls = stubApi(posted)
    show('receipt')
    await shownToday()
    fill('receipt')
    calendarToday = '2026-12-23'
    await act(async () => fireEvent.click(post()))

    await waitFor(() => expect(dateBox().value).toBe('2026-12-23'))
    await act(async () => confirm())
    await waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0].body).not.toHaveProperty('documentDate')
  })

  it('says which product was counted, and when', async () => {
    stubApi(() =>
      json(409, {
        code: 'inventory.counted_since',
        detail: 'x',
        productCode: 'P-7',
        productName: 'Çay',
        countedOn: '2026-12-20',
      }),
    )
    show('receipt')
    await shownToday()
    fill('receipt')
    type(az['journal.column.date'], '2026-12-19')
    fireEvent.click(post())
    await act(async () => confirm())

    const said = (await screen.findByRole('alert')).textContent
    expect(said).toContain('P-7 Çay bu anbarda')
    expect(said).toContain('inventarizasiya edilib, ona görə bu mədaxil artıq nəzərə alınıb.')
  })

  it('says which product has opening stock of a later date, and from when', async () => {
    stubApi(() =>
      json(409, {
        code: 'inventory.opened_since',
        detail: 'x',
        productCode: 'P-7',
        productName: 'Çay',
        openedOn: '2026-12-20',
      }),
    )
    show('receipt')
    await shownToday()
    fill('receipt')
    type(az['journal.column.date'], '2026-12-19')
    fireEvent.click(post())
    await act(async () => confirm())

    const said = (await screen.findByRole('alert')).textContent
    expect(said).toContain('P-7 Çay məhsulunun bu anbarda 20.12.2026 tarixli ilkin qalığı var')
  })

  it('lists every line a later count or opening stock covers (decision 174)', async () => {
    const counted = { code: 'inventory.counted_since', productCode: 'P-7', productName: 'Çay', countedOn: '2026-12-20', line: 0 }
    const opened = { code: 'inventory.opened_since', productCode: 'P-8', productName: 'Qənd', openedOn: '2026-12-21', line: 1 }
    stubApi(() =>
      json(409, {
        ...counted,
        errors: { '/lines/0/productId': ['x'], '/lines/1/productId': ['x'] },
        covered: [counted, opened],
      }),
    )
    show('receipt')
    await shownToday()
    fill('receipt')
    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    fireEvent.click(field('Məhsul (sətir 2)'))
    type(`${az['posting.quantity']} (sətir 2)`, '1')
    type(`${az['posting.unitCost']} (sətir 2)`, '1')
    type(az['journal.column.date'], '2026-12-19')
    fireEvent.click(post())
    await act(async () => confirm())

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(az['refusalFacts.inventory.covered.several'])
    const items = within(alert).getAllByRole('listitem').map((item) => item.textContent)
    expect(items).toHaveLength(2)
    expect(items[0]).toContain('Sətir 1: P-7 Çay')
    expect(items[1]).toContain('Sətir 2: P-8 Qənd')
  })

  it('is the company\'s today until another is chosen, and is what gets posted', async () => {
    const calls = stubApi(posted)
    show('receipt')
    await shownToday()
    expect(dateBox().value).toBe(TODAY)

    type(az['journal.column.date'], '2026-12-19')
    fill('receipt')
    fireEvent.click(post())
    await act(async () => confirm())

    expect(calls[0].body.documentDate).toBe('2026-12-19')
  })

  it.each(['issue', 'transfer'] as const)('is not asked for on a %s, and none is sent', async (kind) => {
    const calls = stubApi(posted)
    show(kind)
    await act(async () => {})
    expect(screen.queryByLabelText(az['journal.column.date'])).toBeNull()

    fill(kind)
    fireEvent.click(post())
    await act(async () => confirm())

    expect(calls[0].body).not.toHaveProperty('documentDate')
  })

  it.each([
    ['2026-12-23', az['refusal.inventory.date_in_future']],
    ['1999-12-31', az['refusal.inventory.date_before_floor']],
  ])('refuses %s before asking', async (date, sentence) => {
    const calls = stubApi(posted)
    show('receipt')
    await shownToday()
    fill('receipt')
    type(az['journal.column.date'], date)
    fireEvent.click(post())

    expect(dialog()).toBeNull()
    expect(screen.getByRole('alert').textContent).toContain(sentence)
    expect(calls).toHaveLength(0)
  })

  it.each([
    ['2026-11-21', 'posting.confirm.ledger'],
    ['2026-11-20', 'posting.confirm.farBack'],
  ] as const)('confirms %s with %s', async (date, key) => {
    stubApi(posted)
    show('receipt')
    await shownToday()
    fill('receipt')
    type(az['journal.column.date'], date)
    fireEvent.click(post())

    expect(dialog()!.textContent).toContain(az[key])
  })

  it.each([
    ['receipt', '2026-11-21', 'posting.confirm.receipt'],
    ['receipt', '2026-11-20', 'posting.confirm.receiptFarBack'],
    ['issue', null, 'posting.confirm.ledger'],
  ] as const)('tells who may cancel a receipt: a %s of %s asks with %s', async (kind, date, key) => {
    rights.push('inventory.receipt.cancel')
    stubApi(posted)
    show(kind)
    if (date) await shownToday()
    fill(kind)
    if (date) type(az['journal.column.date'], date)
    fireEvent.click(post())

    expect(dialog()!.textContent).toContain(az[key])
  })
})

describe('what is missing is said only while it is missing (GH #881)', () => {
  const said = () => screen.queryByRole('alert')?.textContent ?? null
  const warehouse = az['form.field.warehouse']

  it.each(['receipt', 'issue'] as const)('drops each field of a %s as it is filled, and then the sentence', (kind) => {
    stubApi(posted)
    show(kind)
    fireEvent.click(post())
    expect(said()).toContain(`Doldurun: ${warehouse}, `)

    type(warehouse, 'w-1')
    expect(said()).not.toContain(warehouse)
    expect(said()).toContain('Məhsul (sətir 1)')

    fireEvent.click(field('Məhsul (sətir 1)'))
    type(quantity, '2')
    if (kind === 'receipt') type(unitCost, '1')
    expect(said()).toBeNull()
  })

  it('does not start naming a line added after the press', () => {
    stubApi(posted)
    show('issue')
    fireEvent.click(post())

    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))

    expect(said()).not.toContain('sətir 2')
  })

  it('drops "two different warehouses" once they differ', () => {
    stubApi(posted)
    show('transfer')
    fill('transfer')
    type(az['posting.to'], 'w-1')
    fireEvent.click(post())
    expect(said()).toBe(az['posting.sameWarehouse'])

    type(az['posting.to'], 'w-2')

    expect(said()).toBeNull()
  })

  it.each(['issue', 'transfer'] as const)('says the number and date of a new %s as text, not in a box', (kind) => {
    stubApi(posted)
    show(kind)

    for (const label of [az['journal.column.number'], az['journal.column.date']]) {
      expect(screen.queryByLabelText(label)).toBeNull()
      expect(screen.getByText(label).parentElement!.textContent).toBe(label + az['form.assignedOnPost'])
    }
  })

  it('says the number of a new receipt as text, and gives its date a box', () => {
    stubApi(posted)
    show('receipt')

    const number = az['journal.column.number']
    expect(screen.queryByLabelText(number)).toBeNull()
    expect(screen.getByText(number).parentElement!.textContent).toBe(number + az['form.assignedOnPost'])
    expect(screen.getByLabelText(az['journal.column.date']).getAttribute('type')).toBe('date')
  })
})

describe('a company that pays no VAT (decision 195)', () => {
  afterEach(() => {
    vatPayer = true
    cleanup()
    vi.unstubAllGlobals()
  })

  it('is asked on the goods receipt for the price it paid, never for a cost without VAT', async () => {
    vatPayer = false
    stubApi()
    show('receipt')

    await screen.findByText(az['posting.unitCost.hint.noVat'])
    expect(field(`${az['posting.unitCost.noVat']} (sətir 1)`)).toBeTruthy()
    expect(document.body.textContent).not.toContain('ƏDV-siz')
  })
})
