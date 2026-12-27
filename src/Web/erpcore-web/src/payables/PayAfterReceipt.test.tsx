import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { refusal } from '../expenses/testing'
import az from '../locales/az.json'
import { PayAfterReceipt } from './PayAfterReceipt'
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
      <PayAfterReceipt supplierId="s-1" />
    </IntlProvider>,
  )

describe('paying right after a goods receipt', () => {
  it('says what is owed to the supplier and opens the payment', async () => {
    serveSuppliers()
    show()

    const pay = await screen.findByRole('button', { name: az['payables.pay'] })
    expect(text(document.querySelector('.payables-total'))).toContain('Alfa MMC: borcumuz1 140,00')
    fireEvent.click(pay)

    expect(await within(await screen.findByRole('dialog')).findByText('Alfa MMC')).toBeTruthy()
  })

  it('asks for nothing without the right to see costs', () => {
    session.permissions = ['payments.out']
    const { reads } = serveSuppliers()
    show()

    expect(reads).toEqual([])
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('shows nothing when the company keeps no debts', async () => {
    const { reads } = serveSuppliers({ payable: () => refusal('payments.supplier_debts_vat_payer', 409) })
    show()

    await waitFor(() => expect(reads).toContain('/api/payments/payables/s-1'))
    expect(screen.queryByRole('button')).toBeNull()
    expect(screen.queryByRole('alert')).toBeNull()
  })
})
