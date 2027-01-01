import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { LocaleProvider } from '../i18n/LocaleProvider'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { HomePage } from '../pages/HomePage'

/* "Today" above Home's section cards (ERPCO-809): what each shop sold and took, read on its own. */

const RIGHTS = ['reporting.sales', 'payments.read', 'sales.read']
const session = vi.hoisted(() => ({ permissions: [] as string[], restrictLocations: false }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', ...session } }),
}))

const DAY = '/api/reporting/dashboard/day'
const today = {
  today: '2026-12-28',
  currency: 'AZN',
  day: {
    sales: '1180.50',
    money: '906.62',
    shops: [
      { warehouseId: 'w1', name: 'Gənclik', sales: '1200.50', money: '706.62' },
      { warehouseId: null, name: null, sales: '-20.00', money: '200.00' },
    ],
  },
}

let answers: (() => Response | Promise<Response>)[] = []
let asked: string[] = []
let payer = true
let tills: (() => Response)[] = []
const TILLS = '/api/payments/tills'
const shop = (warehouseId: string | null, name: string | null, balance: string, extra: object = {}) => ({
  warehouseId,
  name,
  active: true,
  startDate: '2026-12-01',
  balance,
  hasMoney: balance !== '0.00',
  ...extra,
})
const tillList = (rows: unknown[], total: string | null) => ({ rows, total, bookBalance: total, currency: 'AZN' })
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status })

beforeEach(() => {
  session.permissions = RIGHTS
  session.restrictLocations = false
  answers = [() => json(today)]
  asked = []
  payer = true
  tills = [
    () =>
      json(
        tillList(
          [shop('w1', 'Gənclik', '1450.00'), shop('w2', 'Nərimanov', '-12.50'), shop('w3', 'Köhnə', '0.00', { active: false })],
          '1437.50',
        ),
      ),
  ]
  vi.stubGlobal('fetch', async (input: RequestInfo | URL) => {
    const path = String(input)
    asked.push(path)
    if (path === DAY) return (answers.length > 1 ? answers.shift()! : answers[0])()
    if (path === TILLS) return (tills.length > 1 ? tills.shift()! : tills[0])()
    if (path.startsWith('/api/sales/vat-status')) return json({ today: '2026-12-28', isVatPayer: payer })
    return json({}, 404)
  })
})

afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

function renderHome(onOpen = vi.fn()) {
  render(
    <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }}>
      <HomePage userId="u-1" tenantId="t-a" onOpen={onOpen} />
    </LocaleProvider>,
  )
  return onOpen
}

const card = () => screen.getByRole('region', { name: 'Bu gün' })
const table = () => within(card()).findByRole('table')
const sections = () => screen.getAllByRole('article').length

describe('today by shop on Home (ERPCO-809)', () => {
  it('shows what each shop sold and took, and what is counted', async () => {
    renderHome()

    const rows = within(await table()).getAllByRole('row')
    expect(rows.map((row) => Array.from(row.children, (cell) => cell.textContent?.replace(/\s/g, ' ')))).toEqual([
      ['Mağaza', 'Satış', 'Daxil olan pul'],
      ['Gənclik', '1 200,50 ₼', '706,62 ₼'],
      ['Mağazasız', '−20,00 ₼', '200,00 ₼'],
      ['Cəmi', '1 180,50 ₼', '906,62 ₼'],
    ])
    expect(card().textContent).toContain('ƏDV ilə. Daxil olan pul: nağd, kart və bank, qaytarılan pul çıxılıb.')
  })

  it('does not speak of VAT to a company that pays none', async () => {
    payer = false
    renderHome()

    await table()
    await waitFor(() => expect(card().textContent).not.toContain('ƏDV'))
  })

  it("opens a shop's day total by its name, and the day total of all by the link", async () => {
    const onOpen = renderHome()

    fireEvent.click(within(await table()).getByRole('button', { name: 'Gənclik' }))
    expect(onOpen).toHaveBeenLastCalledWith('sales', 'sales.receipts', 'w1')
    fireEvent.click(within(card()).getByRole('button', { name: 'Günün yekunu' }))
    expect(onOpen).toHaveBeenLastCalledWith('sales', 'sales.dayTotal')
    expect(within(await table()).getAllByRole('button')).toHaveLength(1)
  })

  it('leaves the rest of the page where it is while the figures are on their way', () => {
    answers = [() => new Promise<Response>(() => {})]
    renderHome()

    expect(within(card()).getByRole('status').textContent).toBe('Göstəricilər hesablanır…')
    expect(sections()).toBeGreaterThan(0)
  })

  it('says that nothing is sold yet', async () => {
    answers = [() => json({ ...today, day: { sales: '0', money: '0', shops: [] } })]
    renderHome()

    expect(await within(card()).findByText('Bu gün hələ satış yoxdur.')).toBeTruthy()
    expect(within(card()).queryByRole('table')).toBeNull()
  })

  it('says that the figures were not read, keeps the page, and reads again when asked', async () => {
    answers = [() => json({ title: 'broken' }, 500), () => json(today)]
    renderHome()

    expect((await within(card()).findByRole('alert')).textContent).toContain('Bu günün rəqəmləri oxunmadı.')
    expect(sections()).toBeGreaterThan(0)
    fireEvent.click(within(card()).getByRole('button', { name: 'Yenidən cəhd et' }))

    expect(await table()).toBeTruthy()
    expect(within(card()).queryByRole('alert')).toBeNull()
  })

  it('goes away when the server refuses the member', async () => {
    answers = [() => json({ title: 'no' }, 403)]
    renderHome()

    await waitFor(() => expect(screen.queryByRole('region', { name: 'Bu gün' })).toBeNull())
    expect(sections()).toBeGreaterThan(0)
  })

  it.each([
    ['without the right to the sales reports', ['payments.read', 'sales.read'], false],
    ['without the right to the money', ['reporting.sales', 'sales.read'], false],
    ['limited to a shop', RIGHTS, true],
  ])('is not there for a member %s, and nothing is asked', async (_, permissions, limited) => {
    session.permissions = permissions
    session.restrictLocations = limited
    renderHome()

    await waitFor(() => expect(asked.length).toBeGreaterThan(0))
    expect(screen.queryByRole('region', { name: 'Bu gün' })).toBeNull()
    expect(asked).not.toContain(DAY)
  })
})

describe('what should be in the till on Home (ERPCO-1039)', () => {
  const rowsOf = (table: HTMLElement) =>
    within(table)
      .getAllByRole('row')
      .map((row) => Array.from(row.children, (cell) => cell.textContent?.replace(/\s/g, ' ')))
  const tillTable = async () => (await within(card()).findByRole('columnheader', { name: az['home.today.till'] })).closest('table')!

  beforeEach(() => {
    session.permissions = [...RIGHTS, 'payments.out']
  })

  it('shows each till and their total, with a shop below zero, and opens the tills', async () => {
    const onOpen = renderHome()

    const table = await tillTable()
    expect(rowsOf(table)).toEqual([
      [az['home.today.till'], az['dayTotal.inTills']],
      ['Gənclik', '1 450,00 ₼'],
      ['Nərimanov', '−12,50 ₼'],
      ['Cəmi', '1 437,50 ₼'],
    ])
    fireEvent.click(within(table).getByRole('button', { name: 'Gənclik' }))
    expect(onOpen).toHaveBeenLastCalledWith('cash', 'cash.tills')
  })

  it('is there on a day with no sales, one till without a total of its own', async () => {
    answers = [() => json({ ...today, day: { sales: '0', money: '0', shops: [] } })]
    tills = [() => json(tillList([shop('w1', 'Gənclik', '90.00')], '90.00'))]
    renderHome()

    expect(rowsOf(await tillTable())).toEqual([
      [az['home.today.till'], az['dayTotal.inTills']],
      ['Gənclik', '90,00 ₼'],
    ])
    expect(within(card()).getByText('Bu gün hələ satış yoxdur.')).toBeTruthy()
  })

  it('is not asked for a member who may not see the tills', async () => {
    session.permissions = RIGHTS
    renderHome()

    await table()
    expect(within(card()).queryByRole('columnheader', { name: az['home.today.till'] })).toBeNull()
    expect(asked).not.toContain(TILLS)
  })

  it('says that the tills were not read, keeps the sales, and reads again when asked', async () => {
    tills = [() => json({ title: 'broken' }, 500), () => json(tillList([shop('w1', 'Gənclik', '90.00')], '90.00'))]
    renderHome()

    expect((await within(card()).findByRole('alert')).textContent).toContain(az['home.today.tills.failed'])
    expect(within(card()).getByRole('table')).toBeTruthy()
    fireEvent.click(within(card()).getByRole('button', { name: 'Yenidən cəhd et' }))

    expect(await tillTable()).toBeTruthy()
    expect(within(card()).queryByRole('alert')).toBeNull()
  })
})
