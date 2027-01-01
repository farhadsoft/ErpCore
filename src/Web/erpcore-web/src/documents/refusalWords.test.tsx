import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, line, stored, stubApi, wrap } from './testing'

// Everything is allowed unless a test says otherwise; only the short-stock advice and the dates ask here.
const member = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: member.permissions } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({}), useRecordSummaries: () => ({}) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  member.permissions = ['*']
  vi.unstubAllGlobals()
})

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736'
/** What a problem body carries: a W3C traceparent, of which the page keeps the trace id. */
const PARENT = `00-${TRACE}-00f067aa0ba902b7-01`
const INVOICE = '/api/sales/invoices/i-1'
const milk = { ...line, unitCode: 'LTR' }
const bread = { ...line, id: 'l-2', lineNo: 2, productId: 'p-2', productName: 'Çörək', unitCode: 'C62' }

const problem = (body: Record<string, unknown>) =>
  new Response(JSON.stringify({ title: 'Server title.', ...body }), { status: 409, headers: { 'Content-Type': 'application/problem+json' } })

const shortage = (traceId: string) =>
  problem({
    code: 'inventory.insufficient_stock',
    productId: 'p-1',
    productCode: 'S-1',
    productName: 'Süd 1 L',
    available: '2.0000',
    requested: '5.0000',
    traceId,
  })

const inEnglish = () =>
  render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <InvoiceForm id="i-1" onClose={() => undefined} />
    </IntlProvider>,
  )

const text = (element: Element | null | undefined) => element?.textContent?.replaceAll('\u00a0', ' ')
const reference = () => text(document.querySelector('.problem-reference'))
const next = () => text(document.querySelector('.problem-next'))
/** The sentence of the dialog, without the next step and the reference under it. */
const sentence = () => text(screen.getByRole('alertdialog').querySelector('.confirm-text p')?.firstChild as Element)

/** Posts the stored draft and returns once the refusal is on screen. */
async function refusedPost(refusal: () => Response, show = () => void wrap(<InvoiceForm id="i-1" onClose={() => undefined} />), post = 'Təsdiqlə', yes = 'Bəli', lines = [milk]) {
  stubApi({ [`GET ${INVOICE}`]: () => json(200, stored({ lines })), [`POST ${INVOICE}/post`]: refusal })
  show()
  fireEvent.click(await screen.findByRole('button', { name: post }))
  fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: new RegExp(`^${yes}`) }))
  await waitFor(() => expect(screen.getByRole('alertdialog').querySelector('.confirm-text p')).not.toBeNull())
  await waitFor(() => expect(screen.queryByRole('group')).toBeNull())
}

/* A short stock that points at one line is said under it, with no window (ERPCO-993). Two rows of the goods name neither: the window says it. */
const twice = [milk, { ...milk, id: 'l-2', lineNo: 2 }]
const refusedShort = (refusal: () => Response, show?: () => undefined, post?: string, yes?: string) => refusedPost(refusal, show, post, yes, twice)

describe('a refusal on a document says the sentence first and keeps code and trace id apart (GH #814)', () => {
  it('words a short stock in az, with the unit, the next step and the reference on their own lines', async () => {
    await refusedShort(() => shortage(PARENT))

    expect(sentence()).toBe('Sənəd təsdiqlənmədi: Süd 1 L (S-1): anbarda kifayət qədər yoxdur. Mövcud: 2 Litr, tələb olunan: 5 Litr.')
    expect(next()).toBe('Satış qaralama kimi saxlanılıb. Miqdarı azaldın və ya başqa anbar seçin. Mal gəlibsə, əvvəlcə onu anbara mədaxil etmək lazımdır.')
    expect(reference()).toBe(`Dəstək üçün: inventory.insufficient_stock · ${TRACE}`)
    expect(screen.getByRole('alertdialog').textContent).not.toContain('[')
  })

  it('says the same in en', async () => {
    await refusedShort(() => shortage(PARENT), () => void inEnglish(), 'Post', 'Yes')

    expect(sentence()).toBe('The document was not posted: Not enough stock of Süd 1 L (S-1): 2 Litre available, 5 Litre requested.')
    expect(next()).toBe('The sale is saved as a draft. Reduce the quantity or choose another warehouse. If the goods have arrived, receive them into stock first.')
    expect(reference()).toBe(`For support: inventory.insufficient_stock · ${TRACE}`)
  })

  it('gives no next step for another refusal', async () => {
    await refusedPost(() => problem({ code: 'sales.invoice_posted', traceId: PARENT }))

    expect(sentence()).toBe(
      'Sənəd təsdiqlənmədi: Qaimə artıq təsdiqlənib: onu dəyişdirmək və ya əvvəlcədən baxmaq olmur; düzəliş üçün kredit qaiməsi yaradın və ya PDF-i yükləyin.',
    )
    expect(next()).toBeUndefined()
    expect(reference()).toBe(`Dəstək üçün: sales.invoice_posted · ${TRACE}`)
  })

  it('draws no reference line for an answer without a valid trace id', async () => {
    await refusedShort(() => shortage('<img src=x>'))

    expect(next()).toBeDefined()
    expect(document.querySelector('.problem-reference')).toBeNull()
    expect(screen.getByRole('alertdialog').textContent).not.toContain('inventory.insufficient_stock')
  })

  it.each([
    ['az', 'Bu məhsul aktiv deyil və ya silinməyə işarəlidir. Başqa məhsul seçin və ya sətri silin.'],
    ['en', 'This product is inactive or marked for deletion. Choose another product or delete the line.'],
  ])('words a marked product refused on save in %s, not in the server\'s English title', async (locale, said) => {
    stubApi({
      [`GET ${INVOICE}`]: () => json(200, stored({ lines: [milk] })),
      [`PUT ${INVOICE}`]: () => problem({ code: 'sales.product_invalid', traceId: PARENT }),
    })
    if (locale === 'en') inEnglish()
    else wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.change(await screen.findByRole('textbox', { name: locale === 'en' ? 'Quantity 1' : 'Miqdar 1' }), { target: { value: '3' } })
    fireEvent.click(screen.getByRole('button', { name: locale === 'en' ? 'Save' : 'Yadda saxla' }))
    const dialog = await screen.findByRole('alertdialog')

    expect(dialog.textContent).toContain(said)
    expect(dialog.textContent).not.toContain('Server title.')
    expect(dialog.textContent).not.toContain('[')
    expect(reference()).toContain(`sales.product_invalid · ${TRACE}`)
  })
})

const AVAILABILITY = `${INVOICE}/availability`
const found = (productId: string, productName: string, requested: string, onHand: string, reserved: string) => ({
  productId,
  productName,
  requested,
  onHand,
  reservedByOthers: reserved,
  free: '0',
  short: true,
})

async function warningOf(lines: ReturnType<typeof found>[], show = () => void wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)) {
  stubApi({
    [`GET ${INVOICE}`]: () => json(200, stored({ lines: [milk, bread] })),
    [`GET ${AVAILABILITY}`]: () => json(200, { invoiceId: 'i-1', warehouseId: 'w-1', short: true, lines }),
  })
  show()
  await waitFor(() => expect(document.querySelector('.availability-warning')).not.toBeNull())
  return [...document.querySelectorAll('.availability-warning p, .availability-warning li')].map((element) => text(element))
}

const SHORT_MILK = found('p-1', 'Süd 1 L', '5.0000', '2.0000', '0.0000')
const RESERVED_BREAD = found('p-2', 'Çörək', '5.0000', '10.0000', '8.0000')

describe('the warning before posting has two cases (GH #814)', () => {
  it('says a short warehouse, with what to do, in az', async () => {
    expect(await warningOf([SHORT_MILK])).toEqual([
      'Anbarda mal çatmır',
      'Süd 1 L: anbarda 2 Litr var, bu sənəddə 5 Litr tələb olunur.',
      'Şirkət mənfi qalığa icazə vermirsə, sənəd təsdiqlənməyəcək. Miqdarı azaldın və ya başqa anbar seçin. Mal gəlibsə, əvvəlcə onu anbara mədaxil etmək lazımdır.',
    ])
  })

  it('says a reservation alone does not stop posting; all that is on hand is not short', async () => {
    const all = found('p-1', 'Süd 1 L', '5.0000', '5.0000', '1.0000')
    expect(await warningOf([all, RESERVED_BREAD])).toEqual([
      'Malın bir hissəsi başqa sənədlər üçün rezerv edilib',
      'Süd 1 L: anbarda 5 Litr, ondan rezerv 1 Litr, bu sənəddə 5 Litr.',
      'Çörək: anbarda 10 Ədəd, ondan rezerv 8 Ədəd, bu sənəddə 5 Ədəd.',
      'Rezerv təsdiqləməyə mane olmur. Amma rezerv edən sənədlərə mal çatmaya bilər.',
    ])
  })

  it('shows both cases in en, each product under its own', async () => {
    expect(await warningOf([RESERVED_BREAD, SHORT_MILK], () => void inEnglish())).toEqual([
      'Not enough stock in the warehouse',
      'Süd 1 L: 2 Litre in the warehouse, this document asks for 5 Litre.',
      'Posting will be refused unless the company allows negative stock. Reduce the quantity or choose another warehouse. If the goods have arrived, receive them into stock first.',
      'Part of the stock is reserved for other documents',
      'Çörək: 10 Piece in the warehouse, 8 Piece of it reserved, this document asks for 5 Piece.',
      'The reservation does not stop posting, but the documents that reserved the goods may then be short.',
    ])
  })
})

describe('a too-early issue date says the real cause and the date to use (decision 117, GH #1139)', () => {
  const early = (code: string, lastDate?: string) => () => problem({ code, lastDate, traceId: PARENT })

  it.each([
    [
      'sales.issue_date_before_last',
      'Sənəd təsdiqlənmədi: Verilmə tarixi son təsdiqlənmiş qaimənin tarixindən (03.12.2026) əvvəldir. Həmin tarixi və ya daha sonrakını yazın; o gün hələ gəlməyibsə, həmin gün təsdiqləyin.',
    ],
    [
      'sales.credit_note_date_before_last',
      'Sənəd təsdiqlənmədi: Bu kredit qaiməsinin tarixi son təsdiqlənmiş kredit qaiməsinin tarixindən (03.12.2026) əvvəldir. 03.12.2026 və ya daha sonrakı tarixlə yenisini yaradın, bunu isə silinməyə işarələyin; o gün hələ gəlməyibsə, yenisini həmin gün təsdiqləyin.',
    ],
  ])('words %s in az, with the latest date in the company format', async (code, said) => {
    await refusedPost(early(code, '2026-12-03'))

    expect(sentence()).toBe(said)
    expect(reference()).toBe(`Dəstək üçün: ${code} · ${TRACE}`)
  })

  it.each([
    [
      'sales.issue_date_before_last',
      'The document was not posted: The issue date is earlier than the latest posted invoice (2026-12-03). Use that date or a later one; if that day has not come yet, post on that day.',
    ],
    [
      'sales.credit_note_date_before_last',
      'The document was not posted: This credit note is dated earlier than the latest posted credit note (2026-12-03). Create a new one dated 2026-12-03 or later and mark this one for deletion; if that day has not come yet, post the new one on that day.',
    ],
  ])('words %s in en', async (code, said) => {
    await refusedPost(early(code, '2026-12-03'), () => void inEnglish(), 'Post', 'Yes')

    expect(sentence()).toBe(said)
  })

  it.each(['sales.issue_date_before_last', 'sales.credit_note_date_before_last'] as const)(
    'still says the cause of %s when the server sends no date',
    async (code) => {
      await refusedPost(early(code), () => void inEnglish(), 'Post', 'Yes')

      expect(sentence()).toBe(`The document was not posted: ${en[`refusal.${code}`]}`)
    },
  )
})

describe('a sale refused for several lines names each of them (decision 174)', () => {
  const unitLines = [
    { line: 0, productName: 'Süd 1 L', was: 'LTR', now: 'KGM' },
    { line: 1, productName: 'Çörək', was: 'C62', now: 'KGM' },
  ]
  const errors = { '/lines/0/quantity': ['.'], '/lines/1/quantity': ['.'] }

  it('lists every line whose unit changed, with both units, and marks their quantities', async () => {
    stubApi({
      [`GET ${INVOICE}`]: () => json(200, stored({ lines: [milk, bread] })),
      [`POST ${INVOICE}/post`]: () => problem({ code: 'sales.line_unit_stale', errors, unitLines }),
    })
    inEnglish()
    fireEvent.click(await screen.findByRole('button', { name: 'Post' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: /^Yes/ }))
    const box = await screen.findByRole('alert')

    // What to do is said under the lines of the box.
    expect(next()).toContain(en['refusalFacts.sales.line_unit_stale.lead'])
    const said = text(box)
    expect(said).toContain(`${en['validation.summary.notPosted']} `)
    expect(said).toContain('Süd 1 L: the unit changed from “Litre” to “Kilogram” after this draft was saved.')
    expect(said).toContain('Çörək: the unit changed from “Piece” to “Kilogram” after this draft was saved.')
    expect(screen.getByLabelText('Quantity 1').getAttribute('aria-invalid')).toBe('true')
    expect(screen.getByLabelText('Quantity 2').getAttribute('aria-invalid')).toBe('true')
  })

  it('says one changed unit in the box itself, with its line', async () => {
    stubApi({
      [`GET ${INVOICE}`]: () => json(200, stored({ lines: [milk] })),
      [`POST ${INVOICE}/post`]: () => problem({ code: 'sales.line_unit_stale', errors: { '/lines/0/quantity': ['.'] }, unitLines: [unitLines[0]] }),
    })
    inEnglish()
    fireEvent.click(await screen.findByRole('button', { name: 'Post' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: /^Yes/ }))

    expect(text((await screen.findByRole('alert')).querySelector('.problem-link')!)).toBe(
      'Quantity (line 1): Süd 1 L: the unit changed from “Litre” to “Kilogram” after this draft was saved. Check the quantity and save the draft again.',
    )
  })

  it('lists every line with a product that is no longer active when a save is refused', async () => {
    stubApi({
      [`GET ${INVOICE}`]: () => json(200, stored({ lines: [milk, bread] })),
      [`PUT ${INVOICE}`]: () => problem({ code: 'sales.product_invalid', errors: { '/lines/0/productId': ['.'], '/lines/1/productId': ['.'] } }),
    })
    inEnglish()
    fireEvent.change(await screen.findByLabelText('Quantity 1'), { target: { value: '3' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save' }))

    await screen.findByRole('alert')
    const said = text(screen.getByRole('alert'))
    expect(said).toContain('Süd 1 L')
    expect(said?.split(en['refusal.sales.product_invalid'])).toHaveLength(3)
  })
})

describe('a refused credit note names the lines and the other credit note (GH #1440)', () => {
  it('lists every line another note has moved, with its number where the server names one', async () => {
    await refusedPost(
      () =>
        problem({
          code: 'sales.credit_stale',
          // The server points at each line; the heading must still name none of them.
          errors: { '/lines/0/quantity': ['.'], '/lines/1/quantity': ['.'], '/lines/2/invoiceLineId': ['.'] },
          faults: [
            { code: 'sales.credit_stale', row: 1, productName: 'Süd 1 L', number: 'KOR/2026/0003' },
            { code: 'sales.line_invalid', row: 2, productName: 'Çörək', number: null },
            { code: 'sales.credit_not_goods', row: 3, productName: 'Çatdırılma', number: null },
          ],
          traceId: PARENT,
        }),
      () => void inEnglish(),
      'Post',
      'Yes',
    )

    const said = text(screen.getByRole('alertdialog'))
    expect(said).toContain('Line 1, Süd 1 L: credit note KOR/2026/0003 has changed what it can still credit.')
    expect(said).toContain('Line 2, Çörək: another credit note has changed what it can still credit.')
    expect(said).toContain('Line 3, Çatdırılma: a service cannot be returned; reduce its price instead.')
    expect(sentence()).toBe(`The document was not posted: ${en['refusalFacts.sales.credit_stale.lead']}`)
    // One overtaken line on screen is marked too, though the heading names none.
    expect(screen.getByLabelText('Quantity 1').getAttribute('aria-invalid')).toBe('true')
  })

  it('names the latest credit note when the draft is dated before it', async () => {
    await refusedPost(
      () => problem({ code: 'sales.credit_note_date_before_last', lastDate: '2026-12-03', lastNumber: 'KOR/2026/0004', traceId: PARENT }),
      () => void inEnglish(),
      'Post',
      'Yes',
    )

    expect(sentence()).toContain('the latest posted credit note KOR/2026/0004 (2026-12-03).')
  })

  it('says that a draft of an earlier day cannot be re-dated, not to change its date', async () => {
    const note = stored({ kind: 'credit_note', creditKind: 'return', correctsInvoiceId: 'i-0', lines: [milk] })
    stubApi({ [`GET ${INVOICE}`]: () => json(200, note), [`POST ${INVOICE}/post`]: () => problem({ code: 'sales.date_not_today', traceId: PARENT }) })
    inEnglish()
    fireEvent.click(await screen.findByRole('button', { name: 'Post' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: /^Yes/ }))

    await waitFor(() => expect(document.body.textContent).toContain(`The document was not posted: ${en['credit.dateNotToday']}`))
    expect(document.body.textContent).not.toContain('Change the date to today')
  })
})

describe('a member who cannot receive goods is told whom to ask (GH #1139)', () => {
  const advice =
    'Reduce the quantity, or if the wrong warehouse is chosen, choose the right one. If the goods are here but not in stock, ask the warehouse keeper or an administrator to receive them.'
  const seller = () => {
    member.permissions = ['sales.read', 'sales.write', 'sales.post', 'inventory.read']
  }

  it('under a refused post', async () => {
    seller()
    await refusedShort(() => shortage(PARENT), () => void inEnglish(), 'Post', 'Yes')

    expect(next()).toBe(`The sale is saved as a draft. ${advice}`)
  })

  it('under the short line of a refused post, which has no window (ERPCO-993)', async () => {
    seller()
    stubApi({ [`GET ${INVOICE}`]: () => json(200, stored({ lines: [milk] })), [`POST ${INVOICE}/post`]: () => shortage(PARENT) })
    inEnglish()
    fireEvent.click(await screen.findByRole('button', { name: 'Post' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: /^Yes/ }))

    await waitFor(() => expect(text(document.querySelector('.line-short'))).toContain(`The sale is saved as a draft. ${advice}`))
  })

  it('in the warning before posting', async () => {
    seller()

    expect(await warningOf([SHORT_MILK], () => void inEnglish())).toContain(
      `Posting will be refused unless the company allows negative stock. ${advice}`,
    )
  })
})
