import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { saveBlob } from '../download'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, line, posted, stored, stubApi, wrap } from './testing'

vi.mock('../download', async (original) => ({ ...(await original<typeof import('../download')>()), saveBlob: vi.fn() }))

const permissions = vi.hoisted(() => ({ current: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-1', permissions: permissions.current } }),
}))

const goods = { ...line, productKind: 'goods' }
const service = { ...line, id: 'l-2', lineNo: 2, productId: 'p-2', productName: 'Çatdırılma', productKind: 'service' }
const invoice = posted({ lines: [goods, service] })

/** The credit-note draft the server answers with; its amounts appear nowhere else. */
const note = stored({
  id: 'c-9',
  kind: 'credit_note',
  creditKind: 'return',
  gross: '11.80',
  lines: [{ ...goods, id: 'cl-1', quantity: '1' }],
})

beforeEach(() => {
  permissions.current = ['*']
  resetUnsavedChanges()
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.mocked(saveBlob).mockClear()
})

async function openCreditNote(answers: Parameters<typeof stubApi>[0] = {}) {
  const api = stubApi({
    'GET /api/sales/invoices/i-1': () => json(200, invoice),
    'GET /api/sales/invoices/c-9': () => json(200, note),
    ...answers,
  })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('heading', { name: 'Qaimə INV/2026/000001' })
  fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
  fireEvent.click(screen.getByRole('menuitem', { name: az['form.basedOn.creditNote'] }))
  await screen.findByRole('heading', { name: 'INV/2026/000001 üzrə yeni kredit qaiməsi' })
  // The note's date is the company's today, which arrives after the form; saved before it, the form only asks for the date.
  await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>(az['form.field.issueDate']).value).not.toBe(''))
  return api
}

const type = (name: string, value: string) => fireEvent.change(screen.getByRole('textbox', { name }), { target: { value } })
const save = () => fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))
const CREATE = '/api/sales/invoices/i-1/credit-notes'

describe('CreditNoteForm', () => {
  it('names every figure of a line, so that a phone can stand it in a card (GH #930)', async () => {
    await openCreditNote()
    const check = (box: string) => {
      const row = screen.getByRole('textbox', { name: box }).closest('tr')!
      const table = row.closest('table')!
      const heads = [...table.tHead!.rows[0].cells].map((cell) => cell.textContent)
      const [number, ...cells] = [...row.cells]
      expect(table.hasAttribute('data-cards')).toBe(true)
      // A card does not show the line's number; every other cell is named as its column is.
      expect(number.dataset.card).toBe('index')
      expect(cells.map((cell) => cell.dataset.label)).toEqual(heads.slice(1))
      expect(cells[0].dataset.card).toBe('title')
      // What is typed has the card's whole width.
      expect(cells.at(-1)!.dataset.card).toBe('entry')
    }

    check('Qaytarılan miqdar 1')
    fireEvent.click(screen.getByRole('radio', { name: az['credit.kind.price'] }))
    check('Yeni qiymət 1')
  })

  it('offers only goods for a return and sends nothing until a quantity is typed', async () => {
    const api = await openCreditNote()
    expect(screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' })).toBeTruthy()
    expect(screen.queryByRole('textbox', { name: 'Qaytarılan miqdar 2' })).toBeNull()
    expect(screen.getByText(az['credit.goodsOnly'])).toBeTruthy()

    save()

    expect(screen.getByRole('alertdialog', { name: 'Xəta' }).textContent).toContain(az['credit.required.return'])
    expect(api.sent('POST', CREATE)).toHaveLength(0)
  })

  it('sends a return as decimal strings under an Idempotency-Key, then shows the saved draft read-only', async () => {
    const api = await openCreditNote({ [`POST ${CREATE}`]: () => json(201, note) })
    fireEvent.change(screen.getByLabelText(az['form.field.issueDate']), { target: { value: '2026-12-12' } })
    type('Qaytarılan miqdar 1', '1,5')

    save()

    await screen.findByRole('heading', { name: az['form.title.creditDraft'] })
    const [post] = api.sent('POST', CREATE)
    expect(post.body).toEqual({ issueDate: '2026-12-12', kind: 'return', lines: [{ invoiceLineId: 'l-1', quantity: '1.5' }] })
    expect(post.key).toBeTruthy()
    expect((screen.getByRole('textbox', { name: 'Miqdar 1' }) as HTMLInputElement).disabled).toBe(true)
    expect(screen.getByRole('button', { name: az['form.action.save'] }).getAttribute('aria-disabled')).toBe('true')
    expect(screen.getByText(az['form.readonly.creditDraft'], { selector: 'p' })).toBeTruthy()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('sends a new price and no quantity for a price reduction, services included', async () => {
    const api = await openCreditNote({ [`POST ${CREATE}`]: () => json(201, note) })
    fireEvent.click(screen.getByRole('radio', { name: az['credit.kind.price'] }))
    type('Yeni qiymət 2', '7,25')

    save()

    await waitFor(() => expect(api.sent('POST', CREATE)).toHaveLength(1))
    const body = api.sent('POST', CREATE)[0].body as { kind: string; lines: unknown[] }
    expect(body.kind).toBe('price')
    expect(body.lines).toEqual([{ invoiceLineId: 'l-2', newUnitPrice: '7.25' }])
  })

  it('reuses the key when the answer was lost, and takes a new one after a refusal', async () => {
    const answers = [json(500, { title: 'Server' }), json(409, { title: 'Çox qaytarılır' }), json(201, note)]
    const api = await openCreditNote({ [`POST ${CREATE}`]: () => answers.shift()! })
    type('Qaytarılan miqdar 1', '1')
    const dismiss = async () => {
      const box = await screen.findByRole('alertdialog', { name: 'Xəta' })
      fireEvent.click(within(box).getByRole('button', { name: 'Tamam' }))
      await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    }

    save()
    await dismiss()
    save()
    expect((await screen.findByRole('alertdialog', { name: 'Xəta' })).textContent).toContain('Çox qaytarılır')
    await dismiss()
    save()
    await screen.findByRole('heading', { name: az['form.title.creditDraft'] })

    const [first, second, third] = api.sent('POST', CREATE)
    expect(second.key).toBe(first.key)
    expect(third.key).not.toBe(second.key)
  })

  it('cannot be edited until the save is answered (GH #313)', async () => {
    let answer!: (response: Response) => void
    const held = new Promise<Response>((resolve) => (answer = resolve))
    const api = await openCreditNote({ [`POST ${CREATE}`]: () => held })
    const locked = () =>
      [
        screen.getByRole('radio', { name: az['credit.kind.return'] }),
        screen.getByRole('radio', { name: az['credit.kind.price'] }),
        screen.getByLabelText(az['form.field.issueDate']),
        screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' }),
      ].map((control) => control.matches(':disabled'))
    type('Qaytarılan miqdar 1', '1')
    expect(locked()).toEqual([false, false, false, false])

    save()

    await waitFor(() => expect(api.sent('POST', CREATE)).toHaveLength(1))
    expect(locked()).toEqual([true, true, true, true])

    // A refusal gives the form back, to be corrected.
    answer(json(409, { title: 'Çox qaytarılır' }))
    const box = await screen.findByRole('alertdialog', { name: 'Xəta' })
    fireEvent.click(within(box).getByRole('button', { name: 'Tamam' }))
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(locked()).toEqual([false, false, false, false])
  })

  it('asks before going back to the invoice with something typed', async () => {
    await openCreditNote()
    type('Qaytarılan miqdar 1', '1')
    await waitFor(() => expect(hasUnsavedChanges()).toBe(true))

    fireEvent.click(screen.getByRole('button', { name: az['form.close'] }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['form.leave.yes'] }))

    expect(screen.getByRole('heading', { name: 'Qaimə INV/2026/000001' })).toBeTruthy()
    expect(hasUnsavedChanges()).toBe(false)
  })
})

describe('a credit note names what it will not take (decision 174)', () => {
  const second = { ...goods, id: 'l-3', lineNo: 3, productId: 'p-3', productName: 'Ayran' }
  const figures = (first: string, then: string) =>
    posted({
      lines: [
        { ...goods, creditableQuantity: first, currentUnitPrice: '8.25' },
        service,
        { ...second, creditableQuantity: then, currentUnitPrice: '8.25' },
      ],
    })
  const faults = () => within(screen.getByRole('alert')).getAllByRole('listitem').map((item) => item.textContent)
  const box = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name })

  it('lists every wrong line at once with its number, product, typed value and limit, and goes to the one clicked', async () => {
    const api = await openCreditNote({
      'GET /api/sales/invoices/i-1': () => json(200, figures('2', '0.000')),
      [`POST ${CREATE}`]: () => json(201, note),
    })
    type('Qaytarılan miqdar 1', '5')
    type('Qaytarılan miqdar 3', '1')

    save()

    expect(faults()).toEqual([
      'Sətir 1: Süd 1 L Qaytarılan: 5. Bu sətirdə cəmi 2 qalıb. 2 və ya daha az yazın.',
      'Sətir 3: Ayran Bu sətirdə kreditləşdiriləcək miqdar qalmayıb. Xananı boşaldın.',
    ])
    expect(api.sent('POST', CREATE)).toHaveLength(0)
    await waitFor(() => expect(document.activeElement).toBe(box('Qaytarılan miqdar 1')))
    expect(box('Qaytarılan miqdar 3').getAttribute('aria-invalid')).toBe('true')
    fireEvent.click(screen.getByRole('button', { name: 'Sətir 3: Ayran' }))
    await waitFor(() => expect(document.activeElement).toBe(box('Qaytarılan miqdar 3')))

    // Each goes as its value is corrected, and the corrected note is sent.
    type('Qaytarılan miqdar 3', '')
    expect(faults()).toHaveLength(1)
    type('Qaytarılan miqdar 1', '2')
    expect(screen.queryByRole('alert')).toBeNull()
    save()
    await waitFor(() => expect(api.sent('POST', CREATE)).toHaveLength(1))
  })

  it('says why a new price will not do, and which price it has to be below', async () => {
    const api = await openCreditNote({ 'GET /api/sales/invoices/i-1': () => json(200, figures('2', '2')) })
    fireEvent.click(screen.getByRole('radio', { name: az['credit.kind.price'] }))
    type('Yeni qiymət 1', '8,25')
    type('Yeni qiymət 3', '1,00001')

    save()

    expect(faults()).toEqual([
      expect.stringMatching(/^Sətir 1: Süd 1 L Yeni qiymət: 8,25\. Cari qiymətdən \(8[.,]25\) aşağı qiymət yazın\./),
      'Sətir 3: Ayran Yeni qiymət: 1,00001. Vergüldən sonra ən çoxu 4 rəqəm yazın.',
    ])
    expect(api.sent('POST', CREATE)).toHaveLength(0)
  })

  it('reads the invoice again when another note took the quantity meanwhile, and names the line', async () => {
    let taken = false
    const api = await openCreditNote({
      'GET /api/sales/invoices/i-1': () => json(200, figures(taken ? '0.5' : '2', '2')),
      [`POST ${CREATE}`]: () => {
        taken = true
        return json(409, { title: 'Refused.', code: 'sales.credit_exceeds_invoiced' })
      },
    })
    type('Qaytarılan miqdar 1', '2')

    save()

    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain('cəmi 0,5 qalıb'))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(api.sent('POST', CREATE)).toHaveLength(1)
  })

  it('leaves the cursor alone when a refusal follows a corrected fault', async () => {
    await openCreditNote({
      'GET /api/sales/invoices/i-1': () => json(200, figures('2', '2')),
      [`POST ${CREATE}`]: () => json(409, { title: 'Refused.', code: 'sales.line_invalid' }),
    })
    type('Qaytarılan miqdar 1', '9')
    save()
    const box = screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' })
    await waitFor(() => expect(document.activeElement).toBe(box))

    type('Qaytarılan miqdar 1', '1')
    box.blur()
    save()

    await screen.findByRole('alertdialog', { name: 'Xəta' })
    expect(document.activeElement).not.toBe(box)
  })

  it('never prints the server’s line id where the figures do not explain the refusal', async () => {
    await openCreditNote({
      [`POST ${CREATE}`]: () => json(409, { title: 'Line 0192 of the invoice cannot be credited any more.', code: 'sales.line_invalid' }),
    })
    type('Qaytarılan miqdar 1', '1')

    save()

    const dialog = await screen.findByRole('alertdialog', { name: 'Xəta' })
    expect(dialog.textContent).toContain(az['refusal.sales.line_invalid'])
    expect(dialog.textContent).not.toContain('0192')
  })
})

describe('a credit note draft', () => {
  it('is posted from its own form, after the confirmation', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/c-9': () => json(200, note),
      'POST /api/sales/invoices/c-9/post': () => json(200, {}),
    })
    const onClose = vi.fn()
    wrap(<InvoiceForm id="c-9" onClose={onClose} />)
    await screen.findByRole('heading', { name: az['form.title.creditDraft'] })

    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə və bağla' }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    await waitFor(() => expect(onClose).toHaveBeenCalled())
    expect(api.sent('POST', '/api/sales/invoices/c-9/post')[0].key).toBeTruthy()
    expect(api.sent('PUT', '/api/sales/invoices/c-9')).toHaveLength(0)
  })

  it("shows each line's still-creditable quantity and current price exactly as the server sends them (GH #290)", async () => {
    const credited = posted({ lines: [{ ...goods, creditableQuantity: '0.5', currentUnitPrice: '8.25' }, service] })
    await openCreditNote({ 'GET /api/sales/invoices/i-1': () => json(200, credited) })

    expect(screen.getByRole('columnheader', { name: az['credit.line.creditable'] })).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: az['credit.line.currentPrice'] })).toBeTruthy()
    const row = screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' }).closest('tr')!
    const cells = within(row).getAllByRole('cell').map((cell) => cell.textContent)
    expect(cells[5]).toMatch(/^0[.,]5/)
    expect(cells[6]).toMatch(/^8[.,]25$/)
  })

  it('shows the new price of a price reduction', async () => {
    const reduced = stored({ ...note, creditKind: 'price', lines: [{ ...goods, newUnitPrice: '7.25' }] })
    stubApi({ 'GET /api/sales/invoices/c-9': () => json(200, reduced) })
    wrap(<InvoiceForm id="c-9" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: az['form.title.creditDraft'] })

    expect(screen.getByText(/^Yeni qiymət: 7[.,]25$/)).toBeTruthy()
  })
})

describe('without the right to lower a price (sales.credit_price)', () => {
  beforeEach(() => {
    permissions.current = ['sales.read', 'sales.write', 'sales.post', 'sales.credit', 'payments.write']
  })

  async function openInvoice(shown = invoice) {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, shown) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə INV/2026/000001' })
    fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
  }

  async function openDraft(creditKind: 'return' | 'price') {
    stubApi({ 'GET /api/sales/invoices/c-9': () => json(200, stored({ ...note, creditKind })) })
    wrap(<InvoiceForm id="c-9" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: az['form.title.creditDraft'] })
  }

  const postButtons = () => [
    screen.queryByRole('button', { name: az['form.action.postClose'] }),
    screen.queryByRole('button', { name: az['journal.action.post'] }),
  ]

  it('offers no price reduction and sends a return', async () => {
    const api = await openCreditNote({ [`POST ${CREATE}`]: () => json(201, note) })
    expect(screen.queryByRole('radio')).toBeNull()
    type('Qaytarılan miqdar 1', '1')

    save()

    await waitFor(() => expect(api.sent('POST', CREATE)).toHaveLength(1))
    expect((api.sent('POST', CREATE)[0].body as { kind: string }).kind).toBe('return')
  })

  it('offers no credit note on an invoice of services only', async () => {
    await openInvoice(posted({ lines: [service] }))

    expect(screen.getByRole('menuitem', { name: az['payment.title'] })).toBeTruthy()
    expect(screen.queryByRole('menuitem', { name: az['form.basedOn.creditNote'] })).toBeNull()
  })

  it('offers it on an invoice of services with the right', async () => {
    permissions.current = ['sales.credit', 'sales.credit_price']

    await openInvoice(posted({ lines: [service] }))

    expect(screen.getByRole('menuitem', { name: az['form.basedOn.creditNote'] })).toBeTruthy()
  })

  it('does not offer to post a price credit note', async () => {
    await openDraft('price')

    expect(postButtons()).toEqual([null, null])
    fireEvent.keyDown(document.body, { key: 'Enter', ctrlKey: true })
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('still posts a return', async () => {
    await openDraft('return')

    expect(postButtons().every((button) => button !== null)).toBe(true)
    fireEvent.keyDown(document.body, { key: 'Enter', ctrlKey: true })
    expect(screen.getByRole('alertdialog')).toBeTruthy()
  })

  it.each([
    ['price', false],
    ['return', true],
  ] as const)('on a phone offers to post a %s credit note: %s', async (creditKind, offered) => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    await openDraft(creditKind)

    // The bar first: an open menu hides the buttons behind it from a role query.
    expect(screen.queryByRole('button', { name: az['form.action.postClose'] }) !== null).toBe(offered)
    fireEvent.click(screen.getByRole('button', { name: 'Daha çox ▾' }))
    const menu = await screen.findByRole('menu')
    expect(within(menu).queryByRole('menuitem', { name: az['journal.action.post'] }) !== null).toBe(offered)
  })
})

describe('the draft PDF preview', () => {
  const preview = () => screen.getByRole('button', { name: az['form.action.preview'] })

  it('downloads the server preview of a saved draft, and asks for a save after a change', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'GET /api/sales/invoices/i-1/pdf-preview': () =>
        new Response('%PDF', { status: 200, headers: { 'Content-Disposition': 'inline; filename="QARALAMA.pdf"' } }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })

    fireEvent.click(preview())

    await waitFor(() => expect(saveBlob).toHaveBeenCalled())
    expect(vi.mocked(saveBlob).mock.calls[0][1]).toBe('QARALAMA.pdf')
    expect(api.sent('GET', '/api/sales/invoices/i-1/pdf-preview')).toHaveLength(1)

    type('Miqdar 1', '9')
    expect(preview().getAttribute('aria-disabled')).toBe('true')
  })

  it('says why when the server cannot draw it', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'GET /api/sales/invoices/i-1/pdf-preview': () => json(500, { title: 'PDF alınmadı', code: 'sales.pdf_failed' }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })

    fireEvent.click(preview())

    expect((await screen.findByRole('alertdialog', { name: 'Xəta' })).textContent).toContain('PDF alınmadı')
    expect(saveBlob).not.toHaveBeenCalled()
  })

  it('is not offered on a posted document', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, posted()) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə INV/2026/000001' })

    expect(screen.queryByRole('button', { name: az['form.action.preview'] })).toBeNull()
  })
})
