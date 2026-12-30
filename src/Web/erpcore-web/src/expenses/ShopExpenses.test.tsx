import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ShopExpenses } from './ShopExpenses'
import { expense, refusal, serve, SHOPS } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ warehouseIds: undefined as string[] | undefined }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: {
      userId: 'u-me',
      permissions: ['payments.shop_expense'],
      restrictLocations: session.warehouseIds !== undefined,
      warehouseIds: session.warehouseIds,
    },
  }),
}))

afterEach(() => {
  session.warehouseIds = undefined
  cleanup()
  vi.unstubAllGlobals()
})

async function open() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ShopExpenses />
    </IntlProvider>,
  )
  fireEvent.keyDown(document.body, { key: 'Insert' })
  const dialog = await screen.findByRole('dialog')
  fireEvent.click(await within(dialog).findByRole('radio', { name: az['expense.article.transport'] }))
  const amount = within(dialog).getByLabelText(az['payment.amount'])
  fireEvent.change(amount, { target: { value: '35' } })
  fireEvent.blur(amount)
  return dialog
}

describe('the expenses of the own shop', () => {
  it('shows today\'s list, and no way to take one back', async () => {
    const { reads } = serve({ rows: [expense('1')], shops: [SHOPS[0]] })
    const dialog = await open()

    await waitFor(() => expect(document.querySelectorAll('tbody tr')).toHaveLength(1))
    expect(new Set(reads.map((url) => url.pathname))).toEqual(new Set(['/api/payments/shop-expenses']))
    const headings = [...document.querySelectorAll('thead th')].map((heading) => heading.textContent)
    expect(headings).toContain(az['expense.column.category'])
    for (const hidden of ['journal.column.date', 'expense.from', 'journal.column.recordedBy'] as const) {
      expect(headings).not.toContain(az[hidden])
    }
    expect(screen.getByText(az['expense.atShop.why'])).toBeTruthy()
    // The new-expense window's own "Ləğv et" is not a way to take a row back.
    const onList = screen.queryAllByRole('button', { name: az['journal.action.cancelRecord'] }).filter((button) => !dialog.contains(button))
    expect(onList).toEqual([])
  })

  it('opens on the first article, and a pick by mouse goes on to the amount (ERPCO-882)', async () => {
    serve({ shops: [SHOPS[0]] })
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <ShopExpenses />
      </IntlProvider>,
    )
    fireEvent.keyDown(document.body, { key: 'Insert' })
    const dialog = await screen.findByRole('dialog')
    await within(dialog).findByRole('radio', { name: az['expense.article.transport'] })
    const articles = within(dialog).getAllByRole('radio')
    await waitFor(() => expect(document.activeElement).toBe(articles[0]))
    const amount = within(dialog).getByLabelText(az['payment.amount'])

    // Space on a radio is a click with no press count: the cursor stays among the articles.
    fireEvent.click(articles[0], { detail: 0 })
    await new Promise((resolve) => requestAnimationFrame(resolve))
    expect(document.activeElement).toBe(articles[0])

    fireEvent.click(within(dialog).getByRole('radio', { name: az['expense.article.transport'] }), { detail: 1 })
    await waitFor(() => expect(document.activeElement).toBe(amount))
  })

  it('asks for no date and no source, and sends neither', async () => {
    const { sent } = serve({ shops: [SHOPS[0]] })
    const dialog = await open()
    expect(within(dialog).queryByLabelText(az['payment.date'])).toBeNull()
    expect(within(dialog).queryByLabelText(az['expense.from'])).toBeNull()
    fireEvent.submit(dialog.querySelector('form')!)

    await screen.findByText(az['expense.recorded'])
    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      ['/api/payments/shop-expenses', { category: 'transport', amount: '35' }],
    ])
    expect(sent[0].key).toBeTruthy()
  })

  it('starts at the one shop the member is limited to, in a company with several', async () => {
    session.warehouseIds = ['w-2']
    const { sent } = serve()
    const dialog = await open()
    const shop = await within(dialog).findByLabelText<HTMLSelectElement>(az['expense.shop'])
    expect([...shop.options].map((option) => option.textContent)).toEqual(['Nərimanov'])
    expect(shop.value).toBe('w-2')
    fireEvent.submit(dialog.querySelector('form')!)

    await screen.findByText(az['expense.recorded'])
    expect(sent[0].body).toEqual({ category: 'transport', amount: '35', warehouseId: 'w-2' })
  })

  it('shows today\'s last expenses of the shop after a lost answer', async () => {
    const { reads } = serve({
      rows: [expense('5', { comment: 'Taksi' })],
      shops: [SHOPS[0]],
      answer: () => {
        throw new TypeError('Failed to fetch')
      },
    })
    const dialog = await open()
    fireEvent.submit(dialog.querySelector('form')!)

    await within(dialog).findByText(az['expense.last.today'])
    expect(dialog.querySelector('.expense-last')?.textContent).toContain('Taksi')
    expect(within(dialog).getByRole('alert').textContent).toContain(az['lost.unknown'])
    expect(new Set(reads.map((url) => url.pathname))).toEqual(new Set(['/api/payments/shop-expenses']))
  })

  it('says what an administrator has to do when no article is open to the shops, and cannot save', async () => {
    const { sent } = serve({ articles: () => [], shops: [SHOPS[0]] })
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <ShopExpenses />
      </IntlProvider>,
    )
    fireEvent.keyDown(document.body, { key: 'Insert' })
    const dialog = await screen.findByRole('dialog')

    expect((await within(dialog).findByRole('alert')).textContent).toBe(az['expense.atShop.noArticles'])
    expect(dialog.querySelector<HTMLButtonElement>('[type=submit]')!.disabled).toBe(true)
    fireEvent.submit(dialog.querySelector('form')!)
    expect(within(dialog).getAllByRole('alert')).toHaveLength(1)
    expect(sent).toEqual([])
  })

  it('says whom to ask when the program does not know the shop', async () => {
    serve({ answer: () => refusal('payments.own_shop_unknown', 409) })
    const dialog = await open()
    fireEvent.submit(dialog.querySelector('form')!)

    expect((await within(dialog).findByRole('alert')).textContent).toContain(az['nav.item.usersRoles'])
  })
})
