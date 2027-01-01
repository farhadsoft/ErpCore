import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { apiFetch } from '../auth/apiFetch'
import { SessionBar } from '../auth/SessionBar'
import az from '../locales/az.json'
import { resetUnsavedChanges, useUnsavedChanges } from '../unsaved'
import { keepEntry, keptEntries, keptText, type KeptEntry } from './store'

/* Decision 222: signing out takes away what a person kept on the device, also when nothing is asked. */

const entry = (id: string): KeptEntry => ({
  v: 1,
  id,
  at: new Date().toISOString(),
  kind: 'sale',
  who: '',
  count: 1,
  data: {},
  keys: [],
})
const kept = (owner: string) => keptEntries(keptText(owner)).map(({ id }) => id)

beforeEach(() => {
  localStorage.clear()
  resetUnsavedChanges()
})

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

function TypedForm() {
  useUnsavedChanges(true)
  return null
}

describe('sign-out', () => {
  it.each([false, true])('removes what this person kept and nothing of another person (asked: %s)', async (asked) => {
    const submit = vi.spyOn(HTMLFormElement.prototype, 'requestSubmit').mockImplementation(() => {})
    keepEntry('u-1.t-a', entry('one'))
    keepEntry('u-1.t-b', entry('two'))
    keepEntry('u-2.t-a', entry('theirs'))
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        {asked && <TypedForm />}
        <SessionBar
          user={{ userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: [] }}
          themeChoice="auto"
          onChooseTheme={() => {}}
        />
      </IntlProvider>,
    )

    fireEvent.click(screen.getByRole('button', { name: az['user.menu'].replace('{email}', 'a@example.com') }))
    fireEvent.click(await screen.findByRole('menuitem', { name: az['user.signOut'] }))

    if (asked) fireEvent.click(screen.getByRole('button', { name: az['form.leave.yes'] }))

    expect(submit).toHaveBeenCalledTimes(1)
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect([kept('u-1.t-a'), kept('u-1.t-b'), kept('u-2.t-a')]).toEqual([[], [], ['theirs']])
  })

  it('is not what a session that ran out does: everything stays', async () => {
    vi.stubGlobal('location', { ...window.location, assign: vi.fn(), reload: vi.fn() })
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 401 })))
    keepEntry('u-1.t-a', entry('one'))

    await expect(apiFetch('/api/sales/invoices')).rejects.toThrow()

    expect(kept('u-1.t-a')).toEqual(['one'])
  })
})
