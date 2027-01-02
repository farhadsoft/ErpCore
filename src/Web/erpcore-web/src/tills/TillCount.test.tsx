import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, refusal, TODAY, type Sent } from '../expenses/testing'
import az from '../locales/az.json'
import type { TillCountRow } from './api'
import { ownerMoney, TILLS, serveTills, till } from './testing'
import { Tills } from './Tills'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const open = (...permissions: string[]) => {
  session.permissions = ['payments.out', ...permissions]
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <Tills />
    </IntlProvider>,
  )
}

const count = (extra: Partial<TillCountRow> = {}): TillCountRow => ({
  id: 'c-1',
  warehouseId: 'w-1',
  warehouseName: 'Gənclik',
  date: TODAY,
  counted: '1635.00',
  expected: '1637.00',
  difference: '-2.00',
  currency: 'AZN',
  reason: null,
  canGiveReason: true,
  createdAt: `${TODAY}T04:40:00Z`,
  createdBy: 'u-me',
  ...extra,
})

/** The till screens' server, with the counts: the writes go to `answer`, the list reads `listed`. */
function serveCounts(answer: (sent: Sent, attempt: number) => Response, listed: TillCountRow[] = []) {
  const server = serveTills({ answer })
  const others = fetch
  vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit) =>
    (init?.method ?? 'GET') === 'GET' && String(input).startsWith('/api/payments/till-counts')
      ? (server.reads.push(String(input)), Promise.resolve(json({ rows: listed })))
      : others(input, init),
  )
  return server
}

const chooseShop = async () => fireEvent.change(await screen.findByLabelText(az['expense.shop']), { target: { value: 'w-1' } })
const button = (name: string) => screen.getByRole('button', { name })
const plain = (node: Element | null | undefined) => node?.textContent?.replace(/\s/g, ' ')
const money = () => screen.getByRole<HTMLInputElement>('textbox', { name: /^Saydığınız pul/ })
const startCounting = async () => {
  await chooseShop()
  fireEvent.click(button(az['tillCount.title']))
  // The till and the company's day stand on the screen before anything is typed.
  await screen.findByText('Gənclik · 25.12.2026')
}
const compare = (typed: string) => {
  fireEvent.change(money(), { target: { value: typed } })
  fireEvent.click(button(az['tillCount.compare']))
}

describe('counting the drawer', () => {
  it('is offered for one till only, and to who may record money', async () => {
    serveTills()
    open('payments.write')
    await screen.findByLabelText(az['expense.shop'])
    expect(screen.queryByRole('button', { name: az['tillCount.title'] })).toBeNull()
    await chooseShop()
    expect(button(az['tillCount.title'])).toBeTruthy()

    cleanup()
    serveTills()
    open()
    await chooseShop()
    expect(screen.queryByRole('button', { name: az['tillCount.title'] })).toBeNull()
  })

  it('is not offered for the cash of no shop while shops are in use', async () => {
    serveTills({ tills: () => ({ ...TILLS, rows: [...TILLS.rows, till(null, null)] }) })
    open('payments.write')
    fireEvent.change(await screen.findByLabelText(az['expense.shop']), { target: { value: 'none' } })

    expect(screen.queryByRole('button', { name: az['tillCount.title'] })).toBeNull()
  })

  it('is not offered for a closed shop, and is for a company without warehouses', async () => {
    serveTills({ tills: () => ({ ...TILLS, rows: [till('w-1', 'Gənclik', { active: false }), ...TILLS.rows.slice(1)] }) })
    open('payments.write')
    await chooseShop()
    expect(screen.queryByRole('button', { name: az['tillCount.title'] })).toBeNull()

    cleanup()
    serveTills({ warehouses: [], tills: () => ({ ...TILLS, rows: [till(null, null)] }) })
    open('payments.write')
    expect(await screen.findByRole('button', { name: az['tillCount.title'] })).toBeTruthy()
  })

  it("asks for the counted sum first and shows the program's figure only after comparing, then takes the reason", async () => {
    const { sent, reads } = serveCounts(
      (write) => json(count(write.path.endsWith('/reason') ? { reason: 'qəpik qalığı', canGiveReason: false } : {}), 201),
      [count({ reason: 'qəpik qalığı' }), count({ id: 'c-0', counted: '1120.00', difference: '0.00', createdBy: 'u-other' })],
    )
    open('payments.write')
    await startCounting()

    // Before comparing: no figure of the program and no difference on the screen.
    expect(screen.queryByText(az['tillCount.expected'])).toBeNull()
    expect(document.body.textContent).not.toContain('1 637')
    expect(reads.some((read) => read.startsWith('/api/payments/till-counts'))).toBe(false)

    compare('1635')
    await screen.findByText(az['tillCount.expected'])
    expect(plain(screen.getByText(az['tillCount.short']).parentElement)).toContain('2,00')
    expect(sent).toEqual([
      { method: 'POST', path: '/api/payments/till-counts', body: { warehouseId: 'w-1', counted: '1635' }, key: expect.any(String) },
    ])
    // The sum typed no longer changes.
    expect(screen.queryByRole('textbox', { name: /^Saydığınız pul/ })).toBeNull()

    fireEvent.click(button(az['tillCount.saveReason']))
    expect(plain(screen.getByRole('alert'))).toContain('Gənclik')
    expect(sent).toHaveLength(1)

    fireEvent.change(screen.getByLabelText(az['tillCount.reason']), { target: { value: ' qəpik qalığı ' } })
    fireEvent.click(button(az['tillCount.saveReason']))

    await screen.findByText(az['tillCount.done'])
    expect(sent[1]).toMatchObject({ path: '/api/payments/till-counts/c-1/reason', body: { reason: 'qəpik qalığı' } })
    const rows = await screen.findByRole('list', { name: az['tillCount.list'] })
    const [first, second] = within(rows).getAllByRole('listitem')
    expect(plain(first)).toContain('1 635,00')
    expect(plain(first)).toContain(az['journal.recordedByYou'])
    expect(plain(first)).toContain('qəpik qalığı')
    expect(plain(second)).toContain(az['tillCount.matched'])
    expect(reads).toContain('/api/payments/till-counts?warehouseId=w-1')

    fireEvent.click(button(az['tillCount.again']))
    expect(money().value).toBe('')
  })

  it('has nothing to ask where the count agrees, and says a row has no reason', async () => {
    serveCounts(
      () => json(count({ counted: '1637.00', difference: '0.00', canGiveReason: false }), 201),
      [count({ canGiveReason: false })],
    )
    open('payments.write')
    await startCounting()
    compare('1637')

    await screen.findByText(az['tillCount.matched'])
    expect(screen.queryByLabelText(az['tillCount.reason'])).toBeNull()
    fireEvent.click(button(az['tillCount.list']))

    expect(await screen.findByText(az['tillCount.noReason'])).toBeTruthy()
    fireEvent.click(button(az['tillCount.backToTills']))
    await screen.findByLabelText(az['expense.shop'])
  })

  it('names the till in what is wrong with the typed sum, and sends nothing', async () => {
    const { sent } = serveCounts(() => json(count(), 201))
    open('payments.write')
    await startCounting()

    fireEvent.click(button(az['tillCount.compare']))
    expect(plain(screen.getByRole('alert'))).toContain('Gənclik kassasında saydığınız pulu yazın')

    for (const wrong of ['-5', '12,3456', 'abc']) {
      compare(wrong)
      expect(plain(screen.getByRole('alert'))).toContain('vergüldən sonra ən çoxu iki rəqəm')
    }
    // Decision 217: one mark and three digits could be a thousand, and the box says so itself.
    compare('12,345')
    expect(screen.getByRole('alert').textContent).toBe(
      az['record.amountMarkWhole'].replace('{typed}', '12,345').replace('{whole}', '12345'),
    )
    expect(sent).toEqual([])
  })

  it('names the till and the day in a refusal, and keeps the typed sum', async () => {
    serveCounts(() => refusal('payments.count_till_closed'))
    open('payments.write')
    await startCounting()
    compare('10')

    await waitFor(() => expect(plain(screen.getByRole('alert'))).toContain(az['refusal.payments.count_till_closed']))
    expect(plain(screen.getByRole('alert'))).toContain('Gənclik · 25.12.2026')
    expect(money().value).toBe('10')
  })

  it('sends the same key again after an answer that was lost, so the count is not saved twice', async () => {
    const { sent } = serveCounts((_, attempt) => (attempt === 1 ? json({}, 502) : json(count(), 201)))
    open('payments.write')
    await startCounting()
    compare('1635')
    await waitFor(() => expect(screen.getByRole('alert')).toBeTruthy())
    fireEvent.click(button(az['tillCount.compare']))

    await screen.findByText(az['tillCount.expected'])
    expect(sent).toHaveLength(2)
    expect(sent[1].key).toBe(sent[0].key)
  })
})

/* Decision 222 (ERPCO-1035): what is counted above a till the program has below zero is not a surplus. */
describe('counting a till the program has below zero', () => {
  const below = (extra: Partial<TillCountRow> = {}) => count({ counted: '0.00', expected: '-255.00', difference: '255.00', ...extra })
  const result = () => plain(screen.getByText(az['tillCount.unrecorded']).parentElement)

  it("calls it money not recorded and records the owner's money from there", async () => {
    const { sent } = serveCounts((write) =>
      write.path.endsWith('/owner-money') ? json(ownerMoney('1', { amount: '255.00' }), 201) : json(below(), 201),
    )
    open('payments.write')
    await startCounting()
    compare('0')

    await screen.findByText(az['tillCount.unrecorded'])
    expect(result()).toContain('255,00')
    expect(screen.queryByText(az['tillCount.over'])).toBeNull()
    expect(screen.getByText(az['tillCount.belowZero'])).toBeTruthy()
    fireEvent.click(button(az['supplierPayments.pay.ask.owner']))

    const owner = await screen.findByRole('dialog', { name: az['ownerMoney.title'] })
    expect(within(owner).getByLabelText<HTMLInputElement>(az['ownerMoney.in']).checked).toBe(true)
    await waitFor(() => expect(within(owner).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(TODAY))
    expect(within(owner).getByLabelText<HTMLInputElement>(az['payment.amount']).value).toBe('')
    fireEvent.click(within(owner).getByRole('button', { name: /^Yazılmamış: 255,00/ }))
    const returned = new Promise((resolve) => window.addEventListener('popstate', resolve, { once: true }))
    fireEvent.submit(owner.querySelector('form')!)

    await screen.findByText(/^Sahibkarın pulu qeydə alındı: 255,00/, { exact: false })
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(sent[1]).toMatchObject({ path: '/api/payments/owner-money', body: { direction: 'in', amount: '255.00' } })
    // The count's own form was not sent with it: the reason is still to be written.
    expect(sent).toHaveLength(2)
    expect(screen.queryByRole('button', { name: az['supplierPayments.pay.ask.owner'] })).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText(az['tillCount.reason'])))
    // The window gave its history entry back: one Back now leaves the count.
    await returned
    window.history.back()
    await waitFor(() => expect(screen.queryByText('Gənclik · 25.12.2026')).toBeNull())
  })

  it('keeps the count when the phone Back closed the window before its save was answered', async () => {
    let answer = () => {}
    const late = new Promise<Response>((resolve) => (answer = () => resolve(json(ownerMoney('1', { amount: '255.00' }), 201))))
    const { sent } = serveCounts((write) =>
      // The stub's fetch is async, so a promise here is the answer that has not come yet.
      write.path.endsWith('/owner-money') ? (late as unknown as Response) : json(below(), 201),
    )
    open('payments.write')
    await startCounting()
    compare('0')
    await screen.findByText(az['tillCount.unrecorded'])
    fireEvent.click(button(az['supplierPayments.pay.ask.owner']))
    const owner = await screen.findByRole('dialog', { name: az['ownerMoney.title'] })
    await waitFor(() => expect(within(owner).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(TODAY))
    fireEvent.click(within(owner).getByRole('button', { name: /^Yazılmamış: 255,00/ }))
    fireEvent.submit(owner.querySelector('form')!)
    await waitFor(() => expect(sent).toHaveLength(2))
    window.history.back()
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())

    const stepped = vi.spyOn(window.history, 'back')
    answer()
    await screen.findByText(/^Sahibkarın pulu qeydə alındı: 255,00/, { exact: false })
    expect(stepped).not.toHaveBeenCalled()
    stepped.mockRestore()
    expect(screen.getByText('Gənclik · 25.12.2026')).toBeTruthy()
  })

  it("closes only the owner's window on the phone's Back, and the count on the next one", async () => {
    serveCounts(() => json(below(), 201))
    open('payments.write')
    await startCounting()
    compare('0')
    await screen.findByText(az['tillCount.unrecorded'])
    fireEvent.click(button(az['supplierPayments.pay.ask.owner']))
    await screen.findByRole('dialog', { name: az['ownerMoney.title'] })

    window.history.back()
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(screen.getByText('Gənclik · 25.12.2026')).toBeTruthy()
    expect(screen.getByLabelText(az['tillCount.reason'])).toBeTruthy()

    window.history.back()
    await waitFor(() => expect(screen.queryByText('Gənclik · 25.12.2026')).toBeNull())
  })

  it('tells a member without the right to say so to the manager, and offers no button', async () => {
    serveCounts(() => json(below(), 201))
    session.permissions = ['payments.write']
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <Tills />
      </IntlProvider>,
    )
    await startCounting()
    compare('0')

    await screen.findByText(az['tillCount.unrecorded'])
    expect(screen.getByText(`${az['tillCount.belowZero']} ${az['tillCount.belowZero.tell']}`)).toBeTruthy()
    expect(screen.queryByRole('button', { name: az['supplierPayments.pay.ask.owner'] })).toBeNull()
  })

  it('uses the same words for such a row in the list of counts', async () => {
    // The list is reached from a count that agrees; the earlier one stands in it.
    serveCounts(() => json(count({ counted: '1637.00', difference: '0.00', canGiveReason: false }), 201), [below({ canGiveReason: false })])
    open('payments.write')
    await startCounting()
    compare('1637')
    await screen.findByText(az['tillCount.matched'])
    fireEvent.click(button(az['tillCount.list']))

    const rows = await screen.findByRole('list', { name: az['tillCount.list'] })
    expect(plain(within(rows).getByRole('listitem'))).toContain(`${az['tillCount.unrecorded']} 255,00`)
  })
})
