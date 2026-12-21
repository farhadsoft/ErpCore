// @vitest-environment jsdom
import { cleanup, fireEvent, screen } from '@testing-library/react'
import { Dialog, Modal, ModalOverlay } from 'react-aria-components'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { LookupField } from './LookupField'
import { wrap } from './testing'

const search = () => Promise.resolve([{ id: 'w-1', label: 'Main', cells: ['Main'] }])

describe('a reference field inside a pop-up (ERPCO-270)', () => {
  afterEach(cleanup)

  it('closes only its list on Escape, and the pop-up on the next one', async () => {
    const close = vi.fn()
    wrap(
      <ModalOverlay isOpen onOpenChange={(open) => !open && close()}>
        <Modal>
          <Dialog aria-label="pop-up">
            <LookupField ariaLabel="Anbar" value="" label="" columns={['Ad']} search={search} onChange={() => undefined} />
          </Dialog>
        </Modal>
      </ModalOverlay>,
    )
    const field = screen.getByRole('combobox', { name: 'Anbar' })
    field.focus()
    fireEvent.change(field, { target: { value: 'Ma' } })
    await screen.findByRole('option', { name: 'Main' })

    fireEvent.keyDown(field, { key: 'Escape' })

    expect(screen.queryByRole('option')).toBeNull()
    expect(close).not.toHaveBeenCalled()

    fireEvent.keyDown(field, { key: 'Escape' })

    expect(close).toHaveBeenCalledTimes(1)
  })
})
