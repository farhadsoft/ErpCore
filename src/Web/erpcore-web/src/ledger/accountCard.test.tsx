import axe from 'axe-core'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { AccountCard } from './AccountCard'

const CARD = '/api/ledger/accounts/211/entries'

// The truncation test shrinks the limit: drawing 500 rows to read one warning took seconds (GH #809). The request still
// asks for the real one, which the first test checks.
const limit = vi.hoisted(() => ({ rows: 500 }))
vi.mock('./api', async (original) => ({
  ...(await original<typeof import('./api')>()),
  get CARD_LIMIT() {
    return limit.rows
  },
}))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const accounts = [{ id: 'a', code: '211', name: 'Alıcılar', type: 'asset', parentCode: null, isActive: true }]

const row = (extra: object = {}) => ({
  entryId: 'e-1',
  date: '2026-12-01',
  description: 'Qaimə INV-2026-000001',
  debit: '118.00',
  credit: '0.00',
  balance: '118.00',
  ...extra,
})

const card = (rows: object[]) => ({ code: '211', name: 'Alıcılar', currency: 'AZN', balance: '118.00', rows })

const entry = {
  id: 'e-1',
  date: '2026-12-01',
  description: 'Qaimə INV-2026-000001',
  sourceType: 'sales.invoice.reversal',
  sourceEventId: 's-1',
  reversesEntryId: 'e-0',
  currency: 'AZN',
  totalDebit: '118.00',
  totalCredit: '118.00',
  lines: [
    { lineNo: 1, accountCode: '211', accountName: 'Alıcılar', debit: '118.00', credit: '0.00' },
    { lineNo: 2, accountCode: '601', accountName: 'Satış gəliri', debit: '0.00', credit: '118.00' },
  ],
}

function stubApi(answer: (url: URL) => Response | undefined) {
  const asked: { url: URL; method: string }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      asked.push({ url, method: init?.method ?? 'GET' })
      const given = answer(url)
      if (given) return given
      if (url.pathname === '/api/ledger/accounts') return json(accounts)
      if (url.pathname === CARD) return json(card([row()]))
      if (url.pathname === '/api/ledger/entries/e-1') return json(entry)
      return json({}, 404)
    }),
  )
  return asked
}

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <AccountCard />
      </main>
    </IntlProvider>,
  )
}

async function chooseAccount() {
  await screen.findByRole('option', { name: '211 Alıcılar' })
  fireEvent.change(screen.getByRole('combobox', { name: az['movements.account'] }), { target: { value: '211' } })
}

const cells = (table: HTMLElement, part: 'tbody' | 'tfoot') =>
  Array.from(table.querySelectorAll<HTMLTableRowElement>(`${part} tr`)).map((line) =>
    Array.from(line.cells).map((cell) => cell.textContent?.replace(/\s/g, ' ')),
  )

describe('account card (ERPCO-253)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    limit.rows = 500
  })

  it('asks for no card until an account is chosen, then shows its lines as the server gives them', async () => {
    const asked = stubApi(() => undefined)
    show()
    await screen.findByRole('option', { name: '211 Alıcılar' })
    expect(asked.map((request) => request.url.pathname)).toEqual(['/api/ledger/accounts'])

    await chooseAccount()

    const table = await screen.findByRole('table')
    expect(cells(table, 'tbody')).toEqual([['01.12.2026', 'Qaimə INV-2026-000001', '118,00', '0,00', '118,00']])
    expect(asked.at(-1)!.url.search).toBe('?limit=500')
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('tells a visitor what to do before an account is chosen', async () => {
    stubApi(() => undefined)
    show()

    expect(await screen.findByText(az['accountCard.pick'])).toBeTruthy()
    expect(screen.getByText(az['accountCard.pickHint'])).toBeTruthy()

    await chooseAccount()
    await screen.findByRole('table')
    expect(screen.queryByText(az['accountCard.pick'])).toBeNull()
  })

  it('opens the whole entry behind a line, read only', async () => {
    const asked = stubApi(() => undefined)
    show()
    await chooseAccount()

    fireEvent.click(await screen.findByRole('button', { name: 'Qaimə INV-2026-000001' }))

    const dialog = await screen.findByRole('dialog', { name: az['ledger.entry.title'] })
    const table = await within(dialog).findByRole('table')
    expect(cells(table, 'tbody')).toEqual([
      ['211 Alıcılar', '118,00', '0,00'],
      ['601 Satış gəliri', '0,00', '118,00'],
    ])
    expect(within(dialog).getByText(az['ledger.source.invoice'])).toBeTruthy()
    expect(within(dialog).getByText(az['ledger.entry.reversal'])).toBeTruthy()
    // No reversal from here: the dialog only closes, and nothing was ever written.
    const buttons = within(dialog).getAllByRole('button').map((button) => button.getAttribute('aria-label') ?? button.firstChild?.textContent)
    expect(buttons).toEqual([az['dialog.close'], az['movements.close']])
    expect(asked.every((request) => request.method === 'GET')).toBe(true)
  })

  it('says so when the server cut the card at its limit', async () => {
    limit.rows = 3
    stubApi((url) =>
      url.pathname === CARD ? json(card(Array.from({ length: 3 }, (_, i) => row({ entryId: `e-${i}` })))) : undefined,
    )
    show()
    await chooseAccount()

    expect((await screen.findByRole('alert')).textContent).toBe(az['accountCard.truncated'].replace('{n}', '3'))
  })

  it('says the permission is missing', async () => {
    stubApi((url) => (url.pathname === '/api/ledger/accounts' ? json({}, 403) : undefined))
    show()

    expect((await screen.findByRole('alert')).textContent).toBe(az['trialBalance.forbidden'])
  })

  it('offers another try after a failure', async () => {
    let fail = true
    stubApi((url) => (url.pathname === CARD && fail ? json({ title: 'Xəta baş verdi', code: 'ledger.failed' }, 500) : undefined))
    show()
    await chooseAccount()
    expect((await screen.findByRole('alert')).textContent).toContain('Xəta baş verdi')

    fail = false
    fireEvent.click(screen.getByRole('button', { name: az['journal.retry'] }))

    expect(await screen.findByRole('table')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('has no accessibility violations', async () => {
    stubApi(() => undefined)
    show()
    await chooseAccount()
    await screen.findByRole('table')

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })

    expect(results.violations).toEqual([])
  })
})
