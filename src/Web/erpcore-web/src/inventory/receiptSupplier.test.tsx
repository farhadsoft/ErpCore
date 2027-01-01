import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import type { DocumentKind } from './api'
import { StockDocumentView } from './StockDocumentView'
import { StockPostingForm } from './StockPostingForm'

/* GH #81, money out PR 1: a receipt takes a supplier, their number and a comment; an issue takes a comment. */

// The first test of a file loads the whole form: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const auth = vi.hoisted(() => ({ permissions: ['*'] }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: auth.permissions } }),
}))

vi.mock('../metadata/useRecordNames', () => ({ useRecordSummaries: () => ({}) }))

// The picker has its own tests; here a choice is one click.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: (props: {
    entity: string
    ariaLabel: string
    label: string
    opener?: { text: string }
    onChange: (id: string, label: string) => void
  }) => (
    <button
      type="button"
      aria-label={props.opener?.text ?? props.ariaLabel}
      onClick={() => (props.entity === 'supplier' ? props.onChange('s-1', 'Alfa MMC') : props.onChange('p-1', 'Süd 1 L'))}
    >
      {props.label || '…'}
    </button>
  ),
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({ ariaLabel, onChange }: { ariaLabel: string; onChange: (id: string, label: string) => void }) => (
    <button type="button" aria-label={ariaLabel} onClick={() => onChange('w-1', 'Əsas anbar')} />
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

let sent: Record<string, unknown>[] = []
let answer: () => Response

beforeEach(() => {
  resetUnsavedChanges()
  auth.permissions = ['*']
  sent = []
  answer = () => json(201, { documentId: 'd-1', movements: [] })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (pathname === '/api/identity/company/calendar') return json(200, { today: '2026-12-24' })
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/inventory/warehouses') return json(200, [])
      if (pathname === '/api/inventory/documents/d-1')
        return json(200, {
          id: 'd-1',
          kind: 'receipt',
          number: 'MD/2026/0001',
          documentDate: '2026-12-24',
          status: 'posted',
          warehouseId: 'w-1',
          targetWarehouseId: null,
          comment: 'iki qutu',
          supplierName: 'Alfa MMC',
          supplierDocumentNumber: 'QA-15',
          lines: [],
        })
      if (init?.method !== 'POST') return json(404, { title: 'Not stubbed' })
      sent.push(JSON.parse(String(init.body)) as Record<string, unknown>)
      return answer()
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = (node: React.ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>{node}</main>
    </IntlProvider>,
  )
const form = (kind: DocumentKind) => show(<StockPostingForm kind={kind} onClose={() => {}} />)
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

function fill(kind: DocumentKind) {
  press(az['form.field.warehouse'])
  // A phone has no empty line: one button under the table adds it (ERPCO-946).
  press(screen.queryByRole('button', { name: az['count.find.add'] }) ? az['count.find.add'] : `${az['form.line.product']} (sətir 1)`)
  type(`${az['posting.quantity']} (sətir 1)`, '2')
  if (kind === 'receipt') type(`${az['posting.unitCost']} (sətir 1)`, '10')
}
const ask = () => fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
const question = () => screen.getByRole('alertdialog')
async function confirm() {
  fireEvent.click(within(question()).getByRole('button', { name: az['journal.confirm.yes'] }))
  await waitFor(() => expect(sent).toHaveLength(1))
}

describe('the supplier of a receipt (GH #81)', () => {
  it('sends the supplier, their number and the comment, and shows them in the question', async () => {
    form('receipt')
    fill('receipt')
    press(az['form.field.supplier'])
    type(az['form.field.supplierDocument'], ' QA-15 ')
    type(az['form.field.comment'], ' iki qutu ')
    ask()

    for (const said of ['Alfa MMC', 'QA-15', 'iki qutu']) expect(within(question()).getByText(said)).toBeTruthy()
    await confirm()
    expect(sent[0]).toMatchObject({ supplierId: 's-1', supplierDocumentNumber: 'QA-15', comment: 'iki qutu' })
  })

  it('sends neither the number nor the comment when they are left empty', async () => {
    form('receipt')
    fill('receipt')
    press(az['form.field.supplier'])
    type(az['form.field.comment'], '  ')
    ask()
    await confirm()

    expect(sent[0]).toHaveProperty('supplierId', 's-1')
    for (const field of ['supplierDocumentNumber', 'comment']) expect(sent[0]).not.toHaveProperty(field)
  })

  it('asks for the supplier before it posts a receipt', async () => {
    form('receipt')
    fill('receipt')
    ask()

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(screen.getByRole('alert').textContent).toBe(az['form.required'].replace('{fields}', az['form.field.supplier']))

    press(az['form.field.supplier'])
    ask()
    await confirm()
    expect(sent[0]).toMatchObject({ supplierId: 's-1' })
  })

  it('sends the comment of an issue, which has no supplier', async () => {
    form('issue')
    expect(screen.queryByLabelText(az['form.field.supplier'])).toBeNull()
    expect(screen.queryByLabelText(az['form.field.supplierDocument'])).toBeNull()
    fill('issue')
    type(az['form.field.comment'], 'sınıq')
    ask()
    await confirm()

    expect(sent[0]).toMatchObject({ comment: 'sınıq' })
  })

  it('offers none of them on a transfer, which the server refuses with a comment', () => {
    form('transfer')

    for (const key of ['form.field.supplier', 'form.field.supplierDocument', 'form.field.comment'] as const)
      expect(screen.queryByLabelText(az[key])).toBeNull()
  })

  it('leaves the supplier out for a member who cannot read partners, and still posts', async () => {
    auth.permissions = ['inventory.read', 'inventory.write']
    form('receipt')

    expect(screen.queryByLabelText(az['form.field.supplier'])).toBeNull()
    expect(screen.queryByText(az['posting.supplier.hint'])).toBeNull()
    expect(screen.getByLabelText(az['form.field.supplierDocument'])).toBeTruthy()

    fill('receipt')
    ask()
    await confirm()
    expect(sent[0]).not.toHaveProperty('supplierId')
  })

  it('counts a typed comment as unsaved work and stops at what the columns hold', () => {
    form('receipt')
    expect(hasUnsavedChanges()).toBe(false)
    type(az['form.field.comment'], 'a')

    expect(hasUnsavedChanges()).toBe(true)
    expect(screen.getByLabelText<HTMLInputElement>(az['form.field.comment']).maxLength).toBe(500)
    expect(screen.getByLabelText<HTMLInputElement>(az['form.field.supplierDocument']).maxLength).toBe(64)
  })

  it('names the receipt by date and supplier and says both ways out when the books are closed (decision 224)', async () => {
    answer = () => json(400, { title: 'Refused.', code: 'identity.period_closed', closedUntil: '2026-12-31', errors: {} })
    form('receipt')
    fill('receipt')
    press(az['form.field.supplier'])
    await waitFor(() => expect(document.querySelector<HTMLInputElement>('input[type="date"]')!.value).toBe('2026-12-24'))
    ask()
    await confirm()

    const said = az['form.postClosed']
      .replace('{document}', az['nav.item.goodsReceipt'])
      .replace('{of}', '24.12.2026, Alfa MMC')
      .replace('{closed}', '31.12.2026')
    expect((await screen.findByRole('alert')).textContent).toContain(said)
  })

  it('says why a supplier was refused, in the app language', async () => {
    answer = () => json(409, { title: 'This supplier is not active.', code: 'inventory.supplier_inactive', errors: {} })
    form('receipt')
    fill('receipt')
    press(az['form.field.supplier'])
    ask()
    await confirm()

    expect((await screen.findByRole('alert')).textContent).toContain(az['refusal.inventory.supplier_inactive'])
  })

  it('shows the supplier and their number on the posted receipt', async () => {
    show(<StockDocumentView kind="receipt" id="d-1" onClose={() => {}} />)

    expect((await screen.findByLabelText<HTMLInputElement>(az['form.field.supplier'])).value).toBe('Alfa MMC')
    expect(screen.getByLabelText<HTMLInputElement>(az['form.field.supplierDocument']).value).toBe('QA-15')
    expect(screen.getByLabelText<HTMLTextAreaElement>(az['form.field.comment']).value).toBe('iki qutu')
  })

  it('has no accessibility violations', async () => {
    form('receipt')

    expect((await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })).violations).toEqual([])
  })
})

describe('a receipt on a phone (ERPCO-810)', () => {
  beforeEach(() =>
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    })),
  )
  const sum = () => document.querySelector<HTMLElement>('.document-primary > .bar-sum')!
  const lines = (n: number) => az['form.bar.lines'].replace('{n}', String(n))
  const notes = () => document.querySelector<HTMLDetailsElement>('.filling-notes')

  it('keeps the amount and the number of lines in the bar', () => {
    form('receipt')
    expect(sum().textContent).toContain(lines(0))
    fill('receipt')

    expect(sum().textContent).toContain(az['form.totals.net'])
    expect(sum().querySelector('b')!.textContent).toMatch(/20[.,]00/)
    expect(sum().textContent).toContain(lines(1))
  })

  it('says only the number of lines to a member who may not see the cost', () => {
    auth.permissions = ['inventory.write', 'inventory.post']
    form('receipt')
    fill('receipt')

    expect(sum().textContent).toBe(lines(1))
  })

  it('folds the notes over the fields into one closed line that says how many there are', () => {
    form('receipt')

    const folded = notes()!
    expect(folded.open).toBe(false)
    const paragraphs = folded.querySelectorAll(':scope > p')
    // The opening-stock note, the unit cost, the supplier and the comment.
    expect(paragraphs).toHaveLength(4)
    expect(folded.querySelector('summary')!.textContent).toBe(az['form.howTo'].replace('{n}', '4'))
  })

  it('leaves a wide screen with its paragraphs and no sum', () => {
    vi.unstubAllGlobals()
    form('receipt')

    expect(notes()).toBeNull()
    expect(sum()).toBeNull()
    expect(screen.getByText(az['posting.unitCost.hint'])).toBeTruthy()
  })
})

