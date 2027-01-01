import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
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

  it('refuses a returned quantity finer than 4 decimals and sends nothing (ERPCO-971)', async () => {
    const api = await openCreditNote({ [`POST ${CREATE}`]: () => json(201, note) })
    type('Qaytarılan miqdar 1', '1,00005')

    save()

    expect((await screen.findByRole('alert')).textContent).toContain('Qaytarılan: 1,00005. Vergüldən sonra ən çoxu 4 rəqəm yazın.')
    expect(api.sent('POST', CREATE)).toHaveLength(0)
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

  it('lists every line whose new price is under the limit, by its number on the invoice, and goes to the one clicked', async () => {
    const low = (line: number, productName: string) => ({ line, code: 'sales.price_below_minimum', productName, lowestPrice: '7.5' })
    await openCreditNote({
      'GET /api/sales/invoices/i-1': () => json(200, figures('2', '2')),
      [`POST ${CREATE}`]: () => json(409, { title: 'Refused.', ...low(0, 'Çatdırılma'), priceLines: [low(0, 'Çatdırılma'), low(1, 'Ayran')] }),
    })
    fireEvent.click(screen.getByRole('radio', { name: az['credit.kind.price'] }))
    type('Yeni qiymət 2', '1')
    type('Yeni qiymət 3', '1')
    save()

    const dialog = await screen.findByRole('alertdialog', { name: 'Xəta' })
    expect(within(dialog).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Sətir 2: «Çatdırılma» üçün ən aşağı qiymətiniz: 7,50.',
      'Sətir 3: «Ayran» üçün ən aşağı qiymətiniz: 7,50.',
    ])
    fireEvent.click(within(dialog).getByRole('button', { name: /^Sətir 3: / }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Yeni qiymət 3' })))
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

describe('a return leads to the money (ERPCO-804)', () => {
  const PREVIEW = `${CREATE}/preview`
  const amounts = {
    currency: 'AZN',
    net: '1.90',
    vat: '0.34',
    gross: '2.24',
    lines: [{ lineNo: 1, vatPercent: '18', net: '1.90', vat: '0.34', gross: '2.24' }],
  }
  const totals = () => document.querySelector('.document-totals')!.textContent!

  it('shows the amounts of what is typed before anything is saved, and none of a wrong line', async () => {
    const api = await openCreditNote({ [`POST ${PREVIEW}`]: () => json(200, amounts) })
    expect(totals()).toContain(az['credit.total'])
    expect(totals()).not.toContain('2,24')

    type('Qaytarılan miqdar 1', '1')

    await waitFor(() => expect(totals()).toContain('2,24'))
    expect(totals()).toContain('0,34')
    expect(api.sent('POST', PREVIEW).at(-1)!.body).toMatchObject({ kind: 'return', lines: [{ invoiceLineId: 'l-1', quantity: '1' }] })
    expect(api.sent('POST', CREATE)).toHaveLength(0)

    type('Qaytarılan miqdar 1', 'x')
    expect(totals()).not.toContain('2,24')
  })

  it('starts with the cursor in the first quantity and writes the prices as money', async () => {
    const priced = posted({ lines: [{ ...goods, unitPrice: '40.0000', currentUnitPrice: '1.9000' }, service] })
    await openCreditNote({ 'GET /api/sales/invoices/i-1': () => json(200, priced) })
    const box = screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' })
    expect(document.activeElement).toBe(box)
    const cells = within(box.closest('tr')!).getAllByRole('cell')
    expect(cells[4].textContent).toMatch(/^40[.,]00$/)
    expect(cells[6].textContent).toMatch(/^1[.,]90$/)
  })

  it('writes the quantities without idle zeros', async () => {
    await openCreditNote()
    const row = screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' }).closest('tr')!
    expect(within(row).getAllByRole('cell')[3].textContent).toBe('2')
  })

  /** A return draft, posted from its own form; the invoice's money is what `receivable` says. */
  async function post(receivable: Record<string, string>) {
    let status: 'draft' | 'posted' = 'draft'
    stubApi({
      'GET /api/sales/invoices/c-9': () =>
        json(200, stored({ ...note, correctsInvoiceId: 'i-1', gross: '2.24', status, number: status === 'posted' ? 'CN/1' : null })),
      'GET /api/sales/invoices/i-1': () => json(200, invoice),
      'POST /api/sales/invoices/c-9/post': () => {
        status = 'posted'
        return json(200, {})
      },
      'GET /api/payments/receivables/i-1': () =>
        json(200, { invoiceId: 'i-1', currency: 'AZN', gross: '23.60', credited: '2.24', ...receivable }),
    })
    const onClose = vi.fn()
    wrap(<InvoiceForm id="c-9" onClose={onClose} />)
    await screen.findByRole('heading', { name: az['form.title.creditDraft'] })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə və bağla' }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    return onClose
  }
  const band = () => document.querySelector<HTMLElement>('.refund-band')
  const words = () => band()!.textContent!.replace(/\s/g, ' ')

  /** The refund window opens by itself (ERPCO-1009); shutting it leaves the banner and its button. */
  async function shutRefundWindow() {
    const dialog = await screen.findByRole('dialog', { name: az['refund.title'] })
    await waitFor(() =>
      expect(within(dialog).getByRole<HTMLInputElement>('textbox', { name: 'Məbləğ' }).value).toMatch(/^2[.,]24$/),
    )
    fireEvent.click(within(dialog).getByRole('button', { name: az['dialog.close'] }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
  }

  it('stays open when money is to be given back, says how much and gives it with the sum filled in', async () => {
    const onClose = await post({ paid: '23.60', outstanding: '-2.24', refundable: '2.24' })

    await shutRefundWindow()
    expect(onClose).not.toHaveBeenCalled()
    expect(words()).toContain('Demo Müştəri MMC: 2,24 ₼ qaytarılmalıdır.')
    const give = within(band()!).getByRole('button', { name: az['refund.title'] })
    expect(give.querySelector('kbd')?.textContent).toBe('Enter')

    fireEvent.click(give)
    expect(await screen.findByRole('dialog', { name: az['refund.title'] })).toBeTruthy()
  })

  it('leaves a phone one yellow button while money is owed: the one that gives it', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    await post({ paid: '23.60', outstanding: '-2.24', refundable: '2.24' })

    await shutRefundWindow()
    expect(screen.getByRole('button', { name: az['form.action.show.return'] }).classList.contains('primary')).toBe(false)
  })

  it('closes when the invoice was not paid', async () => {
    const onClose = await post({ paid: '0.00', outstanding: '21.36', refundable: '0.00' })
    await waitFor(() => expect(onClose).toHaveBeenCalled())
  })

  const UNDONE = [
    { id: 'r-1', kind: 'refund', reversedById: 'r-2' },
    { id: 'r-2', kind: 'refund_undo', reversesId: 'r-1' },
  ]

  it.each([
    ['an unpaid invoice', { paid: '0.00', outstanding: '21.36' }, []],
    ['a debt the return covers whole', { paid: '0.00', outstanding: '0.00' }, []],
    ['a debt covered whole after a refund was undone', { paid: '0.00', outstanding: '0.00' }, UNDONE],
  ])('says of %s that the debt went down, with no button', async (_, receivable, rows) => {
    stubApi({
      'GET /api/payments/payments': () => json(200, rows),
      'GET /api/sales/invoices/c-9': () =>
        json(200, stored({ ...note, correctsInvoiceId: 'i-1', gross: '2.24', status: 'posted', number: 'CN/1' })),
      'GET /api/payments/receivables/i-1': () =>
        json(200, { invoiceId: 'i-1', currency: 'AZN', gross: '23.60', credited: '2.24', ...receivable }),
    })
    wrap(<InvoiceForm id="c-9" onClose={() => undefined} />)

    await waitFor(() => expect(band()).not.toBeNull())
    expect(words()).toBe('Müştərinin borcu 2,24 ₼ azaldı.')
    expect(within(band()!).queryByRole('button')).toBeNull()
  })

  it('says nothing once a paid sale has been returned and the money given back', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/c-9': () =>
        json(200, stored({ ...note, correctsInvoiceId: 'i-1', gross: '2.24', status: 'posted', number: 'CN/1' })),
      'GET /api/payments/receivables/i-1': () =>
        json(200, { invoiceId: 'i-1', currency: 'AZN', gross: '23.60', credited: '23.60', paid: '0.00', outstanding: '0.00' }),
      'GET /api/payments/payments': () =>
        json(200, [
          { id: 'p-9', kind: 'payment' },
          { id: 'r-1', kind: 'refund' },
        ]),
    })
    wrap(<InvoiceForm id="c-9" onClose={() => undefined} />)

    await waitFor(() => expect(api.sent('GET', '/api/payments/payments')).toHaveLength(1))
    expect(api.sent('GET', '/api/payments/payments')[0].query.get('invoiceId')).toBe('i-1')
    await act(async () => {})
    expect(band()).toBeNull()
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

describe('the print button of a credit note (ERPCO-882)', () => {
  it.each([
    ['return', az['form.action.print.return']],
    ['price', az['form.action.print.credit']],
  ] as const)('does not call a %s note "the invoice"', async (creditKind, label) => {
    stubApi({ 'GET /api/sales/invoices/c-9': () => json(200, stored({ ...note, creditKind })) })
    wrap(<InvoiceForm id="c-9" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: az['form.title.creditDraft'] })

    expect(screen.getByRole('button', { name: new RegExp(`^${label}`) })).toBeTruthy()
    expect(screen.queryByRole('button', { name: new RegExp(`^${az['form.action.print']}`) })).toBeNull()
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

  it.each([
    [['sales.read', 'sales.write'], 'form.readonly.creditDraft.noRight'],
    [['sales.read', 'sales.write', 'sales.credit'], 'form.readonly.creditDraft'],
  ] as const)('on a saved draft tells a member with %s only what they may do (GH #1209)', async (rights, key) => {
    permissions.current = [...rights]

    await openDraft('return')

    expect(screen.getByText(az[key], { selector: 'p' })).toBeTruthy()
  })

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

describe('one press takes the goods back (ERPCO-1009)', () => {
  const POST = '/api/sales/invoices/c-9/post'
  const post = () => fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
  const answers = {
    [`POST ${CREATE}`]: () => json(201, note),
    [`POST ${POST}`]: () => json(200, {}),
  }
  const question = () => screen.findByRole('alertdialog')

  it('saves and asks the one question, then posts', async () => {
    const api = await openCreditNote(answers)
    type('Qaytarılan miqdar 1', '1')
    post()

    const dialog = await question()
    expect(dialog.textContent).toContain(az['journal.post.confirm.creditNote'])
    expect(api.sent('POST', CREATE)).toHaveLength(1)
    expect(api.sent('POST', POST)).toHaveLength(0)

    fireEvent.click(within(dialog).getByRole('button', { name: az['journal.confirm.yes'] }))
    await waitFor(() => expect(api.sent('POST', POST)).toHaveLength(1))
    expect(api.sent('POST', CREATE)).toHaveLength(1)
  })

  it('leaves the saved draft when the question is cancelled', async () => {
    const api = await openCreditNote(answers)
    type('Qaytarılan miqdar 1', '1')
    post()

    fireEvent.click(within(await question()).getByRole('button', { name: az['journal.confirm.no'] }))

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(screen.getByRole('heading', { name: az['form.title.creditDraft'] })).toBeTruthy()
    expect(api.sent('POST', POST)).toHaveLength(0)
  })

  it('only saves for a member without the right to post', async () => {
    permissions.current = ['sales.read', 'sales.write', 'sales.credit']
    await openCreditNote()

    expect(screen.queryByRole('button', { name: az['journal.action.post'] })).toBeNull()
    expect(screen.getByRole('button', { name: az['form.action.save'] }).classList.contains('primary')).toBe(true)
  })

  it('opens the window that gives the money back when the note leaves some', async () => {
    let status: 'draft' | 'posted' = 'draft'
    await openCreditNote({
      [`POST ${CREATE}`]: () => json(201, note),
      'GET /api/sales/invoices/c-9': () =>
        json(200, stored({ ...note, correctsInvoiceId: 'i-1', status, number: status === 'posted' ? 'CN/1' : null })),
      [`POST ${POST}`]: () => {
        status = 'posted'
        return json(200, {})
      },
      'GET /api/payments/receivables/i-1': () =>
        json(200, { invoiceId: 'i-1', currency: 'AZN', gross: '23.60', credited: '11.80', paid: '23.60', outstanding: '-11.80', refundable: '11.80' }),
    })
    type('Qaytarılan miqdar 1', '1')
    post()
    fireEvent.click(within(await question()).getByRole('button', { name: az['journal.confirm.yes'] }))

    expect(await screen.findByRole('dialog', { name: az['refund.title'] })).toBeTruthy()
  })

  const phone = () =>
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
  const cardOf = () => screen.getByRole('textbox', { name: 'Qaytarılan miqdar 1' }).closest('tr')!
  const figures = () => [...cardOf().cells].map((cell) => cell.textContent!.trim())

  it('on a phone shows what was sold, its price with VAT before the discount, and one field', async () => {
    phone()
    const sold = posted({ lines: [{ ...goods, unitPrice: '10.0000', discountPercent: '5', vatPercent: '18' }] })
    await openCreditNote({ 'GET /api/sales/invoices/i-1': () => json(200, sold) })

    const [, name, quantity, price, entry, ...rest] = figures()
    expect(name).toContain(goods.productName)
    expect(quantity).toMatch(/^2( |$)/)
    expect(price).toMatch(/^11[.,]80, −5 ?%$/)
    expect(entry).toBe('')
    expect(rest).toEqual([])
    expect(cardOf().cells[3].dataset.label).toBe(az['pickPrice.withVat'])
  })

  it('on a phone adds no VAT for a company that does not pay it', async () => {
    phone()
    const sold = posted({ isVatPayer: false, lines: [{ ...goods, unitPrice: '10.0000', vatPercent: '18' }] })
    await openCreditNote({ 'GET /api/sales/invoices/i-1': () => json(200, sold) })

    expect(figures()[3]).toMatch(/^10[.,]00$/)
    expect(cardOf().cells[3].dataset.label).toBe(az['credit.line.invoicePrice'])
  })
})
