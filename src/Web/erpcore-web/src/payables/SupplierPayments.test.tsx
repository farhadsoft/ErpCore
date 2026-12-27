import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json, TODAY } from '../expenses/testing'
import az from '../locales/az.json'
import { SupplierPayments } from './SupplierPayments'
import { serveSuppliers, supplierPayment, text } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

beforeEach(() => {
  session.permissions = ['payments.out', 'payments.reverse']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <SupplierPayments />
    </IntlProvider>,
  )
const bodyRows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('tbody tr'))
const rows = async (count: number) => {
  await waitFor(() => expect(bodyRows()).toHaveLength(count))
  return bodyRows()
}
const reverse = () => screen.getByRole('button', { name: az['journal.action.reverse'] })

describe('the payments to suppliers', () => {
  it('lists who was paid, from where and how much', async () => {
    serveSuppliers({ payments: [supplierPayment('1')] })
    show()

    const [row] = await rows(1)
    for (const part of ['TO/2026/1', '10.12.2026', 'Alfa MMC', 'Gənclik', '800,00']) expect(text(row)).toContain(part)
  })

  it('asks for fifty at a time and turns to those behind the mark', async () => {
    const payments = Array.from({ length: 51 }, (_, index) => supplierPayment(`p-${index}`, { number: `TO/2026/${index + 1}` }))
    const { pages } = serveSuppliers({ payments })
    show()

    await rows(50)
    expect(screen.getByText('50+ qeyd')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: az['records.pager.next'] }))

    const [last] = await rows(1)
    expect(text(last)).toContain('TO/2026/51')
    expect(screen.getByText('51 qeyd')).toBeTruthy()
    expect(pages.map((search) => new URLSearchParams(search)).map((query) => [query.get('limit'), query.get('cursor')])).toEqual([
      ['50', null],
      ['50', '50'],
    ])
  })

  it("takes a payment back on the payment's own date, not today", async () => {
    const { sent } = serveSuppliers({
      payments: [supplierPayment('p-1')],
      answer: () => json(supplierPayment('p-2', { reversesId: 'p-1', amount: '-800.00' }), 201),
    })
    show()
    fireEvent.click((await rows(1))[0])
    fireEvent.click(reverse())
    const dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['journal.reverse.date']).value).toBe('2026-12-10'))
    expect(TODAY).not.toBe('2026-12-10')
    fireEvent.change(within(dialog).getByLabelText(az['journal.reverse.reason']), { target: { value: 'səhv' } })
    fireEvent.submit(dialog.querySelector('form')!)

    expect(await screen.findByText(az['supplierPayments.reverse.done'])).toBeTruthy()
    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      ['/api/payments/supplier-payments/p-1/reverse', { date: '2026-12-10', reason: 'səhv' }],
    ])
  })

  it('does not take back a payment already reversed', async () => {
    serveSuppliers({ payments: [supplierPayment('1', { reversedById: '2' })] })
    show()
    fireEvent.click((await rows(1))[0])

    expect(reverse().getAttribute('aria-disabled') ?? String((reverse() as HTMLButtonElement).disabled)).toBe('true')
    fireEvent.click(reverse())
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('offers no reversal without the right to it', async () => {
    session.permissions = ['payments.out']
    serveSuppliers({ payments: [supplierPayment('1')] })
    show()
    await rows(1)

    expect(screen.queryByRole('button', { name: az['journal.action.reverse'] })).toBeNull()
  })
})
