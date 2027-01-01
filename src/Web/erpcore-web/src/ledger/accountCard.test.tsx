import axe from 'axe-core'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { AccountCard } from './AccountCard'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

const CARD = '/api/ledger/accounts/211/entries'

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

const card = (rows: object[], extra: object = {}) => ({
  code: '211',
  name: 'Alıcılar',
  currency: 'AZN',
  openingBalance: '0.00',
  totalDebit: '118.00',
  totalCredit: '0.00',
  balance: '118.00',
  lineCount: rows.length,
  offset: 0,
  unresolvedPostingFailures: 0,
  rows,
  ...extra,
})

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
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: '2026-12-23' }))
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
  })

  it('asks for no card until an account is chosen, then shows its lines as the server gives them', async () => {
    const asked = stubApi(() => undefined)
    show()
    await screen.findByRole('option', { name: '211 Alıcılar' })
    expect(asked.map((request) => request.url.pathname)).toEqual(['/api/ledger/accounts'])

    await chooseAccount()

    const table = await screen.findByRole('table')
    expect(cells(table, 'tbody')).toEqual([
      ['01.12.2026', az['trialBalance.opening'], '', '', '–', '–'],
      ['01.12.2026', 'Qaimə INV-2026-000001', '118,00', '–', '118,00', '–'],
    ])
    expect(cells(table, 'tfoot')).toEqual([
      [az['trialBalance.turnover'], '118,00', '0,00', '', ''],
      [az['trialBalance.closing'], '', '', '118,00', '–'],
    ])
    // Not the last request of all: the head of the printed page reads the company after the card (ERPCO-1048).
    expect(asked.filter((request) => request.url.pathname === CARD).at(-1)!.url.search).toBe('?from=2026-12-01&to=2026-12-31&limit=100')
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

  it('says on the printed paper that the period is all, when none is chosen (ERPCO-879)', async () => {
    stubApi(() => undefined)
    show()
    await chooseAccount()
    await screen.findByRole('table')

    fireEvent.click(screen.getByRole('button', { name: /^Dövr:/ }))
    const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
    fireEvent.click(within(dialog).getByRole('button', { name: az['journal.period.all'] }))

    await waitFor(() => expect(document.querySelector('.report-paper .report-summary li')?.textContent).toBe('Dövr: Hamısı'))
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

  const pages = (second: object = {}) =>
    stubApi((url) => {
      if (url.pathname !== CARD) return undefined
      const offset = Number(url.searchParams.get('offset') ?? 0)
      const lines = [row({ entryId: `e-${offset}`, description: `Sətir ${offset + 1}` })]
      return json(card(lines, { lineCount: 2, offset, ...(offset ? second : {}) }))
    })

  it('shows the lines a page at a time, with the totals of the whole period', async () => {
    const asked = pages()
    show()
    await chooseAccount()
    expect(await screen.findByText(az['accountCard.wholePeriod'], { exact: false })).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: 'Daha 1 sətir göstər' }))

    expect(await screen.findByRole('button', { name: 'Sətir 2' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Sətir 1' })).toBeTruthy()
    expect(asked.at(-1)!.url.search).toBe('?from=2026-12-01&to=2026-12-31&offset=1&limit=100')
    expect(screen.queryByText(az['accountCard.wholePeriod'], { exact: false })).toBeNull()
  })

  it('starts the card again when the journal moved between two pages', async () => {
    const asked = pages({ balance: '200.00' })
    show()
    await chooseAccount()

    fireEvent.click(await screen.findByRole('button', { name: 'Daha 1 sətir göstər' }))

    await waitFor(() =>
      expect(asked.filter((request) => request.url.pathname === CARD && !request.url.searchParams.has('offset'))).toHaveLength(2),
    )
    expect(screen.queryByRole('button', { name: 'Sətir 2' })).toBeNull()
    expect(await screen.findByText(az['accountCard.reread'])).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: az['reports.generate'] }))
    expect(screen.queryByText(az['accountCard.reread'])).toBeNull()
  })

  it('reads the next page when the button is pressed the moment the card appears', async () => {
    const asked = pages()
    show()
    await chooseAccount()
    // Before React has run the effects of the answer: clicked in the same turn as the button is drawn.
    const observer = new MutationObserver(() => {
      const more = screen.queryByRole('button', { name: 'Daha 1 sətir göstər' })
      if (!more) return
      observer.disconnect()
      more.click()
    })
    observer.observe(document.body, { childList: true, subtree: true })

    expect(await screen.findByRole('button', { name: 'Sətir 2' })).toBeTruthy()
    expect(asked.filter((request) => request.url.searchParams.get('offset') === '1')).toHaveLength(1)
  })

  it('drops a later page that arrives after the period was changed', async () => {
    let answer: (response: Response) => void = () => {}
    const asked = pages()
    const served = globalThis.fetch
    vi.stubGlobal(
      'fetch',
      vi.fn((input: RequestInfo | URL, init?: RequestInit) =>
        String(input).includes('offset=1')
          ? new Promise<Response>((resolve) => (answer = resolve))
          : served(input, init),
      ),
    )
    show()
    await chooseAccount()
    fireEvent.click(await screen.findByRole('button', { name: 'Daha 1 sətir göstər' }))

    fireEvent.click(screen.getByRole('button', { name: /^Dövr:/ }))
    const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: '2026-11-01' } })
    await waitFor(() => expect(asked.at(-1)!.url.searchParams.get('from')).toBe('2026-11-01'))
    await screen.findByRole('button', { name: 'Sətir 1' })
    await act(async () => answer(json(card([row({ description: 'Köhnə' })], { balance: '999.00', offset: 1 }))))

    expect(screen.queryByRole('button', { name: 'Köhnə' })).toBeNull()
    expect(screen.queryByText(az['accountCard.reread'])).toBeNull()
  })

  it('warns that documents failed to post', async () => {
    stubApi((url) => (url.pathname === CARD ? json(card([row()], { unresolvedPostingFailures: 2 })) : undefined))
    show()
    await chooseAccount()

    expect((await screen.findByRole('alert')).textContent).toContain('2')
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

  // jsdom applies no media query: the roles and the class are read from the page, the rule from the stylesheet.
  it('keeps its table meaning and a full-width account box for the phone form', async () => {
    stubApi(() => undefined)
    show()
    await chooseAccount()

    const table = await screen.findByRole('table')
    for (const [tag, role] of [['thead, tbody, tfoot', 'rowgroup'], ['tr', 'row'], ['td', 'cell']]) {
      for (const element of table.querySelectorAll(tag)) expect(element.getAttribute('role')).toBe(role)
    }
    expect(screen.getByRole('combobox').closest('label')!.className).toBe('account-pick')
    const path = '../styles/phone.css'
    const phone = readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')
    expect(phone).toContain('.report-page .report-parameters > label.account-pick select')
  })
})
