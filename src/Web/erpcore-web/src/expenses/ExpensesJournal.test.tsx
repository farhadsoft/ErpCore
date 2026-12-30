import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ExpensesJournal } from './ExpensesJournal'
import { article, ARTICLES, expense, json, refusal, serve, SHOPS, TODAY } from './testing'

vi.setConfig({ testTimeout: 15_000 })

const session = { permissions: [] as string[] }
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

const show = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ExpensesJournal userId="u-me" />
    </IntlProvider>,
  )

const bodyRows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('tbody tr'))
const rows = async (count: number) => {
  await waitFor(() => expect(bodyRows()).toHaveLength(count))
  return bodyRows()
}
const text = (element: Element | null | undefined) => element?.textContent?.replace(/\u00a0/g, ' ') ?? ''
const undoButton = () => screen.getByRole('button', { name: az['journal.action.cancelRecord'] })
const why = () => document.getElementById(undoButton().getAttribute('aria-describedby') ?? '')?.textContent
const field = (dialog: HTMLElement, name: string) => within(dialog).getByLabelText<HTMLInputElement>(name)
const pick = (dialog: HTMLElement, name: string) => fireEvent.click(within(dialog).getByRole('radio', { name }))
const type = (dialog: HTMLElement, label: string, value: string) => {
  fireEvent.change(field(dialog, label), { target: { value } })
  fireEvent.blur(field(dialog, label))
}
const submit = (dialog: HTMLElement) => fireEvent.submit(dialog.querySelector('form')!)
const alertIn = async (dialog: HTMLElement) => text(await within(dialog).findByRole('alert'))

async function openNew() {
  // The toolbar comes with the company's date.
  await screen.findByRole('button', { name: /Xərc yaz/ })
  fireEvent.keyDown(document.body, { key: 'Insert' })
  const dialog = await screen.findByRole('dialog')
  await within(dialog).findByRole('radio', { name: az['expense.article.transport'] })
  await waitFor(() => expect(field(dialog, az['payment.date']).value).toBe(TODAY))
  return dialog
}

beforeEach(() => {
  session.permissions = ['payments.out', 'payments.reverse']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('the expense list', () => {
  it('asks for this month and never for every year first, and shows the rows with the server\'s totals', async () => {
    const { reads } = serve({ rows: [expense('2', { category: 'own-1', categoryName: 'Çay və su', books: 'pending' }), expense('1')] })
    show()

    const shown = await rows(2)
    expect(reads.map((url) => [url.searchParams.get('from'), url.searchParams.get('to')])).toEqual([['2026-12-01', '2026-12-31']])
    expect(text(shown[0])).toContain('Çay və su')
    expect(text(shown[0])).toContain(az['expense.books.pending'])
    expect(text(shown[1])).toContain(az['expense.article.transport'])
    expect(text(shown[1])).toContain('XM/2026/1')
    expect(text(shown[1])).toContain(az['sales.status.posted'])
    const totals = text(document.querySelector('.expense-totals'))
    expect(totals).toMatch(/Nəqliyyat1\s?035,00/)
    expect(totals).toMatch(/Cəmi1\s?047,50/)
  })

  it('says under the totals how many rows the journal does not have, and how much they are', async () => {
    serve({
      rows: [
        expense('4', { books: 'pending' }),
        expense('3', { books: 'failed', amount: '12.50' }),
        expense('2', { books: 'pending', amount: '-5.00' }),
        expense('1'),
      ],
    })
    show()
    await rows(4)

    expect(text(document.querySelector('.expense-unbooked'))).toMatch(/3 xərc, 42,50/)
  })

  it('says nothing of the kind when the journal has every row', async () => {
    serve({ rows: [expense('1')] })
    show()
    await rows(1)

    expect(document.querySelector('.expense-totals')).not.toBeNull()
    expect(document.querySelector('.expense-unbooked')).toBeNull()
  })

  it('filters by shop, category and where the money came from', async () => {
    const { reads } = serve({ rows: [expense('1')] })
    show()
    await rows(1)

    fireEvent.change(await screen.findByLabelText(az['expense.shop']), { target: { value: 'w-2' } })
    fireEvent.change(screen.getByLabelText(az['expense.column.category']), { target: { value: 'own-2' } })
    fireEvent.change(screen.getByLabelText(az['expense.from']), { target: { value: 'bank' } })

    await waitFor(() => {
      const last = reads.at(-1)!.searchParams
      expect([last.get('warehouseId'), last.get('category'), last.get('method')]).toEqual(['w-2', 'own-2', 'bank'])
    })
  })

  it('has no shop filter in a company with one shop', async () => {
    serve({ rows: [expense('1')], shops: [SHOPS[0]] })
    show()
    await rows(1)
    await screen.findByRole('option', { name: 'Köhnə maddə' })

    expect(screen.queryByLabelText(az['expense.shop'])).toBeNull()
  })
})

describe('recording an expense', () => {
  it('offers only the articles in use, chooses none, and sends what was typed with a key', async () => {
    const { sent, reads } = serve({ rows: [expense('1')] })
    show()
    await rows(1)
    const dialog = await openNew()

    expect(within(dialog).queryByRole('radio', { name: 'Köhnə maddə' })).toBeNull()
    expect(within(dialog).getAllByRole<HTMLInputElement>('radio').some((radio) => radio.checked)).toBe(false)
    submit(dialog)
    expect(await alertIn(dialog)).toBe(az['expense.incomplete.article'])
    expect(sent).toEqual([])

    pick(dialog, az['expense.article.transport'])
    fireEvent.change(await within(dialog).findByLabelText(az['expense.shop']), { target: { value: 'w-2' } })
    type(dialog, az['payment.amount'], '35')
    type(dialog, az['form.field.comment'], ' Taksi ')
    expect(text(dialog.querySelector('[type=submit]'))).toMatch(/^Yadda saxla: 35,00/)
    submit(dialog)

    await screen.findByText(az['expense.recorded'])
    expect(sent).toHaveLength(1)
    expect(sent[0].path).toBe('/api/payments/expenses')
    expect(sent[0].body).toEqual({
      category: 'transport',
      amount: '35',
      warehouseId: 'w-2',
      comment: 'Taksi',
      date: TODAY,
      method: 'cash',
    })
    expect(sent[0].key).toBeTruthy()
    await waitFor(() => expect(reads).toHaveLength(2))
  })

  it('starts at the shop the list is filtered by', async () => {
    serve({ rows: [expense('1')] })
    show()
    await rows(1)
    fireEvent.change(await screen.findByLabelText(az['expense.shop']), { target: { value: 'w-2' } })
    await rows(1)
    const dialog = await openNew()

    await waitFor(() => expect(field(dialog, az['expense.shop']).value).toBe('w-2'))
  })

  it('neither asks for nor sends a shop when the bank pays', async () => {
    const { sent } = serve()
    show()
    const dialog = await openNew()
    fireEvent.change(await within(dialog).findByLabelText(az['expense.shop']), { target: { value: 'w-2' } })
    fireEvent.change(field(dialog, az['expense.from']), { target: { value: 'bank' } })
    expect(within(dialog).queryByLabelText(az['expense.shop'])).toBeNull()
    pick(dialog, az['expense.article.rent'])
    type(dialog, az['payment.amount'], '900,50')
    submit(dialog)

    await screen.findByText(az['expense.recorded'])
    expect(sent[0].body).toEqual({ category: 'rent', amount: '900.50', date: TODAY, method: 'bank' })
  })

  it('repeats a lost request with the same key, and a second expense gets a new one', async () => {
    const { sent } = serve({
      answer: ({ body }, attempt) => {
        if (attempt === 1) throw new TypeError('network')
        return json(expense('new', body), 201)
      },
    })
    show()
    const dialog = await openNew()
    const fill = () => {
      pick(screen.getByRole('dialog'), az['expense.article.rent'])
      type(screen.getByRole('dialog'), az['payment.amount'], '35')
      submit(screen.getByRole('dialog'))
    }
    fill()
    await alertIn(dialog)
    // A second submit is ignored until the first one is over.
    await waitFor(() => expect(dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false))
    submit(dialog)
    fireEvent.click(await screen.findByRole('button', { name: az['expense.another'] }))
    fill()
    await waitFor(() => expect(sent).toHaveLength(3))

    expect(sent[1].key).toBe(sent[0].key)
    expect(sent[2].key).not.toBe(sent[1].key)
  })

  it.each([
    ['the network broke', () => { throw new TypeError('Failed to fetch') }],
    ['the server failed', () => json({ title: 'Boom' }, 500)],
    ['the first try is still running', () => refusal('idempotency.in_progress', 409)],
  ])('says it is not known whether it was recorded when %s, and shows the last ones of that date', async (_name, answer) => {
    let stored = [expense('1')]
    const { reads } = serve({
      rows: () => stored,
      answer: () => {
        stored = ['9', '8', '7', '6'].map((id) => expense(id, { comment: `Sətir ${id}` }))
        return answer()
      },
    })
    show()
    await rows(1)
    // The list is filtered to another shop: the window has to look past that.
    fireEvent.change(await screen.findByLabelText(az['expense.shop']), { target: { value: 'w-2' } })
    await rows(1)
    const dialog = await openNew()
    pick(dialog, az['expense.article.transport'])
    type(dialog, az['payment.amount'], '35')
    type(dialog, az['payment.date'], '2026-12-20')
    const before = reads.length
    submit(dialog)

    await waitFor(() => expect(dialog.querySelectorAll('.expense-last li')).toHaveLength(3))
    const said = await alertIn(dialog)
    expect(said).toContain(az['lost.unknown'])
    expect(said).toContain(az['lost.checkLast'])
    expect(said).not.toContain('qeydə alınmadı')
    expect(text(dialog.querySelector('.expense-last'))).toContain('Sətir 9')
    expect(text(dialog.querySelector('.expense-last'))).toContain('20.12.2026')
    const asked = () => reads.slice(before).map((url) => Object.fromEntries(url.searchParams))
    expect(asked()).toContainEqual({ from: '2026-12-20', to: '2026-12-20' })
    // The list behind is read again too.
    await waitFor(() => expect(asked()).toContainEqual(expect.objectContaining({ from: '2026-12-01', warehouseId: 'w-2' })))

    // Another article is another expense: the warning has to outlive that choice.
    pick(dialog, az['expense.article.rent'])
    expect(text(dialog)).toContain(az['lost.unknown'])
  })

  it('names the list when the last ones cannot be read either', async () => {
    let offline = false
    serve({
      rows: () => {
        if (offline) throw new TypeError('Failed to fetch')
        return []
      },
      answer: () => {
        offline = true
        throw new TypeError('Failed to fetch')
      },
    })
    show()
    const dialog = await openNew()
    pick(dialog, az['expense.article.rent'])
    type(dialog, az['payment.amount'], '35')
    submit(dialog)

    const said = await alertIn(dialog)
    expect(said).toContain(az['lost.unknown'])
    expect(said).toContain(az['lost.checkList'])
    await waitFor(() => expect(dialog.querySelector<HTMLButtonElement>('[type=submit]')!.disabled).toBe(false))
    expect(dialog.querySelector('.expense-last')).toBeNull()
  })

  it('still says that a refused expense was not recorded', async () => {
    serve({ answer: () => refusal('identity.period_closed', 409) })
    show()
    const dialog = await openNew()
    pick(dialog, az['expense.article.rent'])
    type(dialog, az['payment.amount'], '35')
    submit(dialog)

    expect(await alertIn(dialog)).toContain('Xərc qeydə alınmadı')
    expect(text(dialog)).not.toContain(az['lost.unknown'])
  })

  it('reads the list again when the window closes after a save: the entry is made by then', async () => {
    let books = 'pending'
    serve({ rows: () => [expense('1', { books })] })
    show()
    await rows(1)
    const dialog = await openNew()
    pick(dialog, az['expense.article.rent'])
    type(dialog, az['payment.amount'], '35')
    submit(dialog)
    const button = await screen.findByRole('button', { name: new RegExp(`^${az['expense.close']}`) })
    await waitFor(async () => expect(text((await rows(1))[0])).toContain(az['expense.books.pending']))
    books = 'posted'
    fireEvent.click(button)

    await waitFor(async () => expect(text((await rows(1))[0])).toContain(az['sales.status.posted']))
  })

  it('reads the articles again when the chosen one was retired meanwhile, and drops the choice', async () => {
    let articles = ARTICLES
    serve({
      articles: () => articles,
      answer: () => {
        articles = [article('rent')]
        return refusal('payments.article_retired', 409)
      },
    })
    show()
    const dialog = await openNew()
    pick(dialog, az['expense.article.transport'])
    type(dialog, az['payment.amount'], '35')
    submit(dialog)

    expect(await alertIn(dialog)).toContain(`«${az['expense.article.transport']}» xərc maddəsi daha istifadə olunmur.`)
    await waitFor(() => expect(within(dialog).getAllByRole('radio')).toHaveLength(1))
    submit(dialog)
    await waitFor(async () => expect(await alertIn(dialog)).toBe(az['expense.incomplete.article']))
  })
})

describe('taking an expense back', () => {
  it('needs both rights', async () => {
    for (const permissions of [['payments.out'], ['payments.reverse']]) {
      session.permissions = permissions
      serve({ rows: [expense('1')] })
      show()
      await rows(1)
      expect(screen.queryByRole('button', { name: az['journal.action.cancelRecord'] })).toBeNull()
      cleanup()
    }
  })

  it('says why a row cannot be taken back', async () => {
    serve({
      rows: [
        expense('4', { reversesId: '3', amount: '-35.00', reason: 'Səhv' }),
        expense('3', { reversedById: '4' }),
        expense('2', { books: 'pending' }),
        expense('1'),
      ],
    })
    show()
    const shown = await rows(4)
    expect(text(shown[0])).toContain('Səhv')
    expect(text(shown[0])).toContain(az['journal.entry.reversal'])
    expect(text(shown[1])).toContain(az['journal.entry.reversed'])
    const reasons = shown.map((row) => {
      fireEvent.click(row)
      return undoButton().getAttribute('aria-disabled') === 'true' ? why() : null
    })
    expect(reasons).toEqual([
      az['refusal.payments.not_reversible'],
      az['refusal.payments.already_reversed'],
      az['refusal.payments.original_not_booked'],
      null,
    ])
  })

  it('sends the date and the reason to the chosen expense with a key', async () => {
    const { sent } = serve({ rows: [expense('2'), expense('1')] })
    show()
    fireEvent.click((await rows(2))[1])
    fireEvent.click(undoButton())
    const dialog = await screen.findByRole('dialog', { name: az['expense.reverse.title'] })
    expect(text(dialog)).toContain('XM/2026/1')
    expect(text(dialog)).toContain(az['expense.reverse.hint'])
    expect(text(dialog)).not.toContain(az['journal.reverse.ledgerNote'])
    await waitFor(() => expect(field(dialog, az['journal.reverse.date']).value).toBe(TODAY))
    fireEvent.change(field(dialog, az['journal.reverse.reason']), { target: { value: 'Səhv məbləğ' } })
    submit(dialog)

    await screen.findByText(az['expense.reverse.done'])
    expect(sent[0].path).toBe('/api/payments/expenses/1/reverse')
    expect(sent[0].body).toEqual({ date: TODAY, reason: 'Səhv məbləğ' })
    expect(sent[0].key).toBeTruthy()
  })
})
