import { cleanup, render } from '@testing-library/react'
import { useLayoutEffect } from 'react'
import { afterEach, expect, it, vi } from 'vitest'
import { useShellKey } from './shellKeys'

afterEach(cleanup)

it('hears a key pressed the moment the screen appears', () => {
  const handled = vi.fn(() => true)
  function Screen() {
    useShellKey(handled)
    return <p>form</p>
  }
  // A parent's layout effect runs after the screen's own and before any passive effect: the screen is there, React is not done yet.
  function Opened() {
    useLayoutEffect(() => {
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', cancelable: true }))
    }, [])
    return <Screen />
  }

  render(<Opened />)

  expect(handled).toHaveBeenCalledTimes(1)
})
