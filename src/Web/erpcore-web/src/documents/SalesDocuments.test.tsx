import { cleanup, fireEvent, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { SalesDocuments } from './SalesDocuments'
import { json, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const invoiceRow = {
  id: 'i-1',
  kind: 'invoice',
  status: 'draft',
  number: null,
  issueDate: '2026-12-05',
  currency: 'AZN',
  gross: '20.00',
  buyerName: 'Demo Müştəri MMC',
  orderId: 'o-1',
}

describe('the sales journal', () => {
  it('opens the source order from its row and comes back to the journal', async () => {
    const server = stubApi({
      'GET /api/sales/invoices': () => json(200, [invoiceRow]),
      'GET /api/sales/orders/o-1': () =>
        json(200, {
          id: 'o-1',
          customerId: 'c-1',
          customerName: 'Demo Müştəri MMC',
          orderDate: '2026-12-04',
          status: 'invoiced',
          invoiceId: 'i-1',
          markedForDeletion: false,
          version: 2,
          lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '2.000', unitPrice: '10.00', discountPercent: '0' }],
        }),
    })
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )

    fireEvent.click(await screen.findByRole('button', { name: 'Sifariş' }))
    await screen.findByRole('heading', { name: /^Sifariş/ })
    expect(server.sent('GET', '/api/sales/invoices/i-1')).toHaveLength(0)

    fireEvent.click(screen.getByRole('button', { name: 'Bağla' }))
    expect(await screen.findByRole('button', { name: 'Sifariş' })).toBeTruthy()
  })
})
