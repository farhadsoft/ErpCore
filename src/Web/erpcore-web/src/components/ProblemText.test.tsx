import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { ProblemText } from './ProblemText'
import { ScreenLinkContext } from './screenLinks'

const show = (go: (() => void) | null) =>
  render(
    <IntlProvider locale="en" messages={en}>
      <ScreenLinkContext.Provider value={() => go}>
        <ProblemText said={{ text: 'No tax ID.', screen: 'settings.company' }} />
      </ScreenLinkContext.Provider>
    </IntlProvider>,
  )

describe('a refusal fixed on a settings screen', () => {
  afterEach(cleanup)

  it('leads there a member who has the screen', () => {
    const go = vi.fn()
    show(go)

    fireEvent.click(screen.getByRole('button', { name: 'Open company settings' }))

    expect(go).toHaveBeenCalledOnce()
  })

  it('offers no way to a member who has not', () => {
    show(null)

    expect(screen.queryByRole('button')).toBeNull()
  })
})
