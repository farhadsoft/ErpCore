// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { wrap } from '../documents/testing'
import az from '../locales/az.json'
import { SelectionDialog, type SelectionRow } from './SelectionDialog'

const rows: SelectionRow[] = [
  { id: '1', label: 'Alfa MMC', cells: ['Alfa MMC', '1000000001'] },
  { id: '2', label: 'Beta MMC', cells: ['Beta MMC', '1000000002'] },
]
const search = () => Promise.resolve(rows)

const dialog = () => screen.getByRole('dialog')
const box = () => screen.getByRole<HTMLInputElement>('textbox', { name: az['select.search'] })
const focused = () => document.activeElement as HTMLElement
const press = (key: string) => {
  fireEvent.keyDown(focused(), { key })
  fireEvent.keyUp(focused(), { key })
}

/** A field's button that opens the window, inside a form that must not hear the window's events. */
function Field({ creatable, onChoose, onSubmit }: { creatable: boolean; onChoose: (row: SelectionRow) => void; onSubmit: () => void }) {
  const [open, setOpen] = useState(false)
  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        onSubmit()
      }}
    >
      <button type="button" onClick={() => setOpen(true)}>
        open
      </button>
      {open && (
        <SelectionDialog
          title="Müştəri"
          columns={['Ad', 'VÖEN']}
          search={search}
          initialQuery=""
          createForm={
            creatable
              ? () => (
                  <form aria-label="new">
                    <input aria-label="new name" />
                  </form>
                )
              : undefined
          }
          onChoose={(row) => {
            onChoose(row)
            setOpen(false)
          }}
          onClose={() => setOpen(false)}
        />
      )}
    </form>
  )
}

async function open(creatable = true) {
  const onChoose = vi.fn()
  const onSubmit = vi.fn()
  wrap(<Field creatable={creatable} onChoose={onChoose} onSubmit={onSubmit} />)
  const opener = screen.getByRole('button', { name: 'open' })
  opener.focus()
  fireEvent.click(opener)
  await screen.findByRole('row', { name: /Alfa MMC/ })
  await waitFor(() => expect(focused()).toBe(box()))
  return { opener, onChoose, onSubmit }
}

describe('the selection window (ERPCO-270)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('highlights the row with the words as typed, not an older one that only has each of them (ERPCO-1020)', async () => {
    const paints: SelectionRow[] = [
      { id: '10', label: 'Boya ağ 10 l', cells: ['Boya ağ 10 l'] },
      { id: '1', label: 'Boya 1 l', cells: ['Boya 1 l'] },
    ]
    const onChoose = vi.fn()
    wrap(
      <SelectionDialog title="Mal" columns={['Ad']} search={() => Promise.resolve(paints)} initialQuery="boya 1" onChoose={onChoose} onClose={() => undefined} />,
    )
    await screen.findByRole('row', { name: /Boya 1 l/ })

    fireEvent.keyDown(box(), { key: 'Enter' })

    expect(onChoose).toHaveBeenCalledWith(paints[1])
  })

  it('starts in the search box; the arrows and Enter choose a row', async () => {
    const { opener, onChoose } = await open()
    // The server's searches refuse a longer text, so the box stops the typing there (ERPCO-1064).
    expect(box().maxLength).toBe(200)

    press('ArrowDown')
    press('Enter')

    expect(onChoose).toHaveBeenCalledWith(rows[1])
    await waitFor(() => expect(document.activeElement).toBe(opener))
  })

  const screenIs = (phone: boolean) =>
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)' && phone,
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))

  it('chooses a row on one tap on a phone (ERPCO-993)', async () => {
    screenIs(true)
    const { onChoose } = await open()

    fireEvent.click(screen.getByRole('row', { name: /Beta MMC/ }))

    expect(onChoose).toHaveBeenCalledWith(rows[1])
  })

  it('only marks a row on one click on a computer (ERPCO-993)', async () => {
    screenIs(false)
    const { onChoose } = await open()

    fireEvent.click(screen.getByRole('row', { name: /Beta MMC/ }))

    expect(onChoose).not.toHaveBeenCalled()
    fireEvent.doubleClick(screen.getByRole('row', { name: /Beta MMC/ }))
    expect(onChoose).toHaveBeenCalledWith(rows[1])
  })

  it('closes on Escape without a choice and gives the focus back', async () => {
    const { opener, onChoose } = await open()

    press('Escape')

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    await waitFor(() => expect(document.activeElement).toBe(opener))
    expect(onChoose).not.toHaveBeenCalled()
  })

  it('opens the new-record form on Ins, keeps the focus inside, and comes back to the search box', async () => {
    const { onSubmit } = await open()

    press('Insert')

    await waitFor(() => expect(focused()).toBe(screen.getByRole('textbox', { name: 'new name' })))
    fireEvent.submit(screen.getByRole('form', { name: 'new' }))
    expect(onSubmit).not.toHaveBeenCalled()

    fireEvent.click(within(dialog()).getByRole('button', { name: az['journal.confirm.cancel'] }))
    await waitFor(() => expect(focused()).toBe(box()))
  })

  it('offers no new record, and no Ins, where nothing can be created', async () => {
    await open(false)

    press('Insert')

    expect(box()).toBeTruthy()
    expect(within(dialog()).queryByRole('button', { name: new RegExp(az['select.create']) })).toBeNull()
    expect(dialog().querySelector('.selection-hints')!.textContent).not.toContain('Ins')
  })

  it('keeps the Tab key inside', async () => {
    await open()

    for (let step = 0; step < 8; step++) {
      press('Tab')
      expect(dialog().contains(document.activeElement)).toBe(true)
    }
  })

  it('says how many it found', async () => {
    await open()

    expect(within(dialog()).getByRole('status').textContent).toContain('2')
  })
})
