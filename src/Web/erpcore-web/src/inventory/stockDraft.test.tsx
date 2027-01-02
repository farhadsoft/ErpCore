import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentWindowContext } from '../components/documentWindows'
import { WindowPane } from '../components/WindowPane'
import { parseChoice, rememberChoice, storedChoice } from '../employees/memory'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import type { DraftKind, StockDraft, StockDraftInput } from './api'
import { StockPostingForm } from './StockPostingForm'

/* ERPCO-832: a receipt and a transfer are saved before they are posted. The server here keeps one draft, with its version and its
 * keys, as the real one does. */

// The first test of a file loads the whole form: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const ALL = ['inventory.read', 'inventory.write', 'inventory.cost.read', 'parties.read']
const auth = vi.hoisted(() => ({ permissions: [] as string[], limited: false }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: {
      userId: 'u-1',
      email: 'a@example.com',
      tenantId: 't-a',
      permissions: auth.permissions,
      ...(auth.limited ? { restrictLocations: true, warehouseIds: ['w-1'] } : {}),
    },
  }),
}))

vi.mock('../metadata/useRecordNames', () => ({
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: 'SD-1', unit: 'C62' }, 'p-2': { name: 'Çörək', code: null, unit: 'C62' } }),
}))

// The pickers have their own tests; here a choice is one click.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: (props: {
    entity: string
    ariaLabel: string
    label: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <input
      type="text"
      readOnly
      aria-label={props.ariaLabel}
      disabled={props.disabled}
      value={props.label}
      onClick={() => (props.entity === 'supplier' ? props.onChange('f-1', 'Alfa MMC') : props.onChange('p-1', 'Süd 1 L'))}
    />
  ),
}))
vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: (props: { ariaLabel: string; value: string; disabled?: boolean; onChange: (id: string, label: string) => void }) => (
    <select
      aria-label={props.ariaLabel}
      value={props.value}
      disabled={props.disabled}
      onChange={(event) => props.onChange(event.target.value, 'Əsas anbar')}
    >
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const refusal = (status: number, code: string, more: object = {}) =>
  new Response(JSON.stringify({ title: code, status, code, ...more }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  })

const DRAFTS = '/api/inventory/documents/drafts'
type Call = { method: string; path: string; key: string | null; body: Record<string, unknown> }
type Trouble = { at: string; answer?: () => Response }

/** What the server holds. */
let stored: StockDraft | null
let made: number
let postedId: string | null
let calls: Call[]
let byKey: Map<string, string>
/** The next call of a step ("create", "save", "post", "read") is refused, or without `answer` done and its answer lost. */
let trouble: Trouble[]

const hold = (input: StockDraftInput, id: string, version: number): StockDraft => ({
  ...input,
  id,
  version,
  // The draft's date: the one a receipt was sent with, else the day of the save.
  savedOn: input.documentDate ?? '2026-12-28',
  ageDays: 0,
  old: false,
  deletionMarked: stored?.deletionMarked ?? false,
  supplierName: input.supplierId ? 'Alfa MMC' : null,
  lineCount: input.lines.length,
  lines: input.lines.map((line, index) => ({
    ...line,
    id: `${id}-v${version}-${index}`,
    // The columns keep four decimals.
    quantity: line.quantity && Number(line.quantity).toFixed(4),
    unitCost: line.unitCost && Number(line.unitCost).toFixed(4),
    costTyped: line.unitCost !== null || line.id !== undefined,
  })),
})

const draftOf = (kind: DraftKind, more: Partial<StockDraftInput> = {}): StockDraft =>
  hold(
    {
      kind,
      warehouseId: 'w-1',
      targetWarehouseId: kind === 'transfer' ? 'w-2' : null,
      supplierId: kind === 'receipt' ? 'f-1' : null,
      supplierDocumentNumber: kind === 'receipt' ? 'A-7' : null,
      comment: null,
      employeeId: null,
      lines: [
        { productId: 'p-1', quantity: '10', unitCost: kind === 'receipt' ? '1.25' : null },
        { productId: 'p-2', quantity: '4', unitCost: kind === 'receipt' ? '2' : null },
      ],
      ...more,
    },
    's-1',
    1,
  )

/** The draft as a user without the right to see costs reads it. */
const answered = (draft: StockDraft) =>
  auth.permissions.includes('inventory.cost.read')
    ? draft
    : { ...draft, lines: draft.lines.map((line) => ({ ...line, unitCost: undefined })) }

function serve(call: Call): { step: string; answer: () => Response } {
  const { method, path, key, body } = call
  const gone = () => refusal(409, 'inventory.draft_posted', { documentId: postedId })
  if (method === 'POST' && path === DRAFTS) {
    return {
      step: 'create',
      answer: () => {
        const again = byKey.get(key!)
        if (!again) {
          made += 1
          stored = hold(body as StockDraftInput, `s-${made}`, 1)
          byKey.set(key!, JSON.stringify(answered(stored)))
        }
        return new Response(byKey.get(key!), { status: 201, headers: { 'Content-Type': 'application/json' } })
      },
    }
  }
  if (method === 'PUT') {
    return {
      step: 'save',
      answer: () => {
        if (postedId) return gone()
        if (body.version !== stored!.version) return refusal(409, 'inventory.draft_stale')
        stored = hold(body as StockDraftInput, stored!.id, stored!.version + 1)
        return json(200, answered(stored))
      },
    }
  }
  if (path.endsWith('-for-deletion')) {
    return {
      step: 'mark',
      answer: () => {
        stored = { ...stored!, deletionMarked: path.endsWith('/mark-for-deletion'), version: stored!.version + 1 }
        return json(200, answered(stored))
      },
    }
  }
  if (method === 'POST' && path === `${DRAFTS}/${stored?.id}/post`) {
    return {
      step: 'post',
      answer: () => {
        if (postedId) return gone()
        if (body.version !== stored!.version) return refusal(409, 'inventory.draft_stale')
        postedId = stored!.id
        return json(201, { documentId: postedId, number: 'MD-000031', documentDate: '2026-12-28', movements: [] })
      },
    }
  }
  if (method === 'GET' && path === `${DRAFTS}/s-1`) {
    return { step: 'read', answer: () => (postedId ? gone() : json(200, answered(stored!))) }
  }
  return { step: 'other', answer: () => json(201, { documentId: 'd-9', movements: [] }) }
}

const steps = () => calls.map((call) => serve(call).step)
const bodies = (step: string) => calls.filter((call) => serve(call).step === step).map((call) => call.body)

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
  auth.permissions = ALL
  auth.limited = false
  stored = null
  made = 0
  postedId = null
  calls = []
  byKey = new Map()
  trouble = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname: path } = new URL(String(input), window.location.origin)
      if (path === '/api/identity/company/calendar') return json(200, { today: '2026-12-28' })
      if (path === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (path === '/api/identity/employees')
        return json(200, [
          { id: 'e-1', name: 'Aysel', warehouseId: null, userId: 'u-1', isActive: true },
          { id: 'e-2', name: 'Orxan', warehouseId: null, userId: null, isActive: true },
          { id: 'e-3', name: 'Tural', warehouseId: null, userId: null, isActive: false },
        ])
      if (path === '/api/sales/vat-status') return json(200, { isVatPayer: true })
      if (path === '/api/inventory/warehouses')
        return json(200, [
          { id: 'w-1', code: '01', name: 'Əsas anbar', isActive: true },
          { id: 'w-2', code: '02', name: 'Mağaza', isActive: true },
        ])
      if (path === '/api/inventory/documents/s-1')
        return json(200, {
          id: 's-1',
          kind: 'receipt',
          number: 'MD-000031',
          documentDate: '2026-12-28',
          status: 'posted',
          warehouseId: 'w-1',
          targetWarehouseId: null,
          comment: null,
          lines: [],
        })
      if (!path.startsWith('/api/inventory/documents/drafts') && (init?.method ?? 'GET') === 'GET') return json(404, { title: 'Not stubbed' })
      const call = {
        method: init?.method ?? 'GET',
        path,
        key: new Headers(init?.headers).get('Idempotency-Key'),
        body: JSON.parse(String(init?.body ?? '{}')) as Record<string, unknown>,
      }
      calls.push(call)
      const { step, answer } = serve(call)
      const at = trouble.findIndex((one) => one.at === step)
      if (at < 0) return answer()
      const [met] = trouble.splice(at, 1)
      if (met.answer) return met.answer()
      answer()
      throw new TypeError('Failed to fetch')
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const page = (kind: DraftKind, draftId: string | null, shown = true) => (
  <IntlProvider locale="az" messages={az} defaultLocale="en">
    <main>
      <WindowPane windowKey="document:1" shown={shown}>
        <DocumentWindowContext.Provider value={WINDOW}>
          <StockPostingForm kind={kind} draftId={draftId} onClose={onClose} />
        </DocumentWindowContext.Provider>
      </WindowPane>
    </main>
  </IntlProvider>
)
const onClose = vi.fn()
const WINDOW = { open: () => {}, close: () => {}, named: () => {} }

const field = (label: string) => screen.getByLabelText<HTMLInputElement>(label)
const type = (label: string, value: string) => fireEvent.change(field(label), { target: { value } })
const at = (key: 'posting.quantity' | 'posting.unitCost', line: number) => `${az[key]} (sətir ${line})`
const button = (name: string) => within(screen.getAllByRole('toolbar')[0]).getByRole('button', { name })
const heading = () => document.querySelector('.document-heading')!.textContent
const said = () => screen.getByRole('alert').textContent
const save = () => fireEvent.click(button(az['form.action.save']))
const yes = () => fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))
const post = () => {
  fireEvent.click(button(az['journal.action.post']))
  yes()
}
/** The form is ready again and says it is saved. */
const saved = () => waitFor(() => expect(heading()).toContain(az['stockDraft.saved']))

function fillReceipt() {
  type(az['form.field.warehouse'], 'w-1')
  fireEvent.click(field(az['form.field.supplier']))
  fireEvent.click(field('Məhsul (sətir 1)'))
  type(at('posting.quantity', 1), '2,5')
  type(at('posting.unitCost', 1), '1,2')
}

async function openDraft(kind: DraftKind = 'receipt', more: Partial<StockDraft> = {}) {
  stored = { ...draftOf(kind), ...more }
  const view = render(page(kind, 's-1'))
  await screen.findByLabelText(at('posting.quantity', 1))
  calls = []
  return view
}

describe('saving a draft (ERPCO-832)', () => {
  it('stores a new receipt without posting it, and says so', async () => {
    render(page('receipt', null))
    fillReceipt()
    expect(heading()).toContain(az['form.unsaved'])
    save()

    await saved()
    expect(heading()).toContain(az['sales.status.draft'])
    expect(heading()).not.toContain(az['form.unsaved'])
    expect(screen.getByRole('status').textContent).toBe(az['form.saved'])
    expect(hasUnsavedChanges()).toBe(false)
    expect(steps()).toEqual(['create'])
    expect(calls[0].key).toBeTruthy()
    expect(calls[0].body).toEqual({
      kind: 'receipt',
      warehouseId: 'w-1',
      targetWarehouseId: null,
      supplierId: 'f-1',
      supplierDocumentNumber: null,
      comment: null,
      employeeId: null,
      lines: [{ productId: 'p-1', quantity: '2.5', unitCost: '1.2' }],
    })
  })

  it('saves again over its own version, and sends nothing when nothing changed', async () => {
    render(page('receipt', null))
    fillReceipt()
    save()
    await saved()
    save()
    await screen.findByRole('status')
    expect(steps()).toEqual(['create'])

    type(at('posting.quantity', 1), '3')
    expect(hasUnsavedChanges()).toBe(true)
    fireEvent.keyDown(field(at('posting.quantity', 1)), { key: 's', ctrlKey: true })
    await saved()
    type(at('posting.quantity', 1), '4')
    save()
    await saved()
    expect(bodies('save').map((body) => body.version)).toEqual([1, 2])
  })

  it('takes a draft with gaps: only the warehouse is needed, and an empty line is left out', async () => {
    render(page('receipt', null))
    save()
    expect(said()).toContain(az['form.field.warehouse'])
    expect(said()).not.toContain(az['form.field.supplier'])
    expect(calls).toHaveLength(0)

    type(az['form.field.warehouse'], 'w-1')
    save()
    await saved()
    expect(calls[0].body).toMatchObject({ warehouseId: 'w-1', supplierId: null, lines: [] })
  })

  it('lists a number that is none with its row, and goes there', async () => {
    render(page('receipt', null))
    fillReceipt()
    type(at('posting.quantity', 1), '1,23456')
    save()

    expect(said()).toContain(az['stockDraft.fix'])
    expect(calls).toHaveLength(0)
    fireEvent.click(within(screen.getByRole('alert')).getByRole('button'))
    expect(document.activeElement).toBe(field(at('posting.quantity', 1)))
  })

  it('keeps what was typed when a colleague saved meanwhile', async () => {
    await openDraft()
    stored = { ...stored!, version: 5 }
    type(at('posting.quantity', 1), '11')
    save()

    await waitFor(() => expect(said()).toContain('dəyişdirilib'))
    expect(field(at('posting.quantity', 1)).value).toBe('11')
    expect(hasUnsavedChanges()).toBe(true)
    expect(stored.version).toBe(5)
  })
})

describe('a save whose answer was lost', () => {
  it('does not make a second draft when the form was changed since', async () => {
    trouble = [{ at: 'create' }]
    render(page('receipt', null))
    fillReceipt()
    save()
    await screen.findByRole('alert')
    type(at('posting.quantity', 1), '7')
    save()

    await saved()
    expect(made).toBe(1)
    expect(stored!.lines[0].quantity).toBe('7.0000')
  })

  it('is not left behind as a stray draft when the receipt is posted next', async () => {
    trouble = [{ at: 'create' }]
    render(page('receipt', null))
    fillReceipt()
    save()
    await screen.findByRole('alert')
    post()

    await waitFor(() => expect(postedId).toBe('s-1'))
    expect(made).toBe(1)
    expect(steps()).not.toContain('other')
  })

  it('goes on over its own version, but not over a colleague', async () => {
    await openDraft()
    trouble = [{ at: 'save' }]
    type(at('posting.quantity', 1), '11')
    save()
    await screen.findByRole('alert')
    type(at('posting.quantity', 1), '12')
    save()
    await saved()
    expect(stored!.lines[0].quantity).toBe('12.0000')

    trouble = [{ at: 'save' }]
    type(at('posting.quantity', 1), '13')
    save()
    await screen.findByRole('alert')
    stored = { ...stored!, version: stored!.version + 1, comment: 'başqası' }
    save()
    await waitFor(() => expect(said()).toContain('dəyişdirilib'))
    expect(stored.comment).toBe('başqası')
  })

  it('goes on when a later save never arrived at all', async () => {
    await openDraft()
    const offline = () => {
      throw new TypeError('Failed to fetch')
    }
    trouble = [{ at: 'save' }, { at: 'save', answer: offline }]
    for (const quantity of ['11', '12']) {
      type(at('posting.quantity', 1), quantity)
      save()
      await screen.findByRole('alert')
    }
    expect(stored!.lines[0].quantity).toBe('11.0000')
    type(at('posting.quantity', 1), '13')
    save()
    await saved()
    expect(stored!.lines[0].quantity).toBe('13.0000')
  })
})

describe('a post without a draft whose answer was lost', () => {
  it.each(['receipt', 'transfer'] as const)('takes no draft of the %s any more, only the same post', async (kind) => {
    trouble = [{ at: 'other' }, { at: 'other', answer: () => refusal(409, 'inventory.period_closed') }]
    render(page(kind, null))
    if (kind === 'receipt') fillReceipt()
    else {
      type(az['posting.from'], 'w-1')
      type(az['posting.to'], 'w-2')
      fireEvent.click(field('Məhsul (sətir 1)'))
      type(at('posting.quantity', 1), '2')
    }
    const refusesToSave = () => {
      save()
      expect(button(az['form.action.save']).dataset.offReason).toBe(az['stockDraft.postLost'])
      fireEvent.keyDown(field(at('posting.quantity', 1)), { key: 's', ctrlKey: true })
    }
    post()
    await screen.findByRole('alert')
    refusesToSave()
    expect(steps()).toEqual(['other'])

    // Another rule may refuse before the server looks for the first post: that says nothing about it.
    type(at('posting.quantity', 1), '3')
    post()
    await waitFor(() => expect(steps()).toEqual(['other', 'other']))
    await screen.findByRole('alert')
    refusesToSave()

    post()
    await waitFor(() => expect(heading()).toContain(az['sales.status.posted']))
    expect(steps()).toEqual(['other', 'other', 'other'])
    expect(made).toBe(0)
    expect(calls[0].body.sourceKey).toBeTruthy()
    expect(new Set(calls.map((call) => call.body.sourceKey)).size).toBe(1)
  })

  it('can still be saved when the server refused the post', async () => {
    trouble = [{ at: 'other', answer: () => refusal(409, 'inventory.period_closed') }]
    render(page('receipt', null))
    fillReceipt()
    post()
    await screen.findByRole('alert')
    save()
    await saved()
    expect(steps()).toEqual(['other', 'create'])
  })
})

describe('an opened draft', () => {
  it('shows what was saved, with the one sum the books will say', async () => {
    await openDraft()

    expect(field(az['form.field.warehouse']).value).toBe('w-1')
    expect(field(az['form.field.supplier']).value).toBe('Alfa MMC')
    expect(field(az['form.field.supplierDocument']).value).toBe('A-7')
    expect([1, 2].map((line) => field(at('posting.quantity', line)).value)).toEqual(['10', '4'])
    expect(heading()).toContain(az['stockDraft.saved'])
    expect(hasUnsavedChanges()).toBe(false)
    const foot = () => document.querySelector('.document-totals')!.textContent!.replace(/\s/g, ' ')
    await waitFor(() => expect(foot()).toBe(`${az['journal.column.amountNet']}20,50 ₼`))
  })

  it('posts the version that was read, with the date on screen', async () => {
    await openDraft()
    post()

    await waitFor(() => expect(heading()).toContain('MD-000031'))
    expect(steps()).toEqual(['post'])
    expect(calls[0].body).toEqual({ version: 1, documentDate: '2026-12-28' })
    expect(calls[0].key).toBeTruthy()
  })

  it('opens a receipt on the date it was saved with, not on today, and posts it so (ERPCO-1071)', async () => {
    await openDraft('receipt', { savedOn: '2026-12-20' })
    expect(field(az['journal.column.date']).value).toBe('2026-12-20')
    expect(hasUnsavedChanges()).toBe(false)
    post()

    await waitFor(() => expect(postedId).toBe('s-1'))
    expect(steps()).toEqual(['post'])
    expect(calls[0].body).toEqual({ version: 1, documentDate: '2026-12-20' })
  })

  it('shows the date a draft of another day keeps, and puts today only when asked (decision 229)', async () => {
    await openDraft('receipt', { savedOn: '2026-12-20' })
    const note = az['stockDraft.savedDate'].replace('{date}', '20.12.2026')
    const ask = await screen.findByRole('button', { name: az['stockDraft.useToday'] })
    expect(screen.getByText(note)).toBeTruthy()
    expect(field(az['journal.column.date']).value).toBe('2026-12-20')

    fireEvent.click(ask)
    expect(field(az['journal.column.date']).value).toBe('2026-12-28')
    expect(document.activeElement).toBe(field(az['journal.column.date']))
    expect(screen.queryByText(note)).toBeNull()
    save()
    await saved()

    expect(bodies('save')[0].documentDate).toBe('2026-12-28')
  })

  it('says nothing of the date of a draft saved today (decision 229)', async () => {
    await openDraft('receipt', { savedOn: '2026-12-28' })
    await waitFor(() => expect(field(az['journal.column.date']).max).toBe('2026-12-28'))

    expect(screen.queryByRole('button', { name: az['stockDraft.useToday'] })).toBeNull()
  })

  it('saves a chosen date with the draft', async () => {
    await openDraft()
    type(az['journal.column.date'], '2026-12-20')
    expect(heading()).toContain(az['form.unsaved'])
    save()
    await saved()

    expect(bodies('save')[0].documentDate).toBe('2026-12-20')
    expect(field(az['journal.column.date']).value).toBe('2026-12-20')
  })

  it('is saved and not changed after a save with the date box left empty', async () => {
    await openDraft()
    type(az['journal.column.date'], '')
    save()
    await saved()

    expect(bodies('save')[0]).not.toHaveProperty('documentDate')
    expect(field(az['journal.column.date']).value).toBe('2026-12-28')
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('opens on today for a member limited to warehouses, who writes today only (decision 94)', async () => {
    auth.limited = true
    await openDraft('receipt', { savedOn: '2026-12-20' })
    await waitFor(() => expect(field(az['journal.column.date']).value).toBe('2026-12-28'))
    post()

    await waitFor(() => expect(postedId).toBe('s-1'))
    expect(calls[0].body).toEqual({ version: 1 })
  })

  it('saves what was changed before it posts', async () => {
    await openDraft()
    type(at('posting.quantity', 1), '11')
    post()

    await waitFor(() => expect(postedId).toBe('s-1'))
    expect(steps()).toEqual(['save', 'post'])
    expect(bodies('post')[0].version).toBe(2)
  })

  it('does not post when that save is refused', async () => {
    await openDraft()
    type(at('posting.quantity', 1), '11')
    trouble = [{ at: 'save', answer: () => refusal(409, 'inventory.draft_stale') }]
    post()

    await waitFor(() => expect(said()).toContain('dəyişdirilib'))
    expect(steps()).toEqual(['save'])
    expect(postedId).toBeNull()
  })

  it('stays a saved draft when the posting is refused', async () => {
    await openDraft()
    trouble = [{ at: 'post', answer: () => refusal(409, 'inventory.period_closed') }]
    post()

    await screen.findByRole('alert')
    expect(heading()).toContain(az['stockDraft.saved'])
    expect(button(az['journal.action.post']).matches(':disabled')).toBe(false)
    post()
    await waitFor(() => expect(postedId).toBe('s-1'))
  })

  it('tells what a posted document still lacks', async () => {
    await openDraft('receipt', { supplierId: null, supplierName: null })
    fireEvent.click(button(az['journal.action.post']))

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(said()).toContain(az['form.field.supplier'])
  })

  it('is marked for deletion after a question, is not posted then, and can be taken back', async () => {
    await openDraft()
    fireEvent.click(button(az['journal.action.markDeleted']))
    expect(stored!.deletionMarked).toBe(false)
    yes()

    await waitFor(() => expect(heading()).toContain(az['journal.marked']))
    fireEvent.click(button(az['journal.action.post']))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    // It can still be changed.
    type(at('posting.quantity', 1), '11')
    save()
    await waitFor(() => expect(stored!.version).toBe(3))
    await waitFor(() => expect(button(az['journal.action.unmark']).matches(':disabled')).toBe(false))
    fireEvent.click(button(az['journal.action.unmark']))
    await waitFor(() => expect(heading()).toContain(az['sales.status.draft']))
    expect(stored!.deletionMarked).toBe(false)
  })

  it('is only shown to a user who may not write stock', async () => {
    auth.permissions = ['inventory.read', 'inventory.cost.read']
    await openDraft()

    expect(screen.getByText(az['stockDraft.viewOnly'])).toBeTruthy()
    for (const name of [az['form.action.save'], az['journal.action.post'], az['journal.action.markDeleted']]) {
      expect(screen.queryByRole('button', { name })).toBeNull()
    }
    expect(field(at('posting.quantity', 1)).matches(':disabled')).toBe(true)
    fireEvent.keyDown(document.body, { key: 's', ctrlKey: true })
    expect(calls).toHaveLength(0)
  })

  it('keeps a cost the user may not see, shows no sum, and takes a new cost', async () => {
    auth.permissions = ['inventory.read', 'inventory.write', 'parties.read']
    await openDraft()

    expect(screen.getAllByText(az['stockDraft.costKept'])).toHaveLength(2)
    expect(document.querySelector('.document-totals')).toBeNull()
    type(at('posting.quantity', 1), '11')
    type(at('posting.unitCost', 2), '3')
    save()
    await saved()
    expect(bodies('save')[0].lines).toEqual([
      { id: 's-1-v1-0', productId: 'p-1', quantity: '11', unitCost: null },
      { productId: 'p-2', quantity: '4', unitCost: '3' },
    ])
    expect(screen.getAllByText(az['stockDraft.costKept'])).toHaveLength(1)
    // The next save names the line by the id this one gave it.
    type(at('posting.quantity', 1), '12')
    save()
    await waitFor(() => expect(bodies('save')).toHaveLength(2))
    expect((bodies('save')[1].lines as object[])[0]).toMatchObject({ id: 's-1-v2-0' })
  })

  it('keeps that cost when another was typed and taken back', async () => {
    auth.permissions = ['inventory.read', 'inventory.write', 'parties.read']
    await openDraft()
    type(at('posting.unitCost', 1), '3')
    expect(screen.getAllByText(az['stockDraft.costKept'])).toHaveLength(1)
    type(at('posting.unitCost', 1), '')
    expect(screen.getAllByText(az['stockDraft.costKept'])).toHaveLength(2)
    expect(hasUnsavedChanges()).toBe(false)

    type(at('posting.quantity', 1), '11')
    save()
    await saved()
    expect((bodies('save')[0].lines as object[])[0]).toEqual({ id: 's-1-v1-0', productId: 'p-1', quantity: '11', unitCost: null })
  })

  it('stores another employee picked here, but does not count the one offered on opening', async () => {
    auth.permissions = [...ALL, 'identity.employees.read']
    await openDraft()
    await screen.findByRole('option', { name: 'Orxan' })
    expect(field(az['employee.label']).value).toBe('e-1')
    expect(hasUnsavedChanges()).toBe(false)

    type(az['employee.label'], 'e-2')
    expect(hasUnsavedChanges()).toBe(true)
    save()
    await saved()
    expect(bodies('save').map((body) => body.employeeId)).toEqual(['e-2'])
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('keeps the employee the draft names, whoever opens it and whatever this device chose last', async () => {
    auth.permissions = [...ALL, 'identity.employees.read']
    rememberChoice('u-1.t-a', 'e-1', 'Aysel')
    await openDraft('receipt', { employeeId: 'e-2', employeeName: 'Orxan' })
    await screen.findByRole('option', { name: 'Orxan' })
    await waitFor(() => expect(field(az['employee.label']).value).toBe('e-2'))
    expect(hasUnsavedChanges()).toBe(false)

    type(at('posting.quantity', 1), '11')
    save()
    await saved()
    post()
    await waitFor(() => expect(bodies('post')).toHaveLength(1))
    expect(bodies('save').map((body) => body.employeeId)).toEqual(['e-2'])
    expect(bodies('post').map((body) => body.employeeId)).toEqual(['e-2'])
    expect(parseChoice(storedChoice('u-1.t-a'))?.id).toBe('e-1')
  })

  it('stores another employee picked in place of the one the draft names', async () => {
    auth.permissions = [...ALL, 'identity.employees.read']
    await openDraft('transfer', { employeeId: 'e-2', employeeName: 'Orxan' })
    await screen.findByRole('option', { name: 'Orxan' })
    await waitFor(() => expect(field(az['employee.label']).value).toBe('e-2'))
    type(az['employee.label'], 'e-1')
    expect(hasUnsavedChanges()).toBe(true)
    save()
    await saved()
    expect(bodies('save').map((body) => body.employeeId)).toEqual(['e-1'])
  })

  it('offers the own name when the one the draft names was switched off', async () => {
    auth.permissions = [...ALL, 'identity.employees.read']
    await openDraft('receipt', { employeeId: 'e-3', employeeName: 'Tural' })
    await screen.findByRole('option', { name: 'Orxan' })
    expect(field(az['employee.label']).value).toBe('e-1')
  })

  it('keeps the employee of a draft first saved here when another is picked in another window', async () => {
    auth.permissions = [...ALL, 'identity.employees.read']
    render(page('receipt', null))
    await screen.findByRole('option', { name: 'Orxan' })
    fillReceipt()
    save()
    await saved()
    act(() => rememberChoice('u-1.t-a', 'e-2', 'Orxan'))
    expect(field(az['employee.label']).value).toBe('e-1')
    post()
    await waitFor(() => expect(bodies('post')).toHaveLength(1))
    expect(bodies('post')[0].employeeId).toBe('e-1')
  })

  it('lets go of the name of the draft when the server refuses it, not of the one the device remembers', async () => {
    auth.permissions = [...ALL, 'identity.employees.read']
    rememberChoice('u-1.t-a', 'e-1', 'Aysel')
    await openDraft('receipt', { employeeId: 'e-2', employeeName: 'Orxan' })
    await screen.findByRole('option', { name: 'Orxan' })
    trouble = [{ at: 'post', answer: () => refusal(422, 'identity.employee_inactive') }]
    post()
    await waitFor(() => expect(bodies('post')).toHaveLength(1))
    await waitFor(() => expect(screen.getByRole<HTMLSelectElement>('combobox', { name: az['employee.label'], hidden: true }).value).toBe('e-1'))
    expect(parseChoice(storedChoice('u-1.t-a'))?.id).toBe('e-1')
  })

  it('says why it could not be read, and reads again', async () => {
    stored = draftOf('receipt')
    trouble = [{ at: 'read', answer: () => refusal(500, 'server.failed') }]
    render(page('receipt', 's-1'))

    fireEvent.click(await screen.findByRole('button', { name: az['journal.retry'] }))
    expect(await screen.findByLabelText(at('posting.quantity', 1))).toBeTruthy()
  })
})

describe('a draft that somebody else changes', () => {
  const visitAgain = (view: ReturnType<typeof render>) => {
    view.rerender(page('receipt', 's-1', false))
    view.rerender(page('receipt', 's-1', true))
  }

  it('is read again when its window is shown again', async () => {
    const view = await openDraft()
    stored = { ...stored!, version: 2, lines: [{ ...stored!.lines[0], quantity: '99.0000' }] }
    visitAgain(view)
    await waitFor(() => expect(field(at('posting.quantity', 1)).value).toBe('99'))
  })

  it('stays as typed when something was', async () => {
    const view = await openDraft()
    type(at('posting.quantity', 1), '11')
    stored = { ...stored!, version: 2 }
    visitAgain(view)
    expect(field(at('posting.quantity', 1)).value).toBe('11')
    expect(steps()).not.toContain('read')
  })

  it('shows the document once it was posted: on opening, and when the window is shown again', async () => {
    const view = await openDraft()
    postedId = 's-1'
    visitAgain(view)
    expect(await screen.findByText(az['stockDoc.locked'])).toBeTruthy()
    cleanup()

    render(page('receipt', 's-1'))
    expect(await screen.findByText(az['stockDoc.locked'])).toBeTruthy()
  })

  it('says it was posted already when a save meets that', async () => {
    await openDraft()
    postedId = 's-1'
    type(at('posting.quantity', 1), '11')
    save()

    await waitFor(() => expect(said()).toBe(az['posting.alreadyPosted'].replace('{journal}', az['nav.item.goodsReceipt'])))
    expect(hasUnsavedChanges()).toBe(false)
  })
})

describe('a transfer draft', () => {
  it('is saved with both warehouses and has no sum', async () => {
    render(page('transfer', null))
    type(az['posting.from'], 'w-1')
    type(az['posting.to'], 'w-2')
    fireEvent.click(field('Məhsul (sətir 1)'))
    type(at('posting.quantity', 1), '2')
    save()

    await saved()
    expect(calls[0].body).toMatchObject({ kind: 'transfer', warehouseId: 'w-1', targetWarehouseId: 'w-2', supplierId: null })
    expect(document.querySelector('.document-totals')).toBeNull()
    expect(button(az['journal.action.markDeleted'])).toBeTruthy()
  })
})

describe('on a phone', () => {
  it('has the sum, the number of lines and both main buttons in the bar at the foot', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query.includes('max-width: 600px'),
      addEventListener: () => {},
      removeEventListener: () => {},
    }))
    await openDraft()

    const bar = document.querySelector('.document-primary')!
    await waitFor(() =>
      expect(Array.from(bar.querySelector('.bar-sum > button')!.children, (part) => part.textContent!.replace(/\s/g, ' '))).toEqual([
        'Məbləğ (ƏDV-siz) 20,50 ₼',
        az['form.bar.lines'].replace('{n}', '2'),
      ]),
    )
    expect(within(bar as HTMLElement).getByRole('button', { name: az['form.action.postClose'] })).toBeTruthy()
    expect(within(bar as HTMLElement).getByRole('button', { name: az['form.action.save'] })).toBeTruthy()
  })
})

it('has no accessibility violations as a draft, marked or not', async () => {
  const violations = async () =>
    (await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })).violations.map((one) => one.id)
  await openDraft()
  expect(await violations()).toEqual([])
  cleanup()
  await openDraft('receipt', { deletionMarked: true })
  expect(await violations()).toEqual([])
})
