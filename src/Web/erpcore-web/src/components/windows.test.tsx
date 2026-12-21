import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { LocaleProvider } from '../i18n/LocaleProvider'
import en from '../locales/en.json'
import { useGrowingList, useJournal, type JournalPage } from '../journal/useJournal'
import { ConfirmDialog } from './ConfirmDialog'
import { useShellKey } from './shellKeys'
import { WindowPane } from './WindowPane'

/*
 * GH #477: what a window does for the screen in it while it is not shown, and when it is shown again.
 */

afterEach(cleanup)

const inWindow = (shown: boolean, child: React.ReactNode) => (
  <LocaleProvider initialLocale="en" initialMessages={en}>
    <WindowPane windowKey="test" shown={shown}>
      {child}
    </WindowPane>
  </LocaleProvider>
)

describe('a journal in a window', () => {
  it('reads its rows again when the window is shown again, keeping them on screen meanwhile', async () => {
    let rows = ['old']
    let release = () => {}
    const load = vi.fn(async (): Promise<JournalPage<string>> => {
      const answer = rows
      if (answer[0] === 'new') await new Promise<void>((resolve) => (release = resolve))
      return { rows: answer, next: null }
    })
    function Journal() {
      const journal = useJournal('key', load, 'journal.forbidden')
      return <p>{journal.loading ? 'loading' : journal.rows.join()}</p>
    }
    const view = render(inWindow(true, <Journal />))
    await screen.findByText('old')

    rows = ['new']
    view.rerender(inWindow(false, <Journal />))
    expect(load).toHaveBeenCalledTimes(1)

    view.rerender(inWindow(true, <Journal />))
    expect(load).toHaveBeenCalledTimes(2)
    expect(screen.getByText('old')).toBeTruthy()

    await act(async () => release())
    expect(screen.getByText('new')).toBeTruthy()
  })

  it('comes back as long as it was when more rows had been loaded', async () => {
    let first = 'a'
    const load = async (cursor: string | null): Promise<JournalPage<string>> =>
      cursor === null ? { rows: [first], next: 'more' } : { rows: ['b'], next: null }
    let loadMore = () => {}
    function List() {
      const list = useGrowingList('key', load, 'journal.forbidden')
      loadMore = list.loadMore
      return <p>{list.rows.join()}</p>
    }
    const view = render(inWindow(true, <List />))
    await screen.findByText('a')
    act(() => loadMore())
    await screen.findByText('a,b')

    first = 'z'
    view.rerender(inWindow(false, <List />))
    view.rerender(inWindow(true, <List />))

    await waitFor(() => expect(screen.getByText('z,b')).toBeTruthy())
  })
})

describe('a question in a window', () => {
  const question = <ConfirmDialog title="Sure?" cancelLabel="No" onCancel={() => {}} />

  it('waits until its window is shown, so it never covers another screen', () => {
    const view = render(inWindow(false, question))
    expect(screen.queryByRole('alertdialog')).toBeNull()

    view.rerender(inWindow(true, question))

    expect(screen.getByRole('alertdialog')).toBeTruthy()
  })
})

describe('shortcuts and windows', () => {
  it('are not muted by a panel left open in a hidden window', () => {
    const handled = vi.fn(() => true)
    function Listener() {
      useShellKey(handled)
      return null
    }
    render(
      <>
        <WindowPane windowKey="behind" shown={false}>
          <div role="dialog" aria-label="columns" />
        </WindowPane>
        <WindowPane windowKey="front" shown>
          <Listener />
        </WindowPane>
      </>,
    )

    fireEvent.keyDown(window, { key: 'Insert' })

    expect(handled).toHaveBeenCalledTimes(1)
  })
})
