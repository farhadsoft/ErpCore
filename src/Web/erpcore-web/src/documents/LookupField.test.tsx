// @vitest-environment jsdom
import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { useState } from 'react'
import { Dialog, Modal, ModalOverlay } from 'react-aria-components'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { matchesSearch } from './foldSearch'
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

const SHOPS = [
  { id: 'w-1', label: 'Mağaza 1', cells: ['A-1', 'Mağaza 1'] },
  { id: 'w-10', label: 'Mağaza 10', cells: ['A-10', 'Mağaza 10'] },
]

const shops = (query: string) =>
  Promise.resolve(SHOPS.filter((row) => row.cells.some((cell) => cell.toLowerCase().includes(query.toLowerCase()))))

function Shop({ onChoice, freeText }: { onChoice: (id: string, left?: boolean) => void; freeText?: boolean }) {
  const [chosen, setChosen] = useState({ id: '', label: '' })
  return (
    <form>
      <LookupField
        ariaLabel="Anbar"
        value={chosen.id}
        label={chosen.label}
        freeText={freeText}
        columns={['Kod', 'Ad']}
        search={shops}
        onChange={(id, label, _row, left) => {
          setChosen({ id, label })
          if (id) onChoice(id, left)
        }}
      />
      <button type="button">Təsdiqlə</button>
    </form>
  )
}

/** Types into the box; `answered` waits for the quick list, without it the box is left before the search has run. */
async function type(text: string, answered = true) {
  const field = screen.getByRole<HTMLInputElement>('combobox', { name: 'Anbar' })
  act(() => field.focus())
  fireEvent.change(field, { target: { value: text } })
  if (answered) await screen.findAllByRole('option')
  return field
}

const leave = () => act(() => screen.getByRole('button', { name: 'Təsdiqlə' }).focus())

describe('text typed in a reference field and not clicked in the list (GH #913)', () => {
  afterEach(cleanup)

  const setup = (freeText?: boolean) => {
    const chose = vi.fn()
    wrap(<Shop onChoice={chose} freeText={freeText} />)
    return chose
  }

  it('drops the typed text on the Escape after the list, and says nothing as the same key leaves the box', async () => {
    const chose = vi.fn()
    // As in a document's line table: an Escape the box leaves alone moves the focus on, within the same key press.
    wrap(
      <div onKeyDown={(event) => event.key === 'Escape' && screen.getByRole('button', { name: 'Təsdiqlə' }).focus()}>
        <Shop onChoice={chose} />
      </div>,
    )
    const field = await type('mağ')
    fireEvent.keyDown(field, { key: 'Escape' })
    expect(screen.queryByRole('option')).toBeNull()
    expect(field.value).toBe('mağ')

    fireEvent.keyDown(field, { key: 'Escape' })

    expect(field.value).toBe('')
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Təsdiqlə' }))
    expect(screen.queryByText(/Seçilməyib/)).toBeNull()
    expect(chose).not.toHaveBeenCalled()
  })

  it('takes the entry whose whole code was typed', async () => {
    const chose = setup()
    const field = await type('a-10')

    leave()

    expect(chose).toHaveBeenCalledWith('w-10', true)
    expect(field.value).toBe('Mağaza 10')
  })

  it('takes the entry whose whole name was typed, among longer ones', async () => {
    const chose = setup()
    const field = await type('mağaza 1')

    leave()

    await waitFor(() => expect(field.value).toBe('Mağaza 1'))
    expect(chose).toHaveBeenCalledWith('w-1', true)
  })

  it('takes it also when the box is left before the search answered', async () => {
    const chose = setup()
    const field = await type('Mağaza 10', false)

    leave()

    await waitFor(() => expect(field.value).toBe('Mağaza 10'))
    expect(chose).toHaveBeenCalledWith('w-10', true)
  })

  it('takes it on Enter and keeps the form from being sent', async () => {
    const chose = setup()
    const field = await type('Mağaza 1')

    const kept = !fireEvent.keyDown(field, { key: 'Enter' })

    expect(kept).toBe(true)
    await waitFor(() => expect(chose).toHaveBeenCalledWith('w-1', false))
  })

  it.each([
    ['two entries match', 'Mağ'],
    ['nothing matches', 'Anbar 9'],
    // An inactive "Mağaza 1" is not listed: its name must not take "Mağaza 10" in its place.
    ['only a part of the one name found matches', '10'],
  ])('leaves no filled box when %s, and says so under it', async (_case, text) => {
    const chose = setup()
    const field = await type(text, false)

    leave()

    await screen.findByText(`Seçilməyib: “${text}”. Siyahıdan seçin.`)
    expect(chose).not.toHaveBeenCalled()
    expect(field.value).toBe('')
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(field.getAttribute('aria-describedby')).toBe(screen.getByText(/Seçilməyib/).id)

    // Back in the box the typed text is there to correct, and typing takes the note away.
    act(() => field.focus())
    expect(field.value).toBe(text)
    fireEvent.change(field, { target: { value: `${text} ` } })
    expect(screen.queryByText(/Seçilməyib/)).toBeNull()
  })

  it.each([
    ['Ctrl+Enter', { key: 'Enter', ctrlKey: true }],
    ['Ctrl+S', { key: 's', ctrlKey: true }],
    ['⌘S', { key: 's', metaKey: true }],
  ])('claims %s until the typed text is taken, so the form is not saved without it', async (_case, key) => {
    const chose = setup()
    const field = await type('Mağaza 1', false)

    const kept = !fireEvent.keyDown(field, key)

    expect(kept).toBe(true)
    await waitFor(() => expect(chose).toHaveBeenCalledWith('w-1', false))
    expect(fireEvent.keyDown(field, key)).toBe(true)
  })

  it('drops an answer that arrives after more was typed', async () => {
    const chose = setup()
    const field = await type('Mağaza 1', false)

    leave()
    act(() => field.focus())
    fireEvent.change(field, { target: { value: 'Mağ' } })
    await act(async () => {})

    expect(chose).not.toHaveBeenCalled()
    expect(field.value).toBe('Mağ')
    expect(screen.queryByText(/Seçilməyib/)).toBeNull()
  })

  it('says nothing about a box that was emptied', async () => {
    setup()
    const field = await type('Mağ')
    fireEvent.change(field, { target: { value: '' } })

    leave()

    expect(screen.queryByText(/Seçilməyib/)).toBeNull()
  })

  it('leaves the choice to the selection window that was opened', async () => {
    const chose = setup()
    const field = await type('Mağaza 1')

    fireEvent.keyDown(field, { key: 'F4' })

    await screen.findByRole('dialog')
    expect(chose).not.toHaveBeenCalled()
    expect(screen.queryByText(/Seçilməyib/)).toBeNull()
  })

  it('leaves a free-text filter as it was typed', async () => {
    const chose = setup(true)
    const field = await type('10')

    leave()

    expect(field.value).toBe('10')
    expect(chose).not.toHaveBeenCalled()
    expect(screen.queryByText(/Seçilməyib/)).toBeNull()
  })
})

describe('Enter takes the row the list highlights while typing (ERPCO-752)', () => {
  afterEach(cleanup)

  const row = (id: string, name: string) => ({ id, label: name, cells: [name] })
  // What a search answers: everything that holds the text, in the order given, up to the limit asked for.
  const listing = (rows: ReturnType<typeof row>[]) => (query: string, limit: number) =>
    Promise.resolve(rows.filter((one) => one.label.toLowerCase().includes(query.toLowerCase())).slice(0, limit))

  // What the server answers since ERPCO-1020: everything that has each typed word, in any order.
  const worded = (rows: ReturnType<typeof row>[]) => (query: string, limit: number) =>
    Promise.resolve(rows.filter((one) => matchesSearch(one.label, query)).slice(0, limit))

  async function typed(rows: ReturnType<typeof row>[], text: string, freeText?: boolean, found = listing) {
    const change = vi.fn()
    wrap(
      <LookupField ariaLabel="Anbar" value="" label="" columns={['Ad']} freeText={freeText} search={found(rows)} onChange={change} />,
    )
    const field = screen.getByRole<HTMLInputElement>('combobox', { name: 'Anbar' })
    act(() => field.focus())
    fireEvent.change(field, { target: { value: text } })
    await screen.findAllByRole('option')
    return { field, change }
  }
  const highlighted = () => screen.queryByRole('option', { selected: true })?.textContent
  const chosen = (change: ReturnType<typeof vi.fn>) => waitFor(() => expect(change).toHaveBeenCalled()).then(() => change.mock.calls.at(-1)?.[0])

  it('takes the only row a part of a name finds', async () => {
    const { field, change } = await typed([row('w-1', '28 May küçəsində mağaza')], '28 May')

    expect(highlighted()).toBe('28 May küçəsində mağaza')
    fireEvent.keyDown(field, { key: 'Enter' })

    expect(await chosen(change)).toBe('w-1')
  })

  it('highlights the whole name that was typed, not the row listed first', async () => {
    const { field, change } = await typed([row('w-10', 'Mağaza 10'), row('w-1', 'Mağaza 1')], 'Mağaza 1')

    expect(highlighted()).toBe('Mağaza 1')
    fireEvent.keyDown(field, { key: 'Enter' })

    expect(await chosen(change)).toBe('w-1')
  })

  const many = [...Array.from({ length: 10 }, (_, n) => row(`x-${n}`, `Mağaza 1${n}`)), row('w-1', 'Mağaza 1')]

  it('takes the typed entry also when a full list does not show it (GH #913)', async () => {
    const { field, change } = await typed(many, 'Mağaza 1')

    fireEvent.keyDown(field, { key: 'Enter' })

    expect(await chosen(change)).toBe('w-1')
  })

  it('shows and highlights the typed entry a full list left out, and Enter takes that row (GH #1462)', async () => {
    const { field, change } = await typed(many, 'Mağaza 1')

    expect(highlighted()).toBe('Mağaza 1')
    expect(screen.getAllByRole('option')).toHaveLength(10)
    fireEvent.keyDown(field, { key: 'Enter' })

    // At once: what is highlighted is taken, nothing is looked up again.
    expect(change.mock.calls.at(-1)?.[0]).toBe('w-1')
  })

  it.each([
    ['listed', 0],
    ['left out of a full list', 9],
  ])('takes the name with the words as typed, %s, not an older one that only has each of them (ERPCO-1020)', async (_where, more) => {
    const others = Array.from({ length: 1 + more }, (_, n) => row(`x-${n}`, `Boya ağ 1${n} l`))
    const { field, change } = await typed([...others, row('b-1', 'Boya 1 l')], 'boya 1', false, worded)

    expect(highlighted()).toBe('Boya 1 l')
    fireEvent.keyDown(field, { key: 'Enter' })

    expect(change.mock.calls.at(-1)?.[0]).toBe('b-1')
  })

  it('takes the highlighted row of a full list when no entry has the typed name', async () => {
    const { field, change } = await typed(many.slice(0, 10), 'Mağaza')

    expect(highlighted()).toBe('Mağaza 10')
    fireEvent.keyDown(field, { key: 'Enter' })

    expect(change.mock.calls.at(-1)?.[0]).toBe('x-0')
  })

  it('still lists the rows when the look for the typed entry fails', async () => {
    const search = (_query: string, limit: number) =>
      limit > 10 ? Promise.reject(new Error('offline')) : Promise.resolve(many.slice(0, 10))
    wrap(<LookupField ariaLabel="Anbar" value="" label="" columns={['Ad']} search={search} onChange={vi.fn()} />)

    await type('Mağaza 1')

    expect(highlighted()).toBe('Mağaza 10')
  })

  it('highlights the upper of two entries with the typed name, not a longer name above them (GH #1462)', async () => {
    const { field, change } = await typed([row('w-10', 'Mağaza 10'), row('w-1', 'Mağaza 1'), row('w-2', 'Mağaza 1')], 'Mağaza 1')

    expect(highlighted()).toBe('Mağaza 1')
    fireEvent.keyDown(field, { key: 'Enter' })

    expect(await chosen(change)).toBe('w-1')
  })

  it('takes the row the arrows moved to, on a full list too', async () => {
    const { field, change } = await typed(many, 'Mağaza 1')

    fireEvent.keyDown(field, { key: 'ArrowDown' })
    fireEvent.keyDown(field, { key: 'Enter' })

    expect(await chosen(change)).toBe('x-0')
  })

  // The server folds the letters of Azerbaijani (decision 179): "seki" lists Şəki and Seki alike.
  const folding = (rows: ReturnType<typeof row>[]) => () => Promise.resolve(rows)

  it.each([
    ['the name typed with its own letters', 'Seki', [row('w-s', 'Şəki'), row('w-p', 'Seki')], 'Seki'],
    ['the only name that reads so without the letters', 'seki', [row('w-1', 'Şəki 2'), row('w-s', 'Şəki')], 'Şəki'],
    ['the first row when two names read alike', 'seki', [row('w-s', 'Şəki'), row('w-e', 'Şeki')], 'Şəki'],
  ])('highlights %s', async (_case, text, rows, lit) => {
    wrap(<LookupField ariaLabel="Anbar" value="" label="" columns={['Ad']} search={folding(rows)} onChange={vi.fn()} />)
    const field = screen.getByRole<HTMLInputElement>('combobox', { name: 'Anbar' })
    act(() => field.focus())
    fireEvent.change(field, { target: { value: text } })
    await screen.findAllByRole('option')

    expect(highlighted()).toBe(lit)
  })

  it('takes neither of two names that read alike when the box is left', async () => {
    const change = vi.fn()
    wrap(
      <form>
        <LookupField ariaLabel="Anbar" value="" label="" columns={['Ad']} search={folding([row('w-s', 'Şəki'), row('w-e', 'Şeki')])} onChange={change} />
        <button type="button">Təsdiqlə</button>
      </form>,
    )
    await type('seki')

    leave()

    expect(await screen.findByText(/Seçilməyib/)).toBeTruthy()
    expect(change.mock.calls.filter(([id]) => id)).toEqual([])
  })

  // 100 rows are a full page: the Seki with these very letters may be among those not fetched.
  it('takes no name that only reads alike out of a full page', async () => {
    const change = vi.fn()
    const rows = [...Array.from({ length: 99 }, (_, n) => row(`x-${n}`, `Şəki ${n}`)), row('w-s', 'Şəki')]
    wrap(
      <form>
        <LookupField ariaLabel="Anbar" value="" label="" columns={['Ad']} search={folding(rows)} onChange={change} />
        <button type="button">Təsdiqlə</button>
      </form>,
    )
    await type('seki')

    leave()

    expect(await screen.findByText(/Seçilməyib/)).toBeTruthy()
    expect(change.mock.calls.filter(([id]) => id)).toEqual([])
  })

  it('highlights nothing in a box whose text is itself the value', async () => {
    const { field, change } = await typed([row('w-1', 'Mağaza 1')], 'Mağ', true)

    expect(highlighted()).toBeUndefined()
    fireEvent.keyDown(field, { key: 'Enter' })

    expect(change).not.toHaveBeenCalled()
  })
})
