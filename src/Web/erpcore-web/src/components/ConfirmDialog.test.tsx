// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { wrap } from '../documents/testing'
import { MarkConfirm } from '../journal/MarkConfirm'
import { PostConfirm } from '../journal/PostConfirm'
import az from '../locales/az.json'

const dialog = () => screen.getByRole('alertdialog')
const answer = (name: string) => within(dialog()).getByRole('button', { name })
const focused = () => document.activeElement as HTMLElement
const holds = () => waitFor(() => expect(dialog().contains(document.activeElement)).toBe(true))
const press = (key: string) => {
  fireEvent.keyDown(focused(), { key })
  fireEvent.keyUp(focused(), { key })
}

/** A button that asks, as a toolbar does: what had the focus is what must get it back. */
function Asking({ kind, onConfirm }: { kind: 'post' | 'mark'; onConfirm: () => void }) {
  const [asking, setAsking] = useState(false)
  const details = [['Sənəd', 'INV-1']] as const
  const answers = {
    onConfirm: () => {
      onConfirm()
      setAsking(false)
    },
    onCancel: () => setAsking(false),
  }
  return (
    <>
      <button type="button" onClick={() => setAsking(true)}>
        ask
      </button>
      {asking &&
        (kind === 'post' ? (
          <PostConfirm details={[...details]} consequence="journal.post.confirm" {...answers} />
        ) : (
          <MarkConfirm details={[...details]} {...answers} />
        ))}
    </>
  )
}

function ask(kind: 'post' | 'mark') {
  const onConfirm = vi.fn()
  wrap(<Asking kind={kind} onConfirm={onConfirm} />)
  const opener = screen.getByRole('button', { name: 'ask' })
  opener.focus()
  fireEvent.click(opener)
  return { opener, onConfirm }
}

describe('the confirm dialog (ERPCO-270)', () => {
  afterEach(cleanup)

  it('does not post on Enter: "Xeyr" holds the focus', async () => {
    const { onConfirm } = ask('post')
    await holds()
    const safe = focused() === answer(az['journal.confirm.no'])

    press('Enter')

    expect(onConfirm).not.toHaveBeenCalled()
    expect(safe).toBe(true)
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
  })

  it('marks for deletion on Enter, which can be undone', async () => {
    const { onConfirm } = ask('mark')
    await holds()
    expect(focused()).toBe(answer(az['journal.confirm.yes']))

    press('Enter')

    expect(onConfirm).toHaveBeenCalledTimes(1)
  })

  it.each(['post', 'mark'] as const)('closes on Escape without a yes and gives the focus back (%s)', async (kind) => {
    const { opener, onConfirm } = ask(kind)
    await holds()

    press('Escape')

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    await waitFor(() => expect(document.activeElement).toBe(opener))
    expect(onConfirm).not.toHaveBeenCalled()
  })

  it('keeps the Tab key inside', async () => {
    ask('post')
    await holds()

    for (let step = 0; step < 3; step++) {
      press('Tab')
      expect(dialog().contains(document.activeElement)).toBe(true)
    }
  })

  it('is described by the document it asks about and what follows', async () => {
    ask('post')
    const described = dialog()
      .getAttribute('aria-describedby')!
      .split(' ')
      .map((id) => document.getElementById(id)!.textContent)
      .join(' ')

    expect(described).toContain('INV-1')
    expect(described).toContain(az['journal.post.confirm'])
  })
})
