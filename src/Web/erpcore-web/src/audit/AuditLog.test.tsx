import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { saveBlob } from '../download'
import { CompanyFormatProvider } from '../i18n/companyFormat'
import az from '../locales/az.json'
import { ALL_ITEMS } from '../navigation'
import { AuditLog } from './AuditLog'

vi.mock('../download', () => ({ saveBlob: vi.fn() }))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** Answers every request through `answer`, and keeps the URLs asked for. */
function stubApi(answer: (url: URL) => Response | Promise<Response>) {
  const urls: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      urls.push(url)
      return answer(url)
    }),
  )
  return {
    asked: (path: string) => urls.filter((url) => url.pathname === path),
  }
}

const USER = '0199a000-0000-7000-8000-000000000001'

const entry = (n: number, extra: object = {}) => ({
  id: `a-${n}`,
  entityType: 'Party',
  entityId: `c-${n}`,
  action: 'Updated',
  changes: [{ field: 'Name', old: `Köhnə ${n}`, new: `Yeni ${n}` }],
  userId: USER,
  occurredAt: '2026-12-05T10:00:00+00:00',
  correlationId: null,
  ...extra,
})

const members = [{ userId: USER, email: 'leyla@example.com' }]

/** The list answers `page`; the member names and the export answer as an auditor would see them. */
function server(page: (url: URL) => Response | Promise<Response>) {
  return stubApi((url) => {
    if (url.pathname === '/api/identity/members/names') return json(members)
    if (url.pathname === '/api/audit/entries/export') return new Response('a;b', { status: 200 })
    return page(url)
  })
}

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <AuditLog />
    </IntlProvider>,
  )
}

const button = (name: string | RegExp) => screen.getByRole('button', { name })
const field = (label: string) => screen.getByLabelText(label)
const entries = () => Array.from(document.querySelectorAll<HTMLElement>('.audit-entry'))

/** Opens one entry by its own button and answers the cells of its changes. */
function changesOf(row: HTMLElement) {
  fireEvent.click(within(row).getByRole('button'))
  return Array.from(row.nextElementSibling!.querySelectorAll('.audit-changes tbody td'), (cell) => cell.textContent)
}

describe('audit log (GH #123, item 6)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    vi.mocked(saveBlob).mockClear()
  })

  it('has its own place in the navigation', () => {
    expect(ALL_ITEMS.find((item) => item.id === 'settings.audit')?.dest).toEqual({ view: 'audit' })
  })

  it('offers the actions the company log records, and names them in the list', async () => {
    // Failed sign-ins and lockouts are written to the global log, which this screen never reads.
    const recorded = [
      'profile_updated',
      'logo_updated',
      'format_updated',
      'format_cleared',
      'term_updated',
      'timezone_updated',
      'closed_updated',
      'lifetime_updated',
      'legal_updated',
      'Erased',
      'revoked_all',
      'worker_created',
      'password_given',
      'password_chosen',
      'below_floor',
      'order.transfer',
      'order.partsale',
      'advance.take',
      'advance.giveback',
      'advance.undo',
      'advance.apply',
      'advance.unapply',
    ]
    server(() => json({ items: recorded.map((action, n) => entry(n, { action, changes: [] })), nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(recorded.length))

    const offered = Array.from(field(az['audit.filter.action']).querySelectorAll('option'), (option) => option.value)
    expect(offered).toEqual([
      '',
      'Created',
      'Updated',
      'Deleted',
      'export',
      'login',
      'logout',
      'company_switch',
      'token_refresh',
      'refresh_denied',
      'sent',
      'accepted',
      'revoked',
      ...recorded,
    ])
    const names = entries().map((row) => row.querySelectorAll('td')[3].textContent!)
    expect(names.filter((name) => recorded.includes(name))).toEqual([])
    expect(new Set(names).size).toBe(recorded.length)
  })

  it('does not call ended sessions a withdrawn invitation, and names a price line by its number (ERPCO-1000)', async () => {
    const line = [{ field: 'line 2', old: null, new: 'p-1' }]
    const items = [
      entry(1, { entityType: 'identity.session', action: 'revoked', changes: [] }),
      entry(2, { entityType: 'identity.invitation', action: 'revoked', changes: [] }),
      entry(3, { entityType: 'sales.price_limit', action: 'below_floor', changes: line }),
    ]
    server(() => json({ items, nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(3))

    const cell = (row: number, column: number) => entries()[row].querySelectorAll('td')[column].textContent
    expect(cell(0, 3)).toBe(az['audit.action.sessionsRevoked'])
    expect(cell(1, 3)).toBe(az['audit.action.invitationRevoked'])
    expect(cell(2, 4)).toBe(az['audit.type.sales.price_limit'])
    expect(cell(2, 6)).toBe(az['audit.field.line'].replace('{number}', '2'))
  })

  it('names a changed company setting as the settings screen does (ERPCO-939)', async () => {
    const settings = [
      ['defaultPaymentTermDays', az['settings.company.paymentTerm']],
      ['timeZone', az['settings.company.timeZone']],
      ['closedUntil', az['settings.company.closedUntil']],
      ['sessionLifetimeHours', az['settings.session.hours']],
    ]
    const changes = settings.map(([field]) => ({ field, old: null, new: '1' }))
    server(() => json({ items: [entry(1, { entityType: 'identity.company', action: 'term_updated', changes })], nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))

    const names = settings.map(([, label]) => label)
    expect(entries()[0].querySelectorAll('td')[6].textContent).toBe(names.join(', '))
  })

  it('shows who changed what, each change as field, old and new', async () => {
    server(() =>
      json({
        items: [
          entry(1),
          entry(2, { action: 'Created', userId: null, changes: [{ field: 'Code', old: null, new: 'C-2' }] }),
        ],
        nextCursor: null,
      }),
    )
    show()

    await waitFor(() => expect(entries()).toHaveLength(2))
    const [first, second] = entries()
    await waitFor(() => expect(first.textContent).toContain('leyla@example.com'))
    expect(first.textContent).toContain(az['audit.action.updated'])
    expect(first.textContent).toContain(az['audit.type.Party'])
    expect(first.textContent).toContain('c-1')
    expect(changesOf(first)).toEqual([az['audit.field.Name'], 'Köhnə 1', 'Yeni 1'])
    // No old value and no user read as "—", not as an empty cell or "null".
    expect(second.textContent).toContain(az['audit.system'])
    expect(changesOf(second)).toEqual([az['audit.field.Code'], '—', 'C-2'])
  })

  it('asks the server with the filters, the last day included', async () => {
    const api = server(() => json({ items: [entry(1)], nextCursor: null }))
    show()
    await screen.findByRole('option', { name: 'leyla@example.com' })

    fireEvent.change(field(az['audit.filter.entityType']), { target: { value: ' Customer ' } })
    fireEvent.change(field(az['audit.filter.entityId']), { target: { value: 'c-1' } })
    fireEvent.change(field(az['audit.filter.user']), { target: { value: USER } })
    fireEvent.change(field(az['audit.filter.action']), { target: { value: 'Updated' } })
    fireEvent.click(button(az['audit.filter.apply']))
    fireEvent.click(button(/^Dövr:/))
    const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: '2026-12-01' } })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.to']), { target: { value: '2026-12-05' } })

    await waitFor(() => {
      const asked = api.asked('/api/audit/entries').at(-1)!.searchParams
      expect(Object.fromEntries(asked)).toEqual({
        entityType: 'Customer',
        entityId: 'c-1',
        userId: USER,
        action: 'Updated',
        // Local midnights: the server's `to` is exclusive, so it is the start of the day after the last one chosen.
        from: new Date(2026, 11, 1).toISOString(),
        to: new Date(2026, 11, 6).toISOString(),
        take: '50',
      })
    })
  })

  it("cuts the chosen days at the company's midnight, not the browser's", async () => {
    const api = stubApi((url) => {
      if (url.pathname === '/api/identity/company/calendar') return json({ timeZone: 'Asia/Baku', today: '2026-12-26' })
      if (url.pathname === '/api/identity/company/display-format') return json({ format: null })
      if (url.pathname === '/api/audit/entries') return json({ items: [entry(1)], nextCursor: null })
      return json(members)
    })
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <CompanyFormatProvider tenantId="t-1">
          <AuditLog />
        </CompanyFormatProvider>
      </IntlProvider>,
    )
    await waitFor(() => expect(entries()).toHaveLength(1))
    // 10:00 UTC on the Baku clock: the zone has arrived.
    await waitFor(() => expect(entries()[0].textContent).toContain('14:00'))

    fireEvent.click(button(/^Dövr:/))
    const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: '2026-12-01' } })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.to']), { target: { value: '2026-12-05' } })

    await waitFor(() => {
      const asked = api.asked('/api/audit/entries').at(-1)!.searchParams
      expect(asked.get('from')).toBe('2026-11-30T20:00:00.000Z')
      expect(asked.get('to')).toBe('2026-12-05T20:00:00.000Z')
    })
  })

  it('refuses a period that ends before it starts, without asking the server', async () => {
    const api = server(() => json({ items: [], nextCursor: null }))
    show()
    await screen.findByText(az['audit.empty'])

    fireEvent.click(button(/^Dövr:/))
    const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.to']), { target: { value: '2026-12-01' } })
    await waitFor(() => expect(api.asked('/api/audit/entries')).toHaveLength(2))
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: '2026-12-05' } })

    expect((await screen.findByRole('alert')).textContent).toBe(az['audit.periodOrder'])
    expect(api.asked('/api/audit/entries')).toHaveLength(2)
  })

  it('loads the next page after the last one', async () => {
    const api = server((url) =>
      url.searchParams.get('cursor') === 'next-1'
        ? json({ items: [entry(2)], nextCursor: null })
        : json({ items: [entry(1)], nextCursor: 'next-1' }),
    )
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))

    fireEvent.click(button(az['sales.list.more']))

    await waitFor(() => expect(entries()).toHaveLength(2))
    expect(screen.queryByRole('button', { name: az['sales.list.more'] })).toBeNull()
    expect(api.asked('/api/audit/entries').at(-1)!.searchParams.get('cursor')).toBe('next-1')
  })

  it("exports with the screen's filters and no paging", async () => {
    const api = server(() => json({ items: [entry(1)], nextCursor: 'next-1' }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))
    fireEvent.change(field(az['audit.filter.entityType']), { target: { value: 'Customer' } })
    fireEvent.click(button(az['audit.filter.apply']))
    // Typed but not applied: the list does not show it, so the file does not have it either.
    fireEvent.change(field(az['audit.filter.entityId']), { target: { value: 'c-9' } })

    fireEvent.click(button('XLSX'))

    await waitFor(() => expect(saveBlob).toHaveBeenCalled())
    expect(Object.fromEntries(api.asked('/api/audit/entries/export')[0].searchParams)).toEqual({
      entityType: 'Customer',
      format: 'xlsx',
    })
    expect(vi.mocked(saveBlob).mock.calls[0][1]).toBe('audit-entries.xlsx')
  })

  it("says why an export was refused, in the server's words", async () => {
    stubApi((url) => {
      if (url.pathname === '/api/identity/members/names') return json(members)
      if (url.pathname === '/api/audit/entries/export')
        return json({ title: 'Too many rows to export.', code: 'reporting.export_too_large' }, 413)
      return json({ items: [entry(1)], nextCursor: null })
    })
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))

    fireEvent.click(button('CSV'))

    expect((await screen.findByRole('alert')).textContent).toContain('Too many rows to export.')
    expect(saveBlob).not.toHaveBeenCalled()
  })

  it('says in the quiet hint, not as a fault, that another large report is running', async () => {
    stubApi((url) => {
      if (url.pathname === '/api/identity/members/names') return json(members)
      if (url.pathname === '/api/audit/entries/export')
        return json({ title: 'Another large report is running.', code: 'app.report_busy' }, 503)
      return json({ items: [entry(1)], nextCursor: null })
    })
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))

    fireEvent.click(button('CSV'))

    const sentence = await screen.findByText('Başqa böyük hesabat hazırlanır. Bir az sonra yenidən cəhd edin.')
    expect(sentence.closest('[role="status"]')).not.toBeNull()
    expect(sentence.textContent).not.toContain('İxrac alınmadı')
    expect(screen.queryByRole('alert')).toBeNull()
    expect(saveBlob).not.toHaveBeenCalled()
  })

  it('refuses a user without the permission and offers nothing to filter or export', async () => {
    stubApi(() => json({ title: 'Access denied' }, 403))
    show()

    expect((await screen.findByRole('alert')).textContent).toBe(az['audit.forbidden'])
    expect(screen.queryByRole('button', { name: 'CSV' })).toBeNull()
    expect(screen.queryByLabelText(az['audit.filter.entityType'])).toBeNull()
  })

  it('takes a user id by hand when the member list is closed to this user', async () => {
    const api = stubApi((url) =>
      url.pathname === '/api/identity/members/names'
        ? json({ title: 'Access denied' }, 403)
        : json({ items: [entry(1)], nextCursor: null }),
    )
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))
    expect(entries()[0].textContent).toContain(USER)
    const input = field(az['audit.filter.user'])
    expect(input.tagName).toBe('INPUT')

    // Half an id is not sent: the server would refuse the whole list.
    fireEvent.change(input, { target: { value: '0199a000' } })
    fireEvent.click(button(az['audit.filter.apply']))
    expect((await screen.findByRole('alert')).textContent).toBe(az['audit.filter.userInvalid'])
    expect(api.asked('/api/audit/entries')).toHaveLength(1)

    fireEvent.change(input, { target: { value: USER } })
    fireEvent.click(button(az['audit.filter.apply']))
    await waitFor(() => expect(api.asked('/api/audit/entries').at(-1)!.searchParams.get('userId')).toBe(USER))
  })

  it('offers to try again after a failure', async () => {
    let fail = true
    server(() => (fail ? json({ title: 'Server is busy.', code: 'server.busy' }, 503) : json({ items: [entry(1)], nextCursor: null })))
    show()
    expect((await screen.findByRole('alert')).textContent).toContain('Server is busy.')

    fail = false
    fireEvent.click(button(az['journal.retry']))

    await waitFor(() => expect(entries()).toHaveLength(1))
  })

  it('moves over the entries with the arrows, and opens and closes one with right and left', async () => {
    server(() => json({ items: [entry(1), entry(2)], nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(2))
    const [first, second] = entries()

    first.focus()
    fireEvent.keyDown(first, { key: 'ArrowDown' })
    expect(document.activeElement).toBe(second)
    fireEvent.keyDown(second, { key: 'ArrowRight' })
    expect(within(second).getByRole('button').getAttribute('aria-expanded')).toBe('true')
    expect(second.nextElementSibling!.textContent).toContain('Yeni 2')
    fireEvent.keyDown(second, { key: 'ArrowLeft' })
    expect(document.querySelector('.audit-detail')).toBeNull()
  })

  it('leaves a key held with Alt, Ctrl or Cmd to the browser', async () => {
    server(() => json({ items: [entry(1), entry(2)], nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(2))
    const [first] = entries()

    first.focus()
    // `keyDown` answers false when the default was prevented.
    expect(fireEvent.keyDown(first, { key: 'ArrowLeft', altKey: true })).toBe(true)
    expect(fireEvent.keyDown(first, { key: 'ArrowDown', metaKey: true })).toBe(true)
    expect(fireEvent.keyDown(first, { key: 'Enter', ctrlKey: true })).toBe(true)
    expect(document.activeElement).toBe(first)
    expect(document.querySelector('.audit-detail')).toBeNull()
  })

  it('says a personal value is hidden instead of printing the stored marker', async () => {
    server(() => json({ items: [entry(1, { changes: [{ field: 'Phone', old: '[personal]', new: '[personal]' }] })], nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))

    const hidden = az['audit.change.personal']
    expect(changesOf(entries()[0])).toEqual([az['audit.field.Phone'], hidden, hidden])
  })

  it('asks for every entry about one record from its details', async () => {
    const api = server(() => json({ items: [entry(1)], nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))
    changesOf(entries()[0])

    fireEvent.click(button(az['audit.details.history']))

    await waitFor(() => {
      const asked = api.asked('/api/audit/entries').at(-1)!.searchParams
      expect([asked.get('entityType'), asked.get('entityId')]).toEqual(['Party', 'c-1'])
    })
  })

  it('names record types and fields in the user language, and keeps a name it has no words for (GH #585)', async () => {
    const changes = (...fields: string[]) => fields.map((field) => ({ field, old: null, new: '1' }))
    server(() =>
      json({
        items: [
          entry(1, { entityType: 'identity.session', changes: changes('ip', 'userAgent') }),
          entry(2, { entityType: 'InvoiceLine', changes: changes('UnitPrice') }),
          entry(3, { entityType: 'metadata.records.contract', changes: changes('Contract.Number') }),
          entry(4, { entityType: 'something.new', changes: changes('constructor') }),
        ],
        nextCursor: null,
      }),
    )
    show()
    await waitFor(() => expect(entries()).toHaveLength(4))

    const cells = (column: number) => entries().map((row) => row.querySelectorAll('td')[column].textContent)
    expect(cells(4)).toEqual([
      az['audit.type.identity.session'],
      az['audit.type.InvoiceLine'],
      az['audit.recordList'].replace('{entity}', 'contract'),
      'something.new',
    ])
    expect(cells(6)).toEqual([
      `${az['audit.field.ip']}, ${az['audit.field.userAgent']}`,
      az['audit.field.UnitPrice'],
      'Contract.Number',
      'constructor',
    ])
    expect(changesOf(entries()[1])[0]).toBe(az['audit.field.UnitPrice'])
  })

  it('filters by the record type as the screen names it, and asks the server with the stored name (GH #585)', async () => {
    const api = server(() => json({ items: [entry(1, { entityType: 'InvoiceLine' })], nextCursor: null }))
    show()
    await waitFor(() => expect(entries()).toHaveLength(1))
    const input = field(az['audit.filter.entityType']) as HTMLInputElement
    const suggested = Array.from(input.list!.options, (option) => option.value)
    expect(suggested).toContain(az['audit.type.InvoiceLine'])
    const asked = () => api.asked('/api/audit/entries').at(-1)!.searchParams.get('entityType')

    for (const [typed, stored] of [
      [az['audit.type.InvoiceLine'], 'InvoiceLine'],
      ['giriş SESSİYASI', 'identity.session'],
      [az['audit.recordList'].replace('{entity}', 'contract'), 'metadata.records.contract'],
      ['JournalEntry', 'JournalEntry'],
    ]) {
      fireEvent.change(input, { target: { value: typed } })
      fireEvent.click(button(az['audit.filter.apply']))
      await waitFor(() => expect(asked()).toBe(stored))
    }

    // A record's history fills the box with the name on screen, and applying it again asks for the same records.
    await waitFor(() => expect(entries()).toHaveLength(1))
    changesOf(entries()[0])
    fireEvent.click(button(az['audit.details.history']))
    expect(input.value).toBe(az['audit.type.InvoiceLine'])
    await waitFor(() => expect(asked()).toBe('InvoiceLine'))
    fireEvent.click(button(az['audit.filter.apply']))
    expect(asked()).toBe('InvoiceLine')
  })
})
