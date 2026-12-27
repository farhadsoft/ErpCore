import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { SalesDocuments } from './SalesDocuments'
import { json, posted, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

/* What a member's rights do not allow is not offered (GH #919). The server's own checks are unchanged. */

const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: session.permissions } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

/** The starter Sales role's rights that these screens ask about. */
const SELLER = ['sales.read', 'sales.write', 'sales.post', 'payments.read', 'parties.read', 'parties.write', 'catalog.read', 'inventory.read']
const CREATE_FROM = 'Əsasında yarat ▾'

beforeEach(() => {
  resetUnsavedChanges()
  session.permissions = SELLER
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function phone() {
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: query === 'screen and (max-width: 600px)',
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
  }))
}

async function open(invoice = posted()) {
  stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, invoice) })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  await screen.findByRole('toolbar')
  await waitFor(() => expect(screen.getByRole('toolbar').textContent).toContain('Bağla'))
}

async function offered() {
  fireEvent.click(screen.getByRole('button', { name: CREATE_FROM }))
  const menu = await screen.findByRole('menu')
  return within(menu).getAllByRole('menuitem').map((item) => item.textContent)
}

const createFrom = () => screen.queryByRole('button', { name: /Əsasında yarat/ })

describe('what "create from" offers on an invoice (GH #919)', () => {
  it.each([
    ['payments.write alone', ['payments.write'], ['Ödəniş qəbzi']],
    ['sales.credit alone', ['sales.credit'], ['Qaytarma (kredit qaiməsi)']],
    ['both rights', ['payments.write', 'sales.credit'], ['Ödəniş qəbzi', 'Qaytarma (kredit qaiməsi)']],
  ])('offers with %s only what that allows', async (_, rights, items) => {
    session.permissions = [...SELLER, ...rights]
    await open()

    expect(await offered()).toEqual(items)
  })

  it('draws no button for a member who may make neither, posted or draft', async () => {
    await open()
    expect(createFrom()).toBeNull()
    cleanup()

    await open(stored())
    expect(createFrom()).toBeNull()
  })

  it('leaves nothing of it on a phone either, in the bar or in the menu', async () => {
    phone()
    await open(stored())

    expect(createFrom()).toBeNull()
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: 'Daha çox ▾' }))
    const menu = await screen.findByRole('menu')
    expect(menu.textContent).not.toContain('Əsasında yarat')
  })
})

describe('Create on the returns list (GH #919)', () => {
  it('is not offered without sales.credit, neither the button nor the key', async () => {
    stubApi({ 'GET /api/sales/invoices': () => json(200, []) })
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )
    await waitFor(() => expect(document.querySelector('[aria-busy="true"]')).toBeNull())
    await screen.findByRole('toolbar')

    expect(screen.queryByRole('button', { name: /Yarat|yaradın/ })).toBeNull()
    fireEvent.keyDown(document.body, { key: 'Insert' })
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('is offered with sales.credit', async () => {
    session.permissions = [...SELLER, 'sales.credit']
    stubApi({ 'GET /api/sales/invoices': () => json(200, []) })
    wrap(
      <InWindows>
        <SalesDocuments kind="credit_note" />
      </InWindows>,
    )

    expect(await screen.findByRole('button', { name: /^Yarat/ })).toBeTruthy()
  })
})
