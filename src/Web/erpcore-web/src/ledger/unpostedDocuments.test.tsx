import axe from 'axe-core'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { UnpostedDocuments } from './UnpostedDocuments'

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const lost = (sourceType: string, extra: object = {}) => ({
  sourceType,
  sourceEventId: `id-${sourceType}`,
  number: null,
  recordedAt: '2026-12-01T09:05:00Z',
  ...extra,
})

function show(answer: () => Response) {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      asked.push(String(input))
      return answer()
    }),
  )
  const { container } = render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <main>
        <UnpostedDocuments />
      </main>
    </IntlProvider>,
  )
  return { asked, container }
}

describe('documents without a journal entry (ERPCO-651)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('lists them with what each one is and its number', async () => {
    const { asked, container } = show(() =>
      json({ total: 2, documents: [lost('sales.invoice', { number: 'INV/2026/0007' }), lost('payments.expense_reversal')] }),
    )

    const rows = (await screen.findByRole('table')).querySelectorAll('tbody tr')

    expect([...rows].map((row) => [...row.querySelectorAll('td')].slice(1).map((cell) => cell.textContent))).toEqual([
      ['Sales invoice', 'INV/2026/0007', 'id-sales.invoice'],
      ['Reversal of an expense', '', 'id-payments.expense_reversal'],
    ])
    expect(screen.queryByText(/oldest/)).toBeNull()
    expect(asked).toEqual(['/api/ledger/unposted'])
    expect((await axe.run(container, { rules: { 'color-contrast': { enabled: false } } })).violations).toEqual([])
  })

  it('says when there are more than it shows', async () => {
    show(() => json({ total: 1234, documents: [lost('sales.invoice')] }))
    expect(await screen.findByText('Showing the oldest 1 of 1,234.')).toBeTruthy()
  })

  it('says so when nothing is missing', async () => {
    show(() => json({ total: 0, documents: [] }))
    expect(await screen.findByText(en['unposted.none'])).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('never shows a failed read as nothing missing, and reads again on request', async () => {
    let fails = true
    show(() => (fails ? json({ title: 'Database is busy.', status: 503, code: 'ledger.busy' }, 503) : json({ total: 0, documents: [] })))

    expect((await screen.findByRole('alert')).textContent).toContain('Database is busy.')
    expect(screen.queryByText(en['unposted.none'])).toBeNull()

    fails = false
    fireEvent.click(screen.getByRole('button'))
    expect(await screen.findByText(en['unposted.none'])).toBeTruthy()
  })
})
