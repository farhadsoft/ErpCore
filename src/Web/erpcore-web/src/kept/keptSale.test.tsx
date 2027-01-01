import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { blankDraft, draftOf } from '../documents/draft'
import { InvoiceForm } from '../documents/InvoiceForm'
import { json, posted, stored, stubApi } from '../documents/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { keptSale } from './sale'
import { keepEntry, keptEntries, keptText } from './store'

/* ERPCO-1019: a half-made sale survives a reload of the page (decision 222). */

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['sales.write', 'sales.post'] } }),
}))

vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    entity,
    ariaLabel,
    value,
    label,
    onChange,
  }: {
    entity: string
    ariaLabel: string
    value: string
    label: string
    onChange: (id: string, label: string) => void
  }) => (
    <button
      type="button"
      aria-label={ariaLabel}
      onClick={() => (entity === 'customer' ? onChange('c-1', 'Demo Müştəri MMC') : onChange('p-1', 'Süd 1 L'))}
    >
      {value ? label : '…'}
    </button>
  ),
}))

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = (id: string | null, kept: string | null = null) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InvoiceForm id={id} kept={kept} onClose={() => undefined} />
    </IntlProvider>,
  )

const entries = () => keptEntries(keptText('u-1.t-a'))
const quantity = () => screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })

const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

/** The page is loaded again. Unlike closing the form, a reload runs no clean-up, so the device holds what it held. */
async function reload() {
  const held = Array.from({ length: localStorage.length }, (_, index) => localStorage.key(index)!).map(
    (key) => [key, localStorage.getItem(key)!] as const,
  )
  cleanup()
  await act(async () => {})
  localStorage.clear()
  held.forEach(([key, value]) => localStorage.setItem(key, value))
  resetUnsavedChanges()
  show(null)
}

const carryOn = async () =>
  fireEvent.click(
    within(await screen.findByRole('region', { name: az['kept.sale'] })).getByRole('button', {
      name: az['kept.continue'],
    }),
  )

async function fillNew() {
  press('Anbar: siyahıdan seç')
  const dialog = await screen.findByRole('dialog', { name: 'Anbar: seçim' })
  fireEvent.doubleClick(await within(dialog).findByRole('row', { name: /Əsas anbar/ }))
  press(az['form.field.customer'])
  press('Məhsul 1')
  fireEvent.change(quantity(), { target: { value: '7' } })
  fireEvent.change(screen.getByRole('textbox', { name: 'Qiymət 1' }), { target: { value: '10' } })
  await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>(az['form.field.issueDate']).value).not.toBe(''))
}

async function post() {
  press('Təsdiqlə')
  const box = await screen.findByRole('alertdialog', { name: 'Sənəd təsdiqlənsin?' })
  fireEvent.click(within(box).getByRole('button', { name: az['journal.confirm.yes'] }))
}

describe('a kept sale', () => {
  it('is offered on a new empty sale after a reload and comes back as typed', async () => {
    stubApi()
    show(null)
    fireEvent.click(await screen.findByRole('button', { name: az['form.field.customer'] }))
    fireEvent.click(screen.getByRole('button', { name: 'Məhsul 1' }))
    fireEvent.change(quantity(), { target: { value: '7' } })
    expect(screen.getByText(az['kept.status'])).toBeTruthy()
    expect(entries()).toMatchObject([{ kind: 'sale', who: 'Demo Müştəri MMC', count: 1 }])

    cleanup()
    await act(async () => {})
    resetUnsavedChanges()
    show(null)
    const strip = await screen.findByRole('region', { name: az['kept.sale'] })
    fireEvent.click(within(strip).getByRole('button', { name: az['kept.continue'] }))

    await waitFor(() => expect(quantity().value).toBe('7'))
    expect(screen.getByRole('button', { name: az['form.field.customer'] }).textContent).toBe('Demo Müştəri MMC')
  })

  it('sends the same create again under the same key when its answer was lost before the reload', async () => {
    let attempts = 0
    const api = stubApi({
      'POST /api/sales/invoices': () =>
        ++attempts === 1 ? Promise.reject(new TypeError('network')) : json(201, stored()),
    })
    show(null)
    await fillNew()
    press(az['form.action.save'])
    await screen.findByRole('alertdialog')

    await reload()
    await carryOn()
    await waitFor(() => expect(quantity().value).toBe('7'))
    press(az['form.action.save'])

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices')).toHaveLength(2))
    const [lost, again] = api.sent('POST', '/api/sales/invoices')
    expect({ key: again.key, body: again.body }).toEqual({ key: lost.key, body: lost.body })
  })

  it('posts under the same key when the answer to the post was lost before the reload', async () => {
    let posts = 0
    let heldAtPost: unknown
    const api = stubApi({
      'POST /api/sales/invoices': () => json(201, stored()),
      'GET /api/sales/invoices/i-1': () => json(200, posts > 1 ? posted() : stored()),
      'POST /api/sales/invoices/i-1/post': () => {
        if (++posts > 1) return json(200, {})
        heldAtPost = entries()[0]?.data
        return Promise.reject(new TypeError('network'))
      },
    })
    show(null)
    await fillNew()
    await post()
    await screen.findByRole('alertdialog', { name: 'Xəta' })
    // The saved sale is on the device before its post goes: killed there, it is not offered back as one never saved.
    expect(heldAtPost).toMatchObject({ serverId: 'i-1', version: 3 })

    await reload()
    await carryOn()
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    await post()

    await waitFor(() => expect(entries()).toHaveLength(0))
    const [lost, again] = api.sent('POST', '/api/sales/invoices/i-1/post')
    expect({ key: again.key, body: again.body }).toEqual({ key: lost.key, body: lost.body })
    expect(api.sent('POST', '/api/sales/invoices')).toHaveLength(1)
  })

  it('saves a typed-over draft on the version it was typed on, so a change by somebody else is refused', async () => {
    let current = stored()
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, current),
      'PUT /api/sales/invoices/i-1': () => json(409, { title: 'Changed.', code: 'sales.stale_version' }),
    })
    show('i-1')
    await screen.findByRole('button', { name: az['form.action.save'] })
    fireEvent.change(quantity(), { target: { value: '9' } })

    current = stored({ version: 4 })
    await reload()
    await carryOn()
    await waitFor(() => expect(quantity().value).toBe('9'))
    press(az['form.action.save'])

    const refused = await screen.findByRole('alertdialog')
    expect(api.sent('PUT', '/api/sales/invoices/i-1')[0].body).toMatchObject({ version: 3 })
    fireEvent.click(within(refused).getByRole('button'))
    await waitFor(() => expect(quantity().value).toBe('9'))
    expect(entries()).toHaveLength(1)
  })

  // The server writes a saved quantity as "2.000"; the kept "2" must not count as a change.
  it('shows the server’s copy of a draft nobody typed over, with nothing marked as unsaved', async () => {
    const saved = stored()
    const draft = draftOf(saved)
    keepEntry('u-1.t-a', {
      v: 1,
      id: 'k-1',
      at: new Date().toISOString(),
      kind: 'sale',
      who: 'Demo Müştəri MMC',
      count: 1,
      keys: [],
      data: {
        serverId: saved.id,
        version: saved.version,
        asSaved: true,
        draft: { ...draft, lines: draft.lines.map((line) => ({ ...line, quantity: '9' })) },
      },
    })
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, saved) })
    show(saved.id, 'k-1')

    await screen.findByRole('button', { name: az['form.action.save'] })
    expect(Number(quantity().value.replace(',', '.'))).toBe(Number(saved.lines[0].quantity))
    expect(screen.queryByText(az['kept.status'])).toBeNull()
  })

  it('keeps a typed date and leaves out the one the company’s today filled', () => {
    const draft = { ...blankDraft(''), issueDate: '2026-12-31', saleDate: '2026-12-30' }

    expect(keptSale(draft, null, true, '2026-12-31').draft).toMatchObject({ issueDate: '', saleDate: '2026-12-30' })
    expect(keptSale(draft, { id: 'i-1', version: 3 }, false, '2026-12-31')).toMatchObject({ asSaved: true, draft })
    expect(keptSale(draft, { id: 'i-1', version: 3 }, true, '2026-12-31').asSaved).toBeUndefined()
  })
})
