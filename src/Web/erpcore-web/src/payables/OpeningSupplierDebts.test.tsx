import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json } from '../expenses/testing'
import az from '../locales/az.json'
import { OpeningSupplierDebts } from './OpeningSupplierDebts'
import { serveSuppliers, supplierDebt, text } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

// The picker has its own tests; here a choice is one click: the first line takes one supplier and the next lines another.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: (props: { ariaLabel: string; label: string; onChange: (id: string, label: string) => void }) => (
    <button
      type="button"
      aria-label={props.ariaLabel}
      onClick={() => (props.ariaLabel.endsWith(' 1') ? props.onChange('s-1', 'Alfa MMC') : props.onChange('s-2', 'Şirin Süd'))}
    >
      {props.label || '…'}
    </button>
  ),
}))

beforeEach(() => {
  session.permissions = ['payments.out', 'payments.opening', 'parties.read', 'inventory.cost.read']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <OpeningSupplierDebts currency="AZN" />
    </IntlProvider>,
  )
const form = () => screen.findByRole('form', { name: az['opening.suppliers'] })
function fill(entry: HTMLElement, line: number, value: string) {
  fireEvent.click(within(entry).getByRole('button', { name: `${az['form.field.supplier']}, sətir ${line}` }))
  const field = within(entry).getByLabelText(`${az['payment.amount']}, sətir ${line}`)
  fireEvent.change(field, { target: { value } })
  fireEvent.blur(field)
}

describe('the opening debts to suppliers', () => {
  it('sends the lines together and leaves an empty one out', async () => {
    const { sent } = serveSuppliers({ answer: () => json({ rows: [] }, 201) })
    show()
    const entry = await form()
    fill(entry, 1, '500')
    fireEvent.click(within(entry).getByRole('button', { name: az['opening.suppliers.add'] }))
    fill(entry, 2, '200,50')
    fireEvent.click(within(entry).getByRole('button', { name: az['opening.suppliers.add'] }))
    expect(within(entry).getByRole('button', { name: /700,50\s₼/ })).toBeTruthy()
    fireEvent.submit(entry)

    expect(await screen.findByText(az['form.saved'])).toBeTruthy()
    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      [
        '/api/payments/supplier-opening-debts',
        {
          lines: [
            { supplierId: 's-1', amount: '500' },
            { supplierId: 's-2', amount: '200.50' },
          ],
        },
      ],
    ])
    expect(sent[0].key).toBeTruthy()
  })

  it('lists every wrong line with its supplier before anything is sent', async () => {
    const { sent } = serveSuppliers()
    show()
    const entry = await form()
    fireEvent.click(within(entry).getByRole('button', { name: `${az['form.field.supplier']}, sətir 1` }))
    fireEvent.click(within(entry).getByRole('button', { name: az['opening.suppliers.add'] }))
    fill(entry, 2, '1,234')
    fireEvent.submit(entry)

    const alert = await within(entry).findByRole('alert')
    const [first, second] = within(alert).getAllByRole('listitem')
    expect(within(alert).getAllByRole('listitem')).toHaveLength(2)
    expect(first.textContent).toBe(`Sətir 1: Alfa MMC ${az['opening.debt.amountInvalid']}`)
    // Decision 217: what was written and what to write instead.
    const mark = az['record.amountMarkWhole'].replace('{typed}', '1,234').replace('{whole}', '1234')
    expect(second.textContent).toBe(`Sətir 2: Şirin Süd ${mark}`)
    expect(sent).toEqual([])
  })

  it('flags the line that repeats a supplier, before the server can call the debt entered', async () => {
    const { sent } = serveSuppliers()
    show()
    const entry = await form()
    fill(entry, 1, '10')
    fireEvent.click(within(entry).getByRole('button', { name: az['opening.suppliers.add'] }))
    fill(entry, 2, '20')
    fireEvent.click(within(entry).getByRole('button', { name: az['opening.suppliers.add'] }))
    fill(entry, 3, '30')
    fireEvent.submit(entry)

    const alert = await within(entry).findByRole('alert')
    expect(within(alert).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      `Sətir 3: Şirin Süd ${az['opening.suppliers.supplierTwice'].replace('{line}', '2')}`,
    ])
    expect(sent).toEqual([])
  })

  it('leaves the cursor alone when a refusal names no line', async () => {
    const code = 'payments.start_date_missing'
    serveSuppliers({ answer: () => json({ title: code, status: 409, code }, 409) })
    show()
    const entry = await form()
    fill(entry, 1, '1,234')
    fireEvent.submit(entry)
    const amount = within(entry).getByLabelText(`${az['payment.amount']}, sətir 1`)
    await waitFor(() => expect(document.activeElement).toBe(amount))

    fill(entry, 1, '10')
    const add = within(entry).getByRole('button', { name: az['opening.suppliers.add'] })
    add.focus()
    fireEvent.submit(entry)

    await within(entry).findByRole('alert')
    await waitFor(() => expect(within(entry).getByRole('button', { name: /10,00/ }).hasAttribute('disabled')).toBe(false))
    expect(document.activeElement).toBe(add)
  })

  it('names the line on screen that the server refused', async () => {
    const code = 'payments.supplier_debt_exists'
    serveSuppliers({
      answer: () => json({ title: code, status: 409, code, errors: { '/lines/0/supplierId': [code] } }, 409),
    })
    show()
    const entry = await form()
    fireEvent.click(within(entry).getByRole('button', { name: az['opening.suppliers.add'] }))
    // The first line stays empty: what the server calls line 1 is the second on screen.
    fill(entry, 2, '10')
    fireEvent.submit(entry)

    expect((await within(entry).findByRole('alert')).textContent).toContain('Sətir 2: Şirin Süd')
  })

  it('names every line the server found wrong', async () => {
    const lineFaults = [
      { line: 1, field: 'supplierId', code: 'payments.supplier_debt_exists' },
      { line: 2, field: 'supplierId', code: 'payments.supplier_not_allowed' },
    ]
    serveSuppliers({
      answer: () =>
        json({ title: lineFaults[0].code, status: 409, code: lineFaults[0].code, errors: { '/lines/0/supplierId': ['x'] }, lineFaults }, 409),
    })
    show()
    const entry = await form()
    fill(entry, 1, '10')
    fireEvent.click(within(entry).getByRole('button', { name: az['opening.suppliers.add'] }))
    fill(entry, 2, '20')
    fireEvent.submit(entry)

    const [exists, notAllowed] = within(await within(entry).findByRole('alert')).getAllByRole('listitem')
    expect(exists.textContent).toContain(az['refusal.payments.supplier_debt_exists'])
    expect(exists.textContent).toContain('Sətir 1')
    expect(notAllowed.textContent).toContain(az['refusal.payments.supplier_not_allowed'])
    expect(notAllowed.textContent).toContain('Sətir 2')
  })

  it('takes a debt back with a reason and no date', async () => {
    const { sent } = serveSuppliers({ debts: () => [supplierDebt('d-1')], answer: () => json(supplierDebt('d-2'), 201) })
    show()
    fireEvent.click(await screen.findByRole('button', { name: `${az['journal.action.cancelRecord']}: Alfa MMC` }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).queryByLabelText(az['journal.reverse.date'])).toBeNull()
    fireEvent.change(within(dialog).getByLabelText(az['journal.reverse.reason']), { target: { value: 'səhv' } })
    fireEvent.submit(dialog.querySelector('form')!)

    expect(await screen.findByText(az['opening.suppliers.reverse.done'])).toBeTruthy()
    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      ['/api/payments/supplier-opening-debts/d-1/reverse', { reason: 'səhv' }],
    ])
  })

  it('says beside each debt what is paid and left, the paid in full last, and adds up what is left', async () => {
    serveSuppliers({
      debts: () => [
        supplierDebt('d-1', { supplierName: 'Alfa MMC', amount: '90.00', paid: '90.00', remaining: '0.00' }),
        supplierDebt('d-2', { supplierId: 's-2', supplierName: 'Şirin Süd', amount: '623.50', paid: '250.00', remaining: '373.50' }),
        supplierDebt('d-3', { supplierId: 's-3', supplierName: 'Bərəkət', amount: '100.00', remaining: '100.00' }),
      ],
    })
    show()

    const table = await screen.findByRole('table', { name: az['opening.suppliers'] })
    const [head, first, second, last] = within(table).getAllByRole('row')
    expect(within(head).getAllByRole('columnheader').map((cell) => cell.textContent)).toEqual([
      az['form.field.supplier'],
      az['opening.debt.debt'],
      az['opening.debt.paid'],
      az['opening.debt.left'],
      az['opening.debt.actions'],
    ])
    expect(text(first)).toMatch(/Şirin Süd.*623,50 ₼.*250,00 ₼.*373,50 ₼/)
    expect(text(second)).toMatch(/Bərəkət.*100,00 ₼.*0,00 ₼.*100,00 ₼/)
    expect(text(last)).toContain('Alfa MMC')
    expect(text(last)).toContain(az['opening.debt.fullyPaid'])
    expect(text(document.querySelector('.opening-heading'))).toContain(`${az['opening.debt.leftTotal']} 473,50 ₼`)
    // A debt a payment went to is taken back only after the payment, as the server has it.
    const cancel = (name: string) => screen.getByRole('button', { name: `${az['journal.action.cancelRecord']}: ${name}` })
    expect(cancel('Şirin Süd').hasAttribute('disabled')).toBe(true)
    expect(cancel('Alfa MMC').hasAttribute('disabled')).toBe(true)
    expect(cancel('Bərəkət').hasAttribute('disabled')).toBe(false)
    expect(screen.getByText(az['opening.debt.paidNote'])).toBeTruthy()
  })

  // jsdom applies no media query: the class on the cell is read from the table and its rules from the source.
  it('names the typed debt on a phone card, where the first sum would read bare', async () => {
    serveSuppliers({ debts: () => [supplierDebt('d-1', { amount: '623.50', paid: '250.00', remaining: '373.50' })] })
    show()

    const table = await screen.findByRole('table', { name: az['opening.suppliers'] })
    const typed = table.querySelector('tbody td.opening-debt-typed')
    expect(typed?.getAttribute('data-label')).toBe(az['opening.debt.debt'])
    // A literal inside new URL would be rewritten by Vite to an asset address.
    const path = '../styles/phone.css'
    const phone = readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')
    expect(phone).toMatch(/td\.opening-debt-typed::before\s*\{\s*content: attr\(data-label\) ': ';/)
  })

  it('shows a VAT payer what is recorded and no way to add', async () => {
    serveSuppliers({ debts: () => [supplierDebt('d-1')], vatPayer: true })
    show()

    expect(await screen.findByText(az['opening.suppliers.vatPayer'])).toBeTruthy()
    expect(text(screen.getByRole('table', { name: az['opening.suppliers'] }))).toContain('Alfa MMC')
    expect(screen.queryByRole('form')).toBeNull()
  })

  it('only shows the debts to a member who may not enter them', async () => {
    session.permissions = ['payments.out', 'inventory.cost.read']
    serveSuppliers({ debts: () => [supplierDebt('d-1')] })
    show()

    await screen.findByText('Alfa MMC')
    expect(screen.queryByRole('form')).toBeNull()
    expect(screen.queryByRole('button', { name: `${az['journal.action.cancelRecord']}: Alfa MMC` })).toBeNull()
  })
})
