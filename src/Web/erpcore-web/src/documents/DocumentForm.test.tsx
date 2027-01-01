import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { StatusBar } from '../components/StatusBar'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, stored, stubApi, wrap } from './testing'

// A member who may write and post sales documents: without sales.write the form opens locked (GH #1178).
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['sales.write', 'sales.post'] } }) }))

// The reference search has its own tests; here it is a text field, as the real one is, and a choice is one click.
vi.mock('./ReferenceSelect', () => ({
  ReferenceSelect: ({
    entity,
    ariaLabel,
    value,
    label,
    disabled,
    onChange,
  }: {
    entity: string
    ariaLabel: string
    value: string
    label: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <input
      aria-label={ariaLabel}
      disabled={disabled}
      readOnly
      value={value ? label : ''}
      onClick={() => (entity === 'customer' ? onChange('c-1', 'Demo Müştəri MMC') : onChange('p-1', 'Süd 1 L'))}
    />
  ),
}))

const INVOICE = '/api/sales/invoices/i-1'

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function open(answers: Parameters<typeof stubApi>[0] = {}, onClose = vi.fn(), onOpenOrder = vi.fn()) {
  const api = stubApi({ [`GET ${INVOICE}`]: () => json(200, stored()), ...answers })
  wrap(
    <>
      <main>
        <InvoiceForm id="i-1" onClose={onClose} onOpenOrder={onOpenOrder} />
      </main>
      <StatusBar />
    </>,
  )
  await screen.findByRole('toolbar')
  return { ...api, onClose, onOpenOrder }
}

const button = (name: string) => screen.getByRole('button', { name })
const press = (key: string, more: KeyboardEventInit = {}, on: Element = document.body) => fireEvent.keyDown(on, { key, ...more })
// What is typed and not recorded: the kept line, which takes the place of the unsaved one once the device holds it.
const unsaved = () => screen.queryByText(/^(Dəyişikliklər yadda saxlanılmayıb|Bu cihazda saxlanılır, hələ qeydə alınmayıb\.)$/)
const rows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('.document-lines tbody tr'))
const quantity = (n: number) => screen.getByRole<HTMLInputElement>('textbox', { name: `Miqdar ${n}` })
const posts = (calls: { method: string; path: string }[]) => calls.filter((call) => call.method !== 'GET' && !call.path.endsWith('preview') && !call.path.endsWith('/stock-check'))
const hints = () => within(screen.getByRole('list', { name: 'Klaviş qısayolları' })).getAllByRole('listitem').map((item) => item.textContent)

describe('the document form', () => {
  it('shows the title line, the header fields, two tabs and only the actions a draft has', async () => {
    await open()

    expect(screen.getByRole('heading', { name: 'Qaimə (qaralama)' }).parentElement!.textContent).toBe('Qaimə (qaralama), 05.12.2026')
    // A draft has no number yet: it is said as text, not shown in a box (GH #881).
    expect(screen.queryByRole('textbox', { name: 'Nömrə' })).toBeNull()
    expect(screen.getByText('Nömrə', { selector: '.document-fields span' }).parentElement!.textContent).toBe('NömrəTəsdiqlənəndə verilir')
    expect(screen.getByRole<HTMLInputElement>('textbox', { name: 'Valyuta' }).value).toBe('AZN')
    expect(screen.getAllByRole('tab').map((tab) => tab.textContent)).toEqual(['Mallar (1)', 'Əlavə'])
    for (const name of ['Təsdiqlə və bağla', 'Yadda saxla', 'Təsdiqlə', 'Silinməyə işarələ', 'Bağla']) expect(button(name)).toBeTruthy()
    expect(document.body.textContent).not.toContain('ƏDV daxildir')
    expect(screen.queryByRole('button', { name: 'Sifarişi aç' })).toBeNull()
  })

  it('says there are unsaved changes from the first edit until the save', async () => {
    await open({ [`PUT ${INVOICE}`]: () => json(200, stored({ version: 4 })) })
    expect(unsaved()).toBeNull()

    fireEvent.change(quantity(1), { target: { value: '5' } })
    expect(unsaved()).toBeTruthy()

    fireEvent.click(button('Yadda saxla'))
    await screen.findByText('Yadda saxlandı.')
    expect(unsaved()).toBeNull()
  })

  it('adds and deletes a line by button and by key', async () => {
    await open()

    fireEvent.click(button('Sətir əlavə et'))
    expect(rows()).toHaveLength(2)
    press('Insert')
    expect(rows()).toHaveLength(3)
    // The new line is the current one, and its first field has the focus.
    expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Məhsul 3' }))
    expect(screen.getByText(/^Sətir 3 \/ 3/)).toBeTruthy()

    rows()[2].focus()
    press('Delete', {}, rows()[2])
    expect(rows()).toHaveLength(2)

    fireEvent.click(button('Sətri sil: (məhsul seçilməyib)'))
    expect(rows()).toHaveLength(1)
    expect(button('Sətri sil: Süd 1 L')).toBeTruthy()
  })

  it('moves the focus to the add button when Del takes the only line', async () => {
    await open()

    rows()[0].focus()
    press('Delete', {}, rows()[0])
    expect(rows()).toHaveLength(0)
    expect(document.activeElement).toBe(button('Sətir əlavə et'))
  })

  it('moves between rows and columns, edits a cell with F2 and leaves it with Esc', async () => {
    const { onClose } = await open()
    fireEvent.click(button('Sətir əlavə et'))

    rows()[1].focus()
    press('ArrowUp', {}, rows()[1])
    expect(document.activeElement).toBe(rows()[0])
    expect(rows()[0].getAttribute('aria-current')).toBe('true')

    press('ArrowRight', {}, rows()[0])
    press('F2', {}, rows()[0])
    expect(document.activeElement).toBe(quantity(1))
    expect(screen.getByText('Sətir 1 / 2 · Miqdar')).toBeTruthy()

    // Del inside a field edits the text, it does not delete the line.
    press('Delete', {}, quantity(1))
    expect(rows()).toHaveLength(2)

    press('Escape', {}, quantity(1))
    expect(document.activeElement).toBe(rows()[0])
    expect(onClose).not.toHaveBeenCalled()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('asks before posting on Ctrl+Enter, and Enter alone posts nothing', async () => {
    const { calls } = await open({ [`POST ${INVOICE}/post`]: () => json(200, posted()) })

    press('Enter')
    press('Enter', {}, quantity(1))
    expect(screen.queryByRole('alertdialog')).toBeNull()

    press('Enter', { ctrlKey: true }, quantity(1))
    const question = await screen.findByRole('alertdialog', { name: 'Sənəd təsdiqlənsin?' })
    // A second Ctrl+Enter over the question does not answer it.
    press('Enter', { ctrlKey: true })
    press('Enter', { ctrlKey: true }, within(question).getByRole('button', { name: 'Xeyr' }))
    expect(posts(calls)).toEqual([])
  })

  it('saves on Ctrl+S', async () => {
    const api = await open({ [`PUT ${INVOICE}`]: () => json(200, stored({ version: 4 })) })

    press('s', { ctrlKey: true, code: 'KeyS' })

    await screen.findByText('Yadda saxlandı.')
    expect(api.sent('PUT', INVOICE)).toHaveLength(1)
  })

  it('closes on Esc, asking first when something is unsaved; Esc in the question only closes the question', async () => {
    const { onClose } = await open()
    press('Escape')
    expect(onClose).toHaveBeenCalledTimes(1)

    fireEvent.change(quantity(1), { target: { value: '5' } })
    press('Escape')
    const question = screen.getByRole('alertdialog')
    press('Escape', {}, within(question).getByRole('button', { name: 'Qal' }))

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(onClose).toHaveBeenCalledTimes(1)
  })

  it('has no posting or saving key on a posted document, and no line buttons', async () => {
    const { calls } = await open({ [`GET ${INVOICE}`]: () => json(200, posted()) })

    press('Enter', { ctrlKey: true })
    press('s', { ctrlKey: true, code: 'KeyS' })
    press('Insert')

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(posts(calls)).toEqual([])
    expect(rows()).toHaveLength(1)
    expect(screen.queryByRole('button', { name: 'Sətir əlavə et' })).toBeNull()
    expect(hints()).toContain('Escbağla')
    expect(hints()).not.toContain('Ctrl+Syadda saxla')
  })

  it('names the keys that work on a draft in the status bar', async () => {
    await open()

    await waitFor(() => expect(hints()).toContain('Inssətir əlavə et'))
    expect(hints()).toEqual(
      expect.arrayContaining(['F2xananı redaktə et', 'Delsətri sil', 'Ctrl+Syadda saxla', 'Ctrl+Entertəsdiqlə və bağla', 'Escbağla']),
    )
    expect(hints()).not.toContain('Entersətri aç')
  })

  it('marks a stored draft for deletion only after the question, then reads it again', async () => {
    let marked = false
    const api = await open({
      [`GET ${INVOICE}`]: () => json(200, stored({ markedForDeletion: marked })),
      [`POST ${INVOICE}/mark-for-deletion`]: () => ((marked = true), json(200, {})),
    })

    fireEvent.click(button('Silinməyə işarələ'))
    expect(api.sent('POST', `${INVOICE}/mark-for-deletion`)).toHaveLength(0)
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    await screen.findByRole('button', { name: 'İşarəni götür' })
    expect(screen.getByText('Silinməyə işarəli')).toBeTruthy()
  })

  it('names the order it was made from by its number (ERPCO-584)', async () => {
    await open({ [`GET ${INVOICE}`]: () => json(200, stored({ orderId: 'o-1', orderNumber: 'SF/2026/0007' })) })
    // The number is the field's value, not a second part of its name, so the label column does not wrap.
    const value = screen.getByText('SF/2026/0007')
    expect(value.closest('.document-fields > div')?.querySelector(':scope > span')?.textContent).toBe('Sifariş')
    expect(button('Sifarişi aç')).toBeTruthy()
  })

  it('opens the order it was made from, asking first when something is unsaved', async () => {
    const { onOpenOrder } = await open({ [`GET ${INVOICE}`]: () => json(200, stored({ orderId: 'o-1' })) })

    fireEvent.change(quantity(1), { target: { value: '5' } })
    fireEvent.click(button('Sifarişi aç'))
    expect(onOpenOrder).not.toHaveBeenCalled()
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Çıx' }))

    expect(onOpenOrder).toHaveBeenCalledWith('o-1')
  })
})
