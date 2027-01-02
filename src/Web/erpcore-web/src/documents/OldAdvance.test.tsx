import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import type { OpeningAdvance } from '../tills/api'
import { advance } from '../tills/testing'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, stubApi, wrap } from './testing'

/* A posted invoice paid from its customer's advance of the old program (decision 227, ERPCO-1076). */

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[], limited: false }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-1', tenantId: 't-a', permissions: session.permissions, restrictLocations: session.limited, warehouseIds: ['w-1'] },
  }),
}))

beforeEach(() => {
  resetUnsavedChanges()
  session.permissions = ['sales.read', 'payments.read', 'payments.reverse']
  session.limited = false
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const USES = '/api/payments/opening-advances/a-1/uses'
const USE = { id: 'u-1', invoiceId: 'i-1', invoiceNumber: 'INV/2026/000001', date: '2026-12-06', amount: '15.00' }
const plain = (element: Element) => element.textContent!.replace(/\s/g, ' ')

function open({
  outstanding = () => '23.60',
  advances = () => [advance('a-1', { left: '15.00' })],
  answers = {},
}: {
  outstanding?: () => string
  advances?: () => OpeningAdvance[]
  answers?: Parameters<typeof stubApi>[0]
} = {}) {
  const server = stubApi({
    'GET /api/sales/invoices/i-1': () => json(200, posted()),
    'GET /api/payments/receivables/i-1': () =>
      json(200, { invoiceId: 'i-1', currency: 'AZN', gross: '23.60', credited: '0.00', paid: '0.00', outstanding: outstanding() }),
    'GET /api/payments/opening-advances': () => json(200, { rows: advances() }),
    ...answers,
  })
  wrap(<InvoiceForm id="i-1" onClose={() => {}} />)
  return server
}

const offer = () => screen.findByRole('button', { name: az['oldAdvance.use'] })
async function openWindow() {
  fireEvent.click(await offer())
  const window_ = await screen.findByRole('dialog', { name: az['oldAdvance.use'] })
  const amount = within(window_).getByLabelText(az['payment.amount']) as HTMLInputElement
  await waitFor(() => expect(amount.value).not.toBe(''))
  return { window_, amount, submit: () => fireEvent.submit(window_.querySelector('form')!) }
}
/** The invoice is settled before the absence of a band is judged. */
const settled = (server: ReturnType<typeof stubApi>) =>
  waitFor(() => expect(server.sent('GET', '/api/payments/receivables/i-1').length).toBeGreaterThan(0))

describe('paying an invoice from an old advance', () => {
  it('says what is left, offers the smaller of the two sums, and reads the invoice again once paid', async () => {
    let paid = false
    const server = open({
      outstanding: () => (paid ? '8.60' : '23.60'),
      advances: () => [advance('a-1', paid ? { left: '0.00', uses: [USE] } : { left: '15.00' })],
      answers: {
        [`POST ${USES}`]: () => {
          paid = true
          return json(201, { id: 'u-1' })
        },
      },
    })
    expect(plain((await offer()).closest('.state-banner')!)).toContain('15,00 ₼')
    expect(server.sent('GET', '/api/payments/opening-advances')[0].query.get('customerId')).toBe('c-1')

    const { window_, amount, submit } = await openWindow()
    expect(amount.value).toBe('15,00')
    expect(plain(window_)).toContain('Sahil Market')
    expect(plain(window_)).toContain('INV/2026/000001')
    submit()

    await screen.findByText(az['oldAdvance.saved'])
    const [sent] = server.sent('POST', USES)
    expect(sent.body).toEqual({ invoiceId: 'i-1', amount: '15.00' })
    expect(sent.key).toBeTruthy()
    expect(plain((await screen.findByRole('button', { name: az['order.money.takeBack'] })).closest('.state-banner')!)).toContain(
      'Köhnə avansdan ödənilib (AV-17): 15,00 ₼ · 06.12.2026',
    )
    expect(screen.queryByRole('button', { name: az['oldAdvance.use'] })).toBeNull()
  })

  it('offers no more than the invoice owes, and follows the advance chosen', async () => {
    const server = open({
      advances: () => [advance('a-1', { left: '100.00' }), advance('a-2', { number: 'AV-18', left: '4.00' })],
      answers: { 'POST /api/payments/opening-advances/a-2/uses': () => json(201, { id: 'u-1' }) },
    })
    const { window_, amount, submit } = await openWindow()
    expect(amount.value).toBe('23,60')
    fireEvent.change(within(window_).getByLabelText(az['oldAdvance.which']), { target: { value: 'a-2' } })
    expect(amount.value).toBe('4,00')
    submit()
    await screen.findByText(az['oldAdvance.saved'])
    expect(server.sent('POST', '/api/payments/opening-advances/a-2/uses')[0].body).toEqual({ invoiceId: 'i-1', amount: '4.00' })
  })

  it('says why it was refused, keeps what was typed and shows the figures as they are now', async () => {
    let left = '15.00'
    open({
      advances: () => [advance('a-1', { left })],
      answers: {
        [`POST ${USES}`]: () => {
          left = '10.00'
          return json(409, {
            title: 'x',
            code: 'payments.opening_advance_exceeds_left',
            advance: 'AV-17',
            customer: 'Sahil Market',
            invoice: 'INV/2026/000001',
            aboveInvoice: false,
          })
        },
      },
    })
    const { window_, amount, submit } = await openWindow()
    fireEvent.change(amount, { target: { value: '12' } })
    submit()

    const alert = await within(window_).findByRole('alert')
    for (const fact of ['AV-17', 'Sahil Market', 'INV/2026/000001']) expect(alert.textContent).toContain(fact)
    await waitFor(() => expect(plain(window_)).toContain('10,00 ₼'))
    expect(amount.value).toBe('12,00')
  })

  it('repeats a lost request with the same key', async () => {
    let tries = 0
    const server = open({
      answers: {
        [`POST ${USES}`]: () => {
          if (tries++ === 0) throw new TypeError('network')
          return json(201, { id: 'u-1' })
        },
      },
    })
    const { window_, submit } = await openWindow()
    submit()
    expect((await within(window_).findByRole('alert')).textContent).toContain(az['lost.unknown'])
    await waitFor(() => expect((within(window_).getByRole('button', { name: az['form.action.save'] }) as HTMLButtonElement).disabled).toBe(false))
    submit()
    await screen.findByText(az['oldAdvance.saved'])
    const [first, second] = server.sent('POST', USES)
    expect(second.key).toBe(first.key)
  })

  it('repeats a lost request to the same advance when it was recorded and nothing is left of it', async () => {
    let tries = 0
    const server = open({
      outstanding: () => (tries ? '8.60' : '23.60'),
      advances: () => [advance('a-1', { left: tries ? '0.00' : '15.00' }), advance('a-2', { number: 'AV-18', left: '50.00' })],
      answers: {
        [`POST ${USES}`]: () => {
          if (tries++ === 0) throw new TypeError('network')
          return json(201, { id: 'u-1' })
        },
        'POST /api/payments/opening-advances/a-2/uses': () => json(201, { id: 'u-2' }),
      },
    })
    const { window_, amount, submit } = await openWindow()
    submit()
    // The figures were read again: the use is in them.
    await waitFor(() => expect(plain(window_)).toContain('8,60 ₼'))
    await waitFor(() => expect((within(window_).getByRole('button', { name: az['form.action.save'] }) as HTMLButtonElement).disabled).toBe(false))
    expect((within(window_).getByLabelText(az['oldAdvance.which']) as HTMLSelectElement).value).toBe('a-1')
    expect(amount.value).toBe('15,00')
    submit()
    await screen.findByText(az['oldAdvance.saved'])
    const [first, second] = server.sent('POST', USES)
    expect(second.key).toBe(first.key)
    expect(second.body).toEqual(first.body)
    expect(server.sent('POST', '/api/payments/opening-advances/a-2/uses')).toHaveLength(0)
  })

  it('sends nothing without an amount', async () => {
    const server = open()
    const { window_, amount, submit } = await openWindow()
    fireEvent.change(amount, { target: { value: '' } })
    submit()
    expect((await within(window_).findByRole('alert')).textContent).toContain(az['payment.incomplete.amount'])
    expect(server.sent('POST', USES)).toHaveLength(0)
  })
})

describe('taking the money back', () => {
  it('asks for a reason and reads the invoice again', async () => {
    let taken = false
    const server = open({
      outstanding: () => (taken ? '23.60' : '8.60'),
      advances: () => [advance('a-1', taken ? { left: '15.00' } : { left: '0.00', uses: [USE] })],
      answers: {
        'POST /api/payments/advance-applications/u-1/reverse': () => {
          taken = true
          return json(201, { id: 'u-2' })
        },
      },
    })
    fireEvent.click(await screen.findByRole('button', { name: az['order.money.takeBack'] }))
    expect(screen.getByText(az['oldAdvance.takeBack.note'])).toBeTruthy()
    const reason = screen.getByLabelText(az['journal.reverse.reason'])
    fireEvent.change(reason, { target: { value: 'səhv' } })
    fireEvent.submit(reason.closest('form')!)

    await screen.findByText(az['order.money.takeBack.done'])
    expect(server.sent('POST', '/api/payments/advance-applications/u-1/reverse')[0].body).toEqual({ reason: 'səhv' })
    expect(await offer()).toBeTruthy()
    expect(screen.queryByRole('button', { name: az['order.money.takeBack'] })).toBeNull()
  })

  it('shows no use of another invoice', async () => {
    const server = open({ advances: () => [advance('a-1', { left: '15.00', uses: [{ ...USE, invoiceId: 'i-2' }] })] })
    await offer()
    await settled(server)
    expect(screen.queryByRole('button', { name: az['order.money.takeBack'] })).toBeNull()
  })
})

describe('who is told of it', () => {
  it('tells a member without the right what is left, with no button', async () => {
    session.permissions = ['sales.read', 'payments.read']
    open({ advances: () => [advance('a-1', { left: '15.00' }), advance('a-2', { left: '0.00', uses: [USE] })] })
    await waitFor(() => expect(document.querySelectorAll('.state-banner.refund-band')).toHaveLength(2))
    expect(screen.queryByRole('button', { name: az['oldAdvance.use'] })).toBeNull()
    expect(screen.queryByRole('button', { name: az['order.money.takeBack'] })).toBeNull()
  })

  it('asks nothing for a member limited to some shops', async () => {
    session.limited = true
    const server = open()
    await settled(server)
    expect(server.sent('GET', '/api/payments/opening-advances')).toHaveLength(0)
  })

  it.each([
    ['the invoice owes nothing', { outstanding: () => '0.00' }],
    ['nothing is left', { advances: () => [advance('a-1', { left: '0.00' })] }],
    ['the advance is not in the books yet', { advances: () => [advance('a-1', { books: 'pending' as const })] }],
  ])('offers nothing when %s', async (_, given) => {
    const server = open(given)
    await settled(server)
    await waitFor(() => expect(server.sent('GET', '/api/payments/opening-advances').length).toBeGreaterThan(0))
    await new Promise((done) => setTimeout(done, 50))
    expect(document.querySelector('.state-banner.refund-band')).toBeNull()
  })
})
