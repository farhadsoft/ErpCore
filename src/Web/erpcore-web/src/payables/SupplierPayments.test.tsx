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

  const summed = (cash: string, bank: string, total: string) => ({
    currency: 'AZN',
    count: 2,
    total,
    methods: [
      { method: 'cash', count: 1, amount: cash },
      { method: 'bank', count: 1, amount: bank },
    ],
  })
  const foot = () => Array.from(document.querySelectorAll('tfoot tr')).map((row) => text(row))

  it('adds up the whole period by method under the list, and filters both by one method (ERPCO-951)', async () => {
    const { pages, sums } = serveSuppliers({
      payments: [supplierPayment('1')],
      totals: (query) =>
        query.get('method') === 'bank' ? summed('0.00', '1200.00', '1200.00') : summed('800.00', '1200.00', '2000.00'),
    })
    show()
    await rows(1)

    await waitFor(() =>
      expect(foot()).toEqual(['Nağd, bütün dövr800,00 ₼', 'Bank, bütün dövr1 200,00 ₼', 'Cəmi, bütün dövr2 000,00 ₼']),
    )

    fireEvent.change(screen.getByLabelText(az['journal.column.method']), { target: { value: 'bank' } })
    await waitFor(() => expect(foot()).toEqual(['Bank, bütün dövr1 200,00 ₼']))
    expect(new URLSearchParams(pages.at(-1)).get('method')).toBe('bank')
    expect(new URLSearchParams(sums.at(-1)).get('method')).toBe('bank')
    expect(new URLSearchParams(sums.at(-1)).get('from')).toBe(new URLSearchParams(pages.at(-1)).get('from'))
  })

  it('reads the totals again after a payment is taken back (ERPCO-951)', async () => {
    let paid = '800.00'
    serveSuppliers({
      payments: [supplierPayment('p-1')],
      totals: () => summed(paid, '0.00', paid),
      answer: () => {
        paid = '0.00'
        return json(supplierPayment('p-2', { reversesId: 'p-1', amount: '-800.00' }), 201)
      },
    })
    show()
    fireEvent.click((await rows(1))[0])
    await waitFor(() => expect(foot().at(-1)).toBe('Cəmi, bütün dövr800,00 ₼'))
    fireEvent.click(reverse())
    const dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['journal.reverse.date']).value).toBe('2026-12-10'))
    fireEvent.change(within(dialog).getByLabelText(az['journal.reverse.reason']), { target: { value: 'səhv' } })
    fireEvent.submit(dialog.querySelector('form')!)

    await waitFor(() => expect(foot().at(-1)).toBe('Cəmi, bütün dövr0,00 ₼'))
  })

  it('says nothing matches the filter, not only the period, once a method is chosen (ERPCO-951)', async () => {
    serveSuppliers({ payments: [] })
    show()
    expect(await screen.findByText(az['supplierPayments.noneInPeriod'])).toBeTruthy()

    fireEvent.change(screen.getByLabelText(az['journal.column.method']), { target: { value: 'bank' } })

    expect(await screen.findByText(az['journal.empty.rowsFiltered'])).toBeTruthy()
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

describe('a new payment from the list (ERPCO-1039)', () => {
  const name = new RegExp(`^${az['payables.pay']}`)
  const add = () => screen.queryByRole('button', { name })

  beforeEach(() => {
    session.permissions = ['payments.out', 'inventory.cost.read']
  })

  it('asks whom to pay among those we owe, then opens the payment to that one', async () => {
    const { reads } = serveSuppliers({ payments: [supplierPayment('1')] })
    show()
    await rows(1)

    fireEvent.click(await screen.findByRole('button', { name }))
    const choose = await screen.findByRole('dialog')
    await waitFor(() => expect(within(choose).getAllByRole('row')).toHaveLength(3))
    // Those we owe, each with the debt; goods from nobody named cannot be paid.
    expect(within(choose).getAllByRole('row').slice(1).map((row) => text(row))).toEqual(['Alfa MMC1 140,00 ₼', 'Şirin Süd200,00 ₼'])
    fireEvent.change(within(choose).getByRole('textbox'), { target: { value: 'alfa' } })
    await waitFor(() => expect(within(choose).getAllByRole('row')).toHaveLength(2))
    fireEvent.keyDown(within(choose).getByRole('textbox'), { key: 'Enter' })

    expect(await screen.findByRole('dialog', { name: az['supplierPayments.pay.title'] })).toBeTruthy()
    await waitFor(() => expect(reads).toContain('/api/payments/payables/s-1'))
    expect(reads.filter((path) => path === '/api/payments/payables')).toHaveLength(1)
  })

  it('says that nothing is owed to anybody', async () => {
    serveSuppliers({ list: () => ({ total: '0.00', suppliers: 0, rows: [], currency: 'AZN' }), payments: [supplierPayment('1')] })
    show()
    await rows(1)

    fireEvent.click(await screen.findByRole('button', { name }))

    expect(await within(await screen.findByRole('dialog')).findByText(az['payables.none'])).toBeTruthy()
  })

  it('is not offered in a company that pays VAT, which keeps no supplier debts here', async () => {
    const { reads } = serveSuppliers({ payments: [supplierPayment('1')], vatPayer: true })
    show()
    await rows(1)
    await waitFor(() => expect(reads).toContain('/api/sales/vat-status'))

    await new Promise((resolve) => setTimeout(resolve, 100))
    expect(add()).toBeNull()
  })

  it('is not offered to a member who may not see costs', async () => {
    session.permissions = ['payments.out', 'payments.reverse']
    serveSuppliers({ payments: [supplierPayment('1')] })
    show()
    await rows(1)

    expect(add()).toBeNull()
  })
})
