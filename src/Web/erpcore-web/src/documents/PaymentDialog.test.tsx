import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ActionKeys } from '../sales/actionKeys'
import { PaymentDialog } from './PaymentDialog'
import { json, stubApi, wrap } from './testing'

/* The payment window: the till is asked only where there is a choice of tills, and what is chosen is what is sent. */

const PAYMENTS = '/api/payments/payments'
const WAREHOUSES = '/api/inventory/warehouses'

const shop = (id: string, name: string, isActive = true) => ({ id, code: id, name, isActive })
const TWO = [shop('w-1', 'Gənclik'), shop('w-2', 'Nərimanov'), shop('w-3', 'Köhnə', false)]

const refusal = (code: string) => () => json(400, { title: 'Refused.', code })

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function open({
  warehouses = () => json(200, TWO),
  pay = () => json(201, { id: 'pay-1' }),
  warehouseId = 'w-1',
  outstanding = '23.60',
  receivable,
  number,
}: {
  warehouses?: () => Response
  pay?: () => Response
  warehouseId?: string | null
  outstanding?: string
  receivable?: () => Response
  number?: string
} = {}) {
  const api = stubApi({
    'GET /api/payments/receivables/i-1':
      receivable ??
      (() => json(200, { invoiceId: 'i-1', gross: '23.60', credited: '0.00', paid: '0.00', outstanding, currency: 'AZN' })),
    [`GET ${WAREHOUSES}`]: warehouses,
    [`POST ${PAYMENTS}`]: pay,
  })
  const paid = vi.fn()
  wrap(<PaymentDialog invoiceId="i-1" number={number} warehouseId={warehouseId} keys={new ActionKeys()} onPaid={paid} onClose={() => undefined} />)
  const dialog = await screen.findByRole('dialog', { name: 'Ödəniş qəbzi' })
  await waitFor(() => expect(dialog.querySelector('.dialog-summary')).not.toBeNull())
  await waitFor(() => expect(api.sent('GET', WAREHOUSES)).toHaveLength(1))
  // The answers are in: a field that is going to appear has appeared.
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 0))
  })
  return { api, dialog, paid }
}

const till = (dialog: HTMLElement) => within(dialog).queryByRole<HTMLSelectElement>('combobox', { name: 'Kassa' })
const method = (dialog: HTMLElement) => within(dialog).getByRole<HTMLSelectElement>('combobox', { name: 'Üsul' })
const amount = (dialog: HTMLElement) => within(dialog).getByRole<HTMLInputElement>('textbox', { name: 'Məbləğ' })
const pick = (select: HTMLElement, value: string) => fireEvent.change(select, { target: { value } })
const save = (dialog: HTMLElement) => fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))
const names = (select: HTMLSelectElement) => [...select.options].map((option) => option.textContent)

describe('the payment window', () => {
  it('offers cash, card and bank, and starts at cash', async () => {
    const { dialog } = await open()
    expect(names(method(dialog))).toEqual(['Nağd', 'Kart', 'Bank'])
    expect(method(dialog).value).toBe('cash')
  })

  it('says the change for cash, asks for it in no other method, and records the payment as before', async () => {
    const { api, dialog } = await open({ warehouses: () => json(200, []) })
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Alınan pul' }), { target: { value: '30' } })
    expect(within(dialog).getByRole('status').textContent).toMatch(/^Qaytarılacaq6,40\s₼$/)

    pick(method(dialog), 'bank')
    expect(within(dialog).queryByRole('textbox', { name: 'Alınan pul' })).toBeNull()

    pick(method(dialog), 'cash')
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Alınan pul' }), { target: { value: '100' } })
    save(dialog)
    await waitFor(() => expect(api.sent('POST', PAYMENTS)).toHaveLength(1))
    const body = api.sent('POST', PAYMENTS)[0].body
    expect(body).toMatchObject({ method: 'cash', amount: '23.60' })
    expect(Object.values(body as object)).not.toContain('100')
    expect(body).not.toHaveProperty('received')
  })

  // Decision 217: "12.500" is 12500 to one reader and 12,5 to another.
  it('records no payment for an amount that could be a thousand or a fraction, and says what to write', async () => {
    const { api, dialog } = await open()
    fireEvent.change(amount(dialog), { target: { value: '12.500' } })
    fireEvent.blur(amount(dialog))
    expect(amount(dialog).value).toBe('12.500')
    const said = az['record.amountMark'].replace('{typed}', '12.500').replace('{whole}', '12500').replace('{fraction}', '12,5')
    expect(within(dialog).getByRole('alert').textContent).toBe(said)

    save(dialog)
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 0))
    })
    expect(api.sent('POST', PAYMENTS)).toHaveLength(0)
    expect(document.activeElement).toBe(amount(dialog))

    fireEvent.change(amount(dialog), { target: { value: '12,50' } })
    expect(within(dialog).queryByRole('alert')).toBeNull()
    save(dialog)
    await waitFor(() => expect(api.sent('POST', PAYMENTS)).toHaveLength(1))
    expect(api.sent('POST', PAYMENTS)[0].body).toMatchObject({ amount: '12.50' })
  })

  it.each(['-59.00', '0.00'])('offers no amount when %s is still owed', async (outstanding) => {
    const { dialog } = await open({ outstanding })
    expect(amount(dialog).value).toBe('')
  })

  // Seen on the demo company: the refusal said "qalan 25,96 məbləğinin" with no currency (ERPCO-739).
  it('names what a retail invoice still owes with its currency', async () => {
    const code = 'payments.retail_buyer_full_amount_required'
    const { dialog } = await open({ pay: () => json(409, { title: 'Refused.', code, owed: '23.6' }) })
    save(dialog)
    await within(dialog).findByRole('alert')
    expect(within(dialog).getByRole('alert').textContent).toContain('qalan 23,60\u00a0₼ məbləğinin hamısını alın.')
  })

  // Decision 174: which invoice, what it owes now and what was typed.
  it.each([
    ['10.00', 'FS-7: ödənilməli qalıq 10,00\u00a0₼, siz 23,60\u00a0₼ yazmısınız. Ən çoxu 10,00\u00a0₼ qəbul edin.'],
    // Paid, or cleared by a credit note: the sentence says only that nothing is left.
    ['0.00', 'FS-7 üzrə ödənilməli qalıq yoxdur: pul qəbul etmək lazım deyil.'],
    // Freed again meanwhile: a figure above what was typed would contradict the refusal.
    ['23.60', az['refusal.payments.exceeds_outstanding']],
  ])('names the invoice when more was typed than it owes, %s by now', async (left, said) => {
    let outstanding = '23.60'
    const { dialog } = await open({
      number: 'FS-7',
      receivable: () => json(200, { invoiceId: 'i-1', gross: '23.60', credited: '0.00', paid: '0.00', outstanding, currency: 'AZN' }),
      pay: () => {
        outstanding = left
        return json(409, { title: 'Refused.', code: 'payments.exceeds_outstanding' })
      },
    })
    save(dialog)
    expect((await within(dialog).findByRole('alert')).textContent).toContain(said)
  })
})

// GH #1590: the button says Enter, so Enter saves in a window nobody has clicked into yet.
describe('Enter in a window just opened', () => {
  const press = (repeat = false) => fireEvent.keyDown(document.activeElement!, { key: 'Enter', repeat })

  it('saves once, with no field focused: a phone would open its keyboard', async () => {
    const { api, dialog } = await open()
    expect(document.activeElement).toBe(dialog.querySelector('form'))

    press()
    press()
    await waitFor(() => expect(api.sent('POST', PAYMENTS)).toHaveLength(1))
    expect(api.sent('POST', PAYMENTS)[0].body).toMatchObject({ amount: '23.60' })
  })

  it('does not save on a key still held from opening the window', async () => {
    const { api } = await open()
    press(true)
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 0))
    })
    expect(api.sent('POST', PAYMENTS)).toHaveLength(0)
  })
})

describe('the till', () => {
  it('lists the active warehouses, starts at the invoice shop and sends what is chosen', async () => {
    const { api, dialog, paid } = await open()
    expect(names(till(dialog)!)).toEqual(['Gənclik', 'Nərimanov'])
    expect(till(dialog)!.value).toBe('w-1')
    pick(till(dialog)!, 'w-2')
    save(dialog)
    await waitFor(() => expect(paid).toHaveBeenCalled())
    expect(api.sent('POST', PAYMENTS)[0].body).toMatchObject({ method: 'cash', warehouseId: 'w-2' })
  })

  it('is asked for a card too, and an untouched field sends the shop it shows', async () => {
    const { api, dialog, paid } = await open()
    pick(method(dialog), 'card')
    expect(till(dialog)!.value).toBe('w-1')
    save(dialog)
    await waitFor(() => expect(paid).toHaveBeenCalled())
    expect(api.sent('POST', PAYMENTS)[0].body).toMatchObject({ method: 'card', warehouseId: 'w-1' })
  })

  it('is neither shown nor sent for a bank payment, also when one was chosen before', async () => {
    const { api, dialog, paid } = await open()
    pick(till(dialog)!, 'w-2')
    pick(method(dialog), 'bank')
    expect(till(dialog)).toBeNull()
    save(dialog)
    await waitFor(() => expect(paid).toHaveBeenCalled())
    expect(api.sent('POST', PAYMENTS)[0].body).not.toHaveProperty('warehouseId')
  })

  it.each([
    ['one active warehouse', () => json(200, [TWO[0], TWO[2]])],
    ['no warehouse', () => json(200, [])],
    ['warehouses that are not the user\'s to read', () => json(403, { title: 'Forbidden' })],
  ])('is left out with %s', async (_name, warehouses) => {
    const { api, dialog, paid } = await open({ warehouses })
    expect(till(dialog)).toBeNull()
    save(dialog)
    await waitFor(() => expect(paid).toHaveBeenCalled())
    expect(api.sent('POST', PAYMENTS)[0].body).not.toHaveProperty('warehouseId')
  })

  it.each([['w-3'], [null]])('starts empty when the invoice shop is %s, and says under it that one is needed', async (warehouseId) => {
    const { api, dialog } = await open({ warehouseId, pay: refusal('payments.till_required') })
    expect(till(dialog)!.value).toBe('')
    expect(names(till(dialog)!)[0]).toBe('—')
    save(dialog)

    const text = await within(dialog).findByText('Pulu qəbul edən və ya verən kassanı seçin.')
    expect(api.sent('POST', PAYMENTS)[0].body).not.toHaveProperty('warehouseId')
    const field = till(dialog)!
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(field.getAttribute('aria-describedby')).toBe(text.id)
    await waitFor(() => expect(document.activeElement).toBe(field))
    expect(dialog.textContent).not.toContain('Ödəniş qeydə alınmadı')

    pick(field, 'w-2')
    expect(within(dialog).queryByText('Pulu qəbul edən və ya verən kassanı seçin.')).toBeNull()
  })

  it('is cleared and read again when the chosen one can no longer be used, and the next try has a key of its own', async () => {
    let list = [...TWO, shop('w-4', 'Yasamal')]
    let answer = refusal('payments.till_invalid')
    const { api, dialog, paid } = await open({ warehouses: () => json(200, list), pay: () => answer() })
    list = [TWO[1], shop('w-4', 'Yasamal')]
    save(dialog)
    await within(dialog).findByText('«Gənclik» kassasından burada istifadə etmək olmaz. Başqasını seçin.')
    expect(names(till(dialog)!)).toEqual(['—', 'Nərimanov', 'Yasamal'])
    expect(till(dialog)!.value).toBe('')

    answer = () => json(201, { id: 'pay-1' })
    pick(till(dialog)!, 'w-4')
    save(dialog)
    await waitFor(() => expect(paid).toHaveBeenCalled())
    const [first, second] = api.sent('POST', PAYMENTS)
    expect(second.body).toMatchObject({ warehouseId: 'w-4' })
    expect(second.key).not.toBe(first.key)
  })

  it('is cleared after such a refusal also when the list still has that till', async () => {
    const { dialog } = await open({ pay: refusal('payments.till_invalid') })
    pick(till(dialog)!, 'w-2')
    save(dialog)
    await within(dialog).findByText('«Nərimanov» kassasından burada istifadə etmək olmaz. Başqasını seçin.')
    expect(names(till(dialog)!)).toEqual(['—', 'Gənclik', 'Nərimanov'])
    expect(till(dialog)!.value).toBe('')
  })

  it('goes away when one is left, and the window then says why the payment was refused', async () => {
    let list = TWO
    const { dialog } = await open({ warehouses: () => json(200, list), pay: refusal('payments.till_invalid') })
    list = [TWO[1]]
    save(dialog)
    await within(dialog).findByText('Ödəniş qeydə alınmadı: Bu kassadan burada istifadə etmək olmaz. Başqasını seçin.')
    expect(till(dialog)).toBeNull()
  })
})

describe('a lost answer', () => {
  const owed = (paid: string, outstanding: string) => () =>
    json(200, { invoiceId: 'i-1', gross: '23.60', credited: '0.00', paid, outstanding, currency: 'AZN' })

  it.each([
    ['the network broke', () => { throw new TypeError('Failed to fetch') }],
    ['the server failed', () => json(500, { title: 'Boom' })],
  ])('says it is not known whether it was recorded when %s, reads the figures again and keeps the key', async (_name, lose) => {
    let figures = owed('0.00', '23.60')
    let answer: () => Response = () => {
      figures = owed('23.60', '0.00')
      return lose()
    }
    const { api, dialog, paid } = await open({ receivable: () => figures(), pay: () => answer() })
    save(dialog)
    await within(dialog).findByText(az['lost.checkFigures'])
    const said = within(dialog).getByRole('alert').textContent
    expect(said).toContain(az['lost.unknown'])
    expect(said).not.toContain('qeydə alınmadı')
    expect(dialog.querySelector('.dialog-summary-total')?.textContent).toContain('0,00')
    expect(dialog.querySelector('.dialog-summary-total')?.textContent).not.toContain('23,60')
    expect(amount(dialog).value).toBe('23,60')

    answer = () => json(201, { id: 'pay-1' })
    save(dialog)
    await waitFor(() => expect(paid).toHaveBeenCalled())
    const [first, second] = api.sent('POST', PAYMENTS)
    expect(second.key).toBe(first.key)
  })

  it('shows no old figures when they cannot be read again', async () => {
    let offline = false
    const { dialog } = await open({
      receivable: () => {
        if (offline) throw new TypeError('Failed to fetch')
        return owed('0.00', '23.60')()
      },
      pay: () => {
        offline = true
        throw new TypeError('Failed to fetch')
      },
    })
    save(dialog)
    await within(dialog).findByText(az['lost.checkList'])
    await waitFor(() => expect(dialog.querySelector('.dialog-summary')).toBeNull())
    expect(within(dialog).getByRole('alert').textContent).toContain(az['lost.unknown'])
  })
})

describe('a key another user already used', () => {
  it('says to check the list, not that the payment was not recorded', async () => {
    const { dialog, paid } = await open({ pay: () => json(409, { title: 'Used.', code: 'idempotency.key_used' }) })
    save(dialog)
    const shown = await within(dialog).findByRole('alert')
    expect(shown.textContent).toContain('Bu artıq qeydə alınmış ola bilər. Yenidən cəhd etməzdən əvvəl siyahını yoxlayın.')
    expect(shown.textContent).not.toContain('qeydə alınmadı')
    expect(paid).not.toHaveBeenCalled()
  })
})
