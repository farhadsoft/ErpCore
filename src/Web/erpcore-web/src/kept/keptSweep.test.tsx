import { cleanup, render } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from '../App'
import { LocaleProvider } from '../i18n/LocaleProvider'
import en from '../locales/en.json'

/* ERPCO-1055: the 30 days hold for everybody who kept something on the device, not only for who is signed in. */

vi.mock('../auth/AuthProvider', () => ({
  // Nobody signed in: the app shows its sign-in wait and nothing of it asks for what was kept.
  AuthProvider: () => null,
  useAuth: () => ({ user: null }),
}))

const stored = (days: number) =>
  JSON.stringify({
    v: 1,
    id: 'x',
    at: new Date(Date.now() - days * 86_400_000).toISOString(),
    kind: 'sale',
    who: 'Customer',
    count: 1,
    data: {},
    keys: [],
  })

beforeEach(() => {
  localStorage.clear()
})

afterEach(() => {
  cleanup()
})

describe('opening the app', () => {
  it('takes away what is over 30 days old, whoever kept it, and nothing else', () => {
    localStorage.setItem('erpcore.kept.u-1.t-a.old', stored(31))
    localStorage.setItem('erpcore.kept.u-2.t-b.old', stored(400))
    localStorage.setItem('erpcore.kept.u-1.t-a.fresh', stored(29))
    localStorage.setItem('erpcore.kept.u-2.t-b.unreadable', 'not an entry')
    localStorage.setItem('erpcore.other', stored(31))

    render(
      <LocaleProvider initialLocale="en" initialMessages={en}>
        <App />
      </LocaleProvider>,
    )

    expect(Object.keys(localStorage).sort()).toEqual([
      'erpcore.kept.u-1.t-a.fresh',
      'erpcore.kept.u-2.t-b.unreadable',
      'erpcore.other',
    ])
  })
})
