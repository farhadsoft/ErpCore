import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { useState } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { DocumentDialog } from './DocumentDialog'

afterEach(cleanup)

function Harness({ onSubmit, disabled = false }: { onSubmit: () => void; disabled?: boolean }) {
  const [open, setOpen] = useState(false)
  return (
    <IntlProvider locale="en" messages={en}>
      <button type="button" onClick={() => setOpen(true)}>
        Open
      </button>
      {open && (
        <DocumentDialog title="Payment" onClose={() => setOpen(false)}>
          <form
            onSubmit={(event) => {
              event.preventDefault()
              onSubmit()
            }}
          >
            <select aria-label="Method">
              <option>Bank</option>
            </select>
            <input type="checkbox" aria-label="Flag" />
            <div className="modal-actions">
              <button type="submit" disabled={disabled}>
                Save
              </button>
            </div>
          </form>
        </DocumentDialog>
      )}
    </IntlProvider>
  )
}

function open(onSubmit = vi.fn(), disabled = false) {
  render(<Harness onSubmit={onSubmit} disabled={disabled} />)
  const opener = screen.getByRole('button', { name: 'Open' })
  opener.focus()
  fireEvent.click(opener)
  return { opener, onSubmit, dialog: screen.getByRole('dialog', { name: 'Payment' }) }
}

describe('the small dialog frame (ERPCO-336)', () => {
  it.each([
    ['the close button', () => fireEvent.click(screen.getByRole('button', { name: 'Close (Esc)' }))],
    ['Esc', () => fireEvent.keyDown(document.activeElement!, { key: 'Escape' })],
  ])('keeps the focus inside, closes by %s and gives the focus back', async (_, close) => {
    const { opener, dialog } = open()
    await waitFor(() => expect(dialog.contains(document.activeElement)).toBe(true))

    close()

    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(opener))
  })

  it.each(['Method', 'Flag'])('presses the main button on Enter in %s, which does not submit by itself', (name) => {
    const { onSubmit } = open()
    fireEvent.keyDown(screen.getByLabelText(name), { key: 'Enter' })
    expect(onSubmit).toHaveBeenCalledTimes(1)
  })

  it('does nothing for a held Enter, or when the main button is off', () => {
    const { onSubmit } = open()
    expect(fireEvent.keyDown(screen.getByLabelText('Method'), { key: 'Enter', repeat: true })).toBe(false)
    expect(onSubmit).not.toHaveBeenCalled()
    cleanup()

    const off = open(vi.fn(), true)
    fireEvent.keyDown(screen.getByLabelText('Method'), { key: 'Enter' })
    expect(off.onSubmit).not.toHaveBeenCalled()
  })
})
