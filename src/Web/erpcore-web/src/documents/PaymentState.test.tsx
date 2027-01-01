import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, stored, stubApi, wrap } from './testing'

const session = { permissions: ['*'] as string[] }
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: session.permissions } }),
}))

const READ = 'GET /api/payments/receivables/i-1'

const owes = (paid: string, outstanding: string, credited = '0.00') => () =>
  json(200, { invoiceId: 'i-1', gross: '236.00', credited, paid, outstanding, currency: 'AZN' })

function open(answers: Parameters<typeof stubApi>[0], invoice = posted()) {
  const api = stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, invoice), ...answers })
  const view = wrap(<InvoiceForm id="i-1" onClose={() => {}} />)
  return { api, view }
}

/**
 * The line under the totals. The phone's copy under the status must say the same, unless the refund band is there: it says
 * the amount and carries the button, so the phone shows it alone (GH #95).
 */
async function line(container: HTMLElement) {
  await waitFor(() => expect(container.querySelector('dd.paid-line')).not.toBeNull(), { timeout: 5000 })
  const foot = container.querySelector('dd.paid-line')!.textContent!.replace(/\s/g, ' ')
  const band = container.querySelector('.refund-band span')
  if (band) {
    expect(container.querySelector('p.paid-line-top')).toBeNull()
    expect(band.textContent!.replace(/\s/g, ' ')).toBe(foot)
  } else {
    expect(container.querySelector('p.paid-line-top')!.textContent!.replace(/\s/g, ' ')).toBe(foot)
  }
  return foot
}

beforeEach(() => {
  session.permissions = ['*']
})

afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  vi.unstubAllGlobals()
})

describe('taking the money of a posted sale (ERPCO-1023)', () => {
  const take = () => screen.queryByRole('button', { name: 'Ödəniş al' })

  it('has the yellow button on the sale while something is owed, and it opens the payment window', async () => {
    const { view } = open({ [READ]: owes('100.00', '136.00') })
    await line(view.container)
    expect(take()!.className).toContain('primary')

    fireEvent.click(take()!)

    expect(await screen.findByRole('dialog', { name: 'Ödəniş qəbzi' })).toBeTruthy()
  })

  it.each([
    ['nothing is owed', ['*'], owes('236.00', '0.00')],
    ['the member may not record payments', ['sales.write', 'payments.read'], owes('0.00', '236.00')],
  ])('has no such button when %s', async (_name, permissions, answer) => {
    session.permissions = permissions
    const { view } = open({ [READ]: answer })
    await line(view.container)
    expect(take()).toBeNull()
  })
})

describe('payment state of a posted invoice', () => {
  it.each([
    ['nothing paid', owes('0.00', '236.00'), ['Ödənilməyib', 'ödənilməli qalıq 236,00'], ['Qismən', 'kredit']],
    ['part paid', owes('100.00', '136.00'), ['Qismən ödənilib', 'ödənilməli qalıq 136,00'], ['kredit']],
    ['paid', owes('236.00', '0.00'), ['Tam ödənilib'], ['qalıq', 'kredit']],
    ['part paid after a credit note', owes('100.00', '77.00', '59.00'), ['Qismən ödənilib', '77,00', 'kredit qaiməsi', '59,00'], []],
    ['credited in full', owes('0.00', '0.00', '236.00'), ['Ödəniş tələb olunmur', '236,00'], ['Tam ödənilib']],
    ['owed back to the buyer', owes('236.00', '-59.00', '59.00'), ['Alıcıya qaytarılmalı: 59,00'], ['qalıq', '-59', '−59', 'kredit']],
  ])('%s', async (_name, answer, says, silent) => {
    const { view } = open({ [READ]: answer })
    const text = await line(view.container)
    for (const part of says) expect(text).toContain(part)
    for (const part of silent) expect(text).not.toContain(part)
  })

  it('shows the new balance after a payment', async () => {
    let paid = false
    const { view } = open({
      [READ]: () => (paid ? owes('100.00', '136.00')() : owes('0.00', '236.00')()),
      'POST /api/payments/payments': () => {
        paid = true
        return json(201, {})
      },
    })
    expect(await line(view.container)).toContain('236,00')

    fireEvent.click(screen.getByRole('button', { name: /Əsasında yarat/ }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Ödəniş qəbzi' }))
    const dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(dialog.querySelector('.dialog-summary')).not.toBeNull())
    // The payment's date is the company's today, which arrives after the window; sent before it, nothing is recorded.
    await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    fireEvent.submit(dialog.querySelector('form')!)

    await waitFor(() => expect(view.container.querySelector('dd.paid-line')?.textContent).toContain('Qismən ödənilib'))
    expect(await line(view.container)).toContain('136,00')
  })

  it('reads the balance again when the payment window is closed without an answer', async () => {
    let calls = 0
    const { view } = open({ [READ]: () => (++calls === 1 ? owes('0.00', '236.00')() : owes('100.00', '136.00')()) })
    expect(await line(view.container)).toContain('236,00')

    fireEvent.click(screen.getByRole('button', { name: /Əsasında yarat/ }))
    fireEvent.click(screen.getByRole('menuitem', { name: 'Ödəniş qəbzi' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(dialog.querySelector('button.journal-button[type="button"]')!)

    await waitFor(() => expect(view.container.querySelector('dd.paid-line')?.textContent).toContain('Qismən ödənilib'))
  })

  it.each([
    ['an empty list', []],
    ['nothing', null],
    ['no paid amount', { invoiceId: 'i-1', outstanding: '236.00', credited: '0.00', currency: 'AZN' }],
    ['a number for an amount', { invoiceId: 'i-1', outstanding: 236, paid: '0.00', credited: '0.00', currency: 'AZN' }],
    ['no currency', { invoiceId: 'i-1', outstanding: '236.00', paid: '0.00', credited: '0.00' }],
  ])('treats an answer with %s as a failed read and keeps the invoice on screen', async (_, body) => {
    const { view } = open({ [READ]: () => json(200, body) })
    expect(await line(view.container)).toContain('Ödəniş vəziyyəti oxunmadı.')
    expect(screen.getAllByRole('button', { name: 'Yenidən cəhd et' }).length).toBeGreaterThan(0)
    expect(view.container.querySelector('.document-totals')).not.toBeNull()
  })

  it('says when the state could not be read, and reads it again on request', async () => {
    let calls = 0
    const { view } = open({ [READ]: () => (++calls === 1 ? json(500, { title: 'down' }) : owes('236.00', '0.00')()) })
    expect(await line(view.container)).toContain('Ödəniş vəziyyəti oxunmadı.')

    fireEvent.click(view.container.querySelector<HTMLButtonElement>('dd.paid-line button')!)

    await waitFor(() => expect(view.container.querySelector('dd.paid-line')?.textContent).toContain('Tam ödənilib'))
  })

  it('shows no line when the server refuses the read', async () => {
    const { api, view } = open({ [READ]: () => json(403, { title: 'no' }) })
    await waitFor(() => expect(api.sent('GET', '/api/payments/receivables/i-1')).toHaveLength(1))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(view.container.querySelector('.paid-line')).toBeNull()
  })

  it.each([
    ['a member without payments.read', ['sales.read'], posted()],
    ['a draft', ['*'], stored()],
    ['a credit note', ['*'], posted({ kind: 'credit_note' })],
  ])('asks nothing and shows nothing for %s', async (_name, permissions, invoice) => {
    session.permissions = permissions
    const { api, view } = open({ [READ]: owes('0.00', '236.00') }, invoice)
    await waitFor(() => expect(view.container.querySelector('.document-totals')).not.toBeNull())
    expect(api.sent('GET', '/api/payments/receivables/i-1')).toHaveLength(0)
    expect(view.container.querySelector('.paid-line')).toBeNull()
  })
})
