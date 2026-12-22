import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import type { PostingKind } from './api'
import { StockPostingForm } from './StockPostingForm'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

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

type Call = { method: string; path: string; key: string | null; body: Record<string, unknown> }

/** Answers each request with the next of `answers` (the last one repeats) and keeps every call. */
function stubApi(...answers: (() => Response | Promise<Response>)[]) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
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
  cleanup()
  vi.unstubAllGlobals()
})
beforeEach(() => resetUnsavedChanges())

describe('stock posting forms (ERPCO-249)', () => {
  it.each([
    ['receipt', '/api/inventory/receipts', null, '1.2'],
    ['issue', '/api/inventory/issues', null, null],
    ['transfer', '/api/inventory/transfers', 'w-2', null],
  ] as const)('posts a %s with decimal strings and its own keys', async (kind, path, targetWarehouseId, cost) => {
    const calls = stubApi(posted)

    postFilled(kind)

    expect((await screen.findByRole('status')).textContent).toBe(az['posting.done'])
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
    postFilled('receipt')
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

    expect(await screen.findByText(az['posting.alreadyPosted'])).toBeTruthy()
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
    expect(alert).toContain('A-1 Süd')
    expect(alert).not.toContain('Only')
    expect(post().matches(':disabled')).toBe(false)
    expect((field(quantity) as HTMLInputElement).disabled).toBe(false)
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

  it('locks the form for a user without the write permission', async () => {
    stubApi(() => json(403, {}))
    postFilled('transfer')

    expect((await screen.findByRole('alert')).textContent).toContain(az['inventory.forbidden'])
    expect(post().matches(':disabled')).toBe(true)
    expect(field(quantity).matches(':disabled')).toBe(true)
    await vi.waitFor(() => expect(hasUnsavedChanges()).toBe(false))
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
    expect(wrong).toContain('sıfırdan böyük')
    expect(wrong).toContain('maya dəyəri sıfır və ya müsbət')
    expect(dialog()).toBeNull()
    expect(calls).toHaveLength(0)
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
