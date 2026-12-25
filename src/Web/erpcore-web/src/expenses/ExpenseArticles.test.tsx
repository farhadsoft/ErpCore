import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ExpenseArticles } from './ExpenseArticles'
import { article, json, refusal, serve, type Sent } from './testing'

vi.setConfig({ testTimeout: 15_000 })
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: ['*'] } }) }))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const saved = () => json(article('own-1'))
async function open(name: string | null, answer: (sent: Sent) => Response = saved, articles?: () => object[]) {
  const server = serve({ answer, articles })
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ExpenseArticles />
    </IntlProvider>,
  )
  fireEvent.click(await screen.findByRole('button', { name: name ?? new RegExp(az['expense.articles.add']) }))
  return { ...server, dialog: await screen.findByRole('dialog') }
}
const box = (dialog: HTMLElement, name: string) => within(dialog).getByRole<HTMLInputElement>('checkbox', { name })
const nameOf = (dialog: HTMLElement) => within(dialog).getByLabelText<HTMLInputElement>(az['expense.articles.name'])
const submit = (dialog: HTMLElement) => fireEvent.submit(dialog.querySelector('form')!)

describe('the expense articles', () => {
  it('adds an article of the company\'s own', async () => {
    const { sent, dialog } = await open(null)
    expect(within(dialog).queryByRole('checkbox', { name: az['expense.articles.active'] })).toBeNull()
    fireEvent.change(nameOf(dialog), { target: { value: ' Reklam ' } })
    fireEvent.click(box(dialog, az['expense.articles.forShops']))
    submit(dialog)

    await screen.findByText(az['form.saved'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      ['POST', '/api/payments/expense-articles', { name: 'Reklam', forShops: true }],
    ])
  })

  it('renames and retires an own article', async () => {
    const { sent, dialog } = await open('Çay və su')
    fireEvent.change(nameOf(dialog), { target: { value: 'Çay' } })
    fireEvent.click(box(dialog, az['expense.articles.active']))
    submit(dialog)

    await waitFor(() => expect(sent).toHaveLength(1))
    expect([sent[0].method, sent[0].path, sent[0].body]).toEqual([
      'PUT',
      '/api/payments/expense-articles/a-own-1',
      { name: 'Çay', active: false, forShops: false },
    ])
  })

  it('keeps what another administrator changed while the window was open', async () => {
    let tea = article('own-1', { name: 'Çay', builtIn: false })
    const { sent, dialog } = await open('Çay', saved, () => [tea])
    tea = { ...tea, forShops: true }
    fireEvent.change(nameOf(dialog), { target: { value: 'Çay və su' } })
    submit(dialog)

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].body).toEqual({ name: 'Çay və su', active: true, forShops: true })
  })

  it('keeps the name of a built-in article and does not send it', async () => {
    const { sent, dialog } = await open(az['expense.article.transport'])
    expect(nameOf(dialog).readOnly).toBe(true)
    fireEvent.click(box(dialog, az['expense.articles.forShops']))
    submit(dialog)

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].body).toEqual({ active: true, forShops: false })
  })

  it('does not offer salaries to the shops', async () => {
    const { dialog } = await open(az['expense.article.salary'])

    expect(within(dialog).queryByRole('checkbox', { name: az['expense.articles.forShops'] })).toBeNull()
  })

  it('says why a name was refused and keeps the window open', async () => {
    const { dialog } = await open(null, () => refusal('payments.article_exists', 409))
    fireEvent.change(nameOf(dialog), { target: { value: 'Çay və su' } })
    submit(dialog)

    expect((await within(dialog).findByText(az['refusal.payments.article_exists']))).toBeTruthy()
  })
})
