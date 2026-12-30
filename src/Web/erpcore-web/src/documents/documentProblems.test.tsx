import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'
import { json, stored, stubApi, wrap } from './testing'

/* The box of an invoice and of a customer order (GH #822): what is wrong stands at the top, and each line goes to its field. */

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['sales.write', 'sales.post'] } }) }))
// An input, as the real search field is, so that the cursor has somewhere to go.
vi.mock('./ReferenceSelect', () => ({
  ReferenceSelect: ({ entity, ariaLabel, value, label, onChange }: {
    entity: string
    ariaLabel: string
    value: string
    label: string
    onChange: (id: string, label: string) => void
  }) => (
    <input
      aria-label={ariaLabel}
      readOnly
      value={value ? label : ''}
      onClick={() => (entity === 'customer' ? onChange('c-1', 'Demo Müştəri MMC') : onChange('p-1', 'Süd 1 L'))}
    />
  ),
}))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const box = () => screen.queryByRole('alert')
/** The box's lines; the heading's own line when there is one problem. */
const lines = () => within(box()!).queryAllByRole('button').map((line) => line.textContent)
const field = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name })
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const invalid = (element: Element) => element.getAttribute('aria-invalid')

/** What is wrong with a new document before anything is typed; the company's today arrives after the form. */
async function opened(node: React.ReactNode) {
  const view = wrap(node)
  await waitFor(() => expect(view.container.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
  return view
}

async function chooseWarehouse() {
  press('Anbar: siyahıdan seç')
  const dialog = await screen.findByRole('dialog', { name: 'Anbar: seçim' })
  fireEvent.doubleClick(await within(dialog).findByRole('row', { name: /Əsas anbar/ }))
}

async function filled() {
  fireEvent.click(field('Müştəri'))
  await chooseWarehouse()
  fireEvent.click(field('Məhsul 1'))
  fireEvent.change(field('Qiymət 1'), { target: { value: '10' } })
}

/** Two warehouses, so that none is chosen by itself. */
const WAREHOUSES = {
  'GET /api/inventory/warehouses': () => json(200, [{ id: 'w-1', name: 'Əsas anbar' }, { id: 'w-2', name: 'Kiçik anbar' }]),
}

const refused = (errors: Record<string, string[]>, title = 'Bu tarix bağlanıb.') => () => json(409, { title, errors })

describe('the box of an invoice', () => {
  it('says every gap of an empty save at the top, marks the fields and takes the cursor to the first', async () => {
    const { calls } = stubApi(WAREHOUSES)
    await opened(<InvoiceForm id={null} onClose={() => undefined} />)
    press('Yadda saxla')

    expect(box()!.textContent).toContain('Yadda saxlanmadı. Düzəldiləcək: 3')
    expect(lines()).toEqual(['Müştəri: doldurulmalıdır', 'Anbar: doldurulmalıdır', 'Sətirlər: ən azı bir sətir olmalıdır'])
    expect(screen.queryByRole('alertdialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(field('Müştəri')))
    for (const name of ['Müştəri', 'Məhsul 1']) expect(invalid(field(name))).toBe('true')
    expect(document.querySelector('[data-field="warehouse"] input')!.getAttribute('aria-invalid')).toBe('true')
    expect(calls.filter((call) => call.method === 'POST' && call.path === '/api/sales/invoices')).toHaveLength(0)
  })

  it('goes to a line cell from its line in the box, and drops the line once the cell is filled', async () => {
    stubApi(WAREHOUSES)
    await opened(<InvoiceForm id={null} onClose={() => undefined} />)
    fireEvent.change(field('Miqdar 1'), { target: { value: '4' } })
    press('Təsdiqlə')

    expect(box()!.textContent).toContain('Sənəd təsdiqlənmədi. Düzəldiləcək: 4')
    expect(lines()).toEqual([
      'Müştəri: doldurulmalıdır',
      'Anbar: doldurulmalıdır',
      'Məhsul (sətir 1): doldurulmalıdır',
      'Qiymət (sətir 1): doldurulmalıdır',
    ])
    expect(screen.queryByRole('alertdialog')).toBeNull()

    press('Qiymət (sətir 1): doldurulmalıdır')
    await waitFor(() => expect(document.activeElement).toBe(field('Qiymət 1')))
    expect(invalid(field('Qiymət 1'))).toBe('true')
    expect(document.getElementById(field('Qiymət 1').getAttribute('aria-describedby')!.split(' ').at(-1)!)?.textContent).toBe(
      'Qiymət (sətir 1): doldurulmalıdır',
    )

    fireEvent.change(field('Qiymət 1'), { target: { value: '10' } })
    expect(invalid(field('Qiymət 1'))).toBeNull()
    expect(field('Qiymət 1').getAttribute('aria-describedby') ?? '').not.toContain('-line-')
    expect(box()!.textContent).toContain('Düzəldiləcək: 3')

    fireEvent.click(field('Müştəri'))
    await chooseWarehouse()
    // One problem is one line, with no count, and it names the line's product once there is one.
    expect(box()!.textContent).toBe('Sənəd təsdiqlənmədi. Məhsul (sətir 1): doldurulmalıdır')
    fireEvent.click(field('Məhsul 1'))
    expect(box()).toBeNull()
  })

  it('keeps the lines of the box that are still true when an earlier one is fixed, so they are not read again', async () => {
    stubApi(WAREHOUSES)
    await opened(<InvoiceForm id={null} onClose={() => undefined} />)
    fireEvent.change(field('Miqdar 1'), { target: { value: '4' } })
    press('Təsdiqlə')
    const later = () => within(box()!).getByRole('button', { name: 'Qiymət (sətir 1): doldurulmalıdır' })
    const [node, id] = [later(), later().id]

    fireEvent.click(field('Müştəri'))

    expect(box()!.textContent).toContain('Düzəldiləcək: 3')
    // The same element with the same id: a screen reader is told of a change only where there is one.
    expect(later()).toBe(node)
    expect(later().id).toBe(id)
    expect(field('Qiymət 1').getAttribute('aria-describedby')!.split(' ')).toContain(id)
  })

  it('says a refused header field in the box and under the field', async () => {
    stubApi({ ...WAREHOUSES, 'POST /api/sales/invoices': refused({ '/saleDate': [] }) })
    await opened(<InvoiceForm id={null} onClose={() => undefined} />)
    await filled()
    press('Yadda saxla')

    const saleDate = () => document.querySelector<HTMLInputElement>('[data-field="saleDate"] input')!
    await waitFor(() => expect(box()).not.toBeNull())
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(lines()).toEqual(['Satış tarixi: Bu tarix bağlanıb.'])
    expect(document.querySelector('[data-field="saleDate"] .field-error')!.textContent).toBe('Bu tarix bağlanıb.')
    await waitFor(() => expect(document.activeElement).toBe(saleDate()))
    expect(invalid(saleDate())).toBe('true')

    fireEvent.change(saleDate(), { target: { value: '2026-12-01' } })
    expect(box()).toBeNull()
    expect(invalid(saleDate())).toBeNull()
  })

  it('opens the tab of a refused field', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': refused({ '/exemptionBasis': [] }, 'Azadolma əsası yazılmalıdır.'),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    press('Yadda saxla')

    await waitFor(() => expect(box()).not.toBeNull())
    expect(screen.getByRole('tab', { name: 'Əlavə' }).getAttribute('aria-selected')).toBe('true')
    await waitFor(() => expect(document.activeElement).toBe(document.querySelector('[data-field="exemptionBasis"] input')))

    fireEvent.click(screen.getByRole('tab', { name: /^Mallar/ }))
    press(lines()[0]!)
    await waitFor(() => expect(document.activeElement).toBe(document.querySelector('[data-field="exemptionBasis"] input')))
  })

  it('marks the cell a refusal points at and says it in the box', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': refused({ '/lines/0/quantity': [] }, 'Miqdar qəbul edilmir.'),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    press('Yadda saxla')

    await waitFor(() => expect(box()).not.toBeNull())
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(lines()).toEqual(['Miqdar (sətir 1): Süd 1 L: Miqdar qəbul edilmir.'])
    await waitFor(() => expect(document.activeElement).toBe(field('Miqdar 1')))
    expect(invalid(field('Miqdar 1'))).toBe('true')
  })
})

describe('the box of a customer order', () => {
  it('says every gap of an empty save, goes to the one clicked and empties as they are filled', async () => {
    const { calls } = stubApi(WAREHOUSES)
    await opened(<OrderForm id={null} onClose={() => undefined} onOpenInvoice={() => undefined} onOpenTransfer={() => undefined} />)
    press('Yadda saxla')

    expect(box()!.textContent).toContain('Yadda saxlanmadı. Düzəldiləcək: 2')
    expect(lines()).toEqual(['Müştəri: doldurulmalıdır', 'Sətirlər: ən azı bir sətir olmalıdır'])
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(document.querySelector('.form-refusal')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(field('Müştəri')))

    press('Sətirlər: ən azı bir sətir olmalıdır')
    await waitFor(() => expect(document.activeElement).toBe(field('Məhsul 1')))

    await filled()
    expect(box()).toBeNull()
    expect(calls.filter((call) => call.method === 'POST' && call.path === '/api/sales/orders')).toHaveLength(0)
  })

  it('keeps a refusal that points at no field in its red line', async () => {
    stubApi({ ...WAREHOUSES, 'POST /api/sales/orders': () => json(409, { title: 'Sifariş saxlanmadı.' }) })
    await opened(<OrderForm id={null} onClose={() => undefined} onOpenInvoice={() => undefined} onOpenTransfer={() => undefined} />)
    await filled()
    press('Yadda saxla')

    await waitFor(() => expect(document.querySelector('.form-refusal')).not.toBeNull())
    expect(document.querySelector('.form-errors')).toBeNull()
  })
})
