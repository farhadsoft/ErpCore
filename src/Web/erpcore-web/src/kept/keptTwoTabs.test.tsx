import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InvoiceForm } from '../documents/InvoiceForm'
import { json, stubApi } from '../documents/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'

/* ERPCO-1063: sign-out in one tab, while a sale is open in another, leaves nothing of that person on the device (decision 222). */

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

const onDevice = () =>
  Array.from({ length: localStorage.length }, (_, index) => localStorage.key(index)!).filter((key) =>
    key.startsWith('erpcore.kept.u-1.'),
  )

const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const type = (quantity: string) =>
  fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: quantity } })

/** A sale with a customer and a line, as this tab holds it. */
async function halfMadeSale() {
  stubApi()
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InvoiceForm id={null} onClose={() => undefined} />
    </IntlProvider>,
  )
  press('Anbar: siyahıdan seç')
  const dialog = await screen.findByRole('dialog', { name: 'Anbar: seçim' })
  fireEvent.doubleClick(await within(dialog).findByRole('row', { name: /Əsas anbar/ }))
  press(az['form.field.customer'])
  press('Məhsul 1')
  type('7')
  await waitFor(() => expect(onDevice()).toHaveLength(1))
}

/** The other tab: the same storage, its own forms. */
async function otherTabSignsOut() {
  vi.resetModules()
  const { forgetKept } = await import('./keptForm')
  forgetKept('u-1')
}

describe('a sale open in a second tab', () => {
  it('is not written back after sign-out in the first, and says it is not kept', async () => {
    await halfMadeSale()

    await otherTabSignsOut()
    expect(onDevice()).toEqual([])
    type('8')

    // It says why and what to do (decision 174), not only that the device did not take it.
    expect(await screen.findByText(az['kept.signedOut'])).toBeDefined()
    expect(screen.queryByText(az['kept.failed'])).toBeNull()
    expect(onDevice()).toEqual([])
  })

  it('is kept again once the app is loaded with that person signed in', async () => {
    await halfMadeSale()
    await otherTabSignsOut()
    type('8')
    expect(onDevice()).toEqual([])

    // The sign-in lands on a new load of the app, in whichever tab.
    const { AuthProvider } = await vi.importActual<typeof import('../auth/AuthProvider')>('../auth/AuthProvider')
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => json(200, { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: [] })),
    )
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <AuthProvider>
          <p>signed in</p>
        </AuthProvider>
      </IntlProvider>,
    )
    await screen.findByText('signed in')
    type('9')

    await waitFor(() => expect(onDevice()).toHaveLength(1))
    expect(screen.queryByText(az['kept.signedOut'])).toBeNull()
  })
})
