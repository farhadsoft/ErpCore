import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { StatusBar } from '../components/StatusBar'
import { InWindows } from '../documents/testingWindows'
import { refusal } from '../expenses/testing'
import az from '../locales/az.json'
import { Payables } from './Payables'
import { serveSuppliers, text } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

beforeEach(() => {
  session.permissions = ['payments.out', 'inventory.cost.read']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows>
        <Payables />
      </InWindows>
    </IntlProvider>,
  )
/** The rows of the window on screen. */
const bodyRows = () =>
  Array.from(document.querySelectorAll<HTMLTableRowElement>('tbody tr')).filter((row) => !row.closest('[hidden]'))
const rows = async (count: number) => {
  await waitFor(() => expect(bodyRows()).toHaveLength(count))
  return bodyRows()
}
const pay = () => screen.getByRole('button', { name: new RegExp(az['payables.pay']) })

describe('whom we owe', () => {
  it('shows the total, every supplier and the goods from nobody named, and finds one by name', async () => {
    serveSuppliers()
    show()

    const [first, , unnamed] = await rows(3)
    expect(text(first)).toContain('Alfa MMC')
    expect(text(first)).toContain('1 140,00')
    expect(text(unnamed)).toContain(az['payables.unnamed'])
    expect(text(document.querySelector('.payables-total'))).toContain('1 460,00')
    expect(text(document.querySelector('.payables-total'))).toContain('2 təchizatçı')

    fireEvent.change(screen.getByLabelText(az['payables.search']), { target: { value: 'şirin' } })
    expect(text((await rows(1))[0])).toContain('Şirin Süd')
  })

  it('pays the selected supplier, and nothing for goods from nobody named', async () => {
    serveSuppliers()
    show()
    const [first, , unnamed] = await rows(3)

    fireEvent.click(unnamed)
    fireEvent.click(pay())
    expect(screen.queryByRole('dialog')).toBeNull()
    fireEvent.click(first)
    fireEvent.click(pay())

    expect(await within(await screen.findByRole('dialog')).findByText('Alfa MMC')).toBeTruthy()
  })

  it("opens a supplier's debts in a window of their own, in the order they are closed, and goes back", async () => {
    serveSuppliers()
    show()
    fireEvent.doubleClick((await rows(3))[0])

    expect(await screen.findByRole('heading', { name: 'Alfa MMC' })).toBeTruthy()
    const debts = await rows(3)
    expect(debts.map((row) => row.cells[0].textContent)).toEqual([az['payables.debt.opening'], 'MD/2026/7', 'MD/2026/9'])
    expect(text(document.querySelector('.supplier-account .payables-total'))).toContain('2 ödənilməmiş mədaxil')
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${az['form.close']}`) }))
    expect(screen.queryByRole('heading', { name: 'Alfa MMC' })).toBeNull()
    expect(text((await rows(3))[1])).toContain('Şirin Süd')
  })

  it("pays from a supplier's window, and closes it with Esc", async () => {
    serveSuppliers()
    show()
    fireEvent.doubleClick((await rows(3))[0])
    const account = await waitFor(() => {
      const page = document.querySelector<HTMLElement>('.supplier-account')!
      expect(page.querySelector('button.primary')).not.toBeNull()
      return page
    })

    fireEvent.click(account.querySelector('button.primary')!)
    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText('Alfa MMC')).toBeTruthy()
    fireEvent.keyDown(dialog, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    fireEvent.keyDown(account, { key: 'Escape' })

    expect(document.querySelector('.supplier-account')).toBeNull()
  })

  it('offers no payment to a member who may not pay', async () => {
    session.permissions = ['inventory.cost.read']
    serveSuppliers()
    show()
    await rows(3)

    expect(screen.queryByRole('button', { name: new RegExp(az['payables.pay']) })).toBeNull()
  })

  it('tells a VAT payer why there is no list', async () => {
    serveSuppliers({ list: () => refusal('payments.supplier_debts_vat_payer', 409) })
    show()

    expect(await screen.findByText(az['payables.vatPayer'])).toBeTruthy()
    expect(screen.getByText(az['payables.vatPayer.later'])).toBeTruthy()
    expect(document.querySelector('table')).toBeNull()
  })

  it('says in the key bar that Ins pays, draws the names that open as links and puts the total above the search', async () => {
    serveSuppliers()
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <main>
          <InWindows>
            <Payables />
          </InWindows>
        </main>
        <StatusBar />
      </IntlProvider>,
    )
    const [first, , unnamed] = await rows(3)

    const bar = screen.getByRole('list', { name: az['status.shortcuts'] })
    await waitFor(() => expect(bar.textContent).toContain(`Ins${az['status.pay']}`))
    expect(bar.textContent).not.toContain(az['status.create'])
    expect(first.querySelector('.payables-link')?.textContent).toBe('Alfa MMC')
    expect(unnamed.querySelector('.payables-link')).toBeNull()
    const total = document.querySelector('.payables-total')!
    expect(total.compareDocumentPosition(screen.getByLabelText(az['payables.search'])) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })
})
