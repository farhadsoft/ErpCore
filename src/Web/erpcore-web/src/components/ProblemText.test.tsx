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

describe('a refusal with a list of lines, inside a paragraph (GH #1523)', () => {
  afterEach(() => {
    cleanup()
    vi.restoreAllMocks()
  })

  it('is valid there: React warns of no wrong nesting, and it still reads as a list', () => {
    const errors = vi.spyOn(console, 'error').mockImplementation(() => {})

    render(
      <IntlProvider locale="en" messages={en}>
        <p role="alert">
          <ProblemText said={{ text: 'Not saved.', items: ['Row 1', 'Row 2'] }} />
        </p>
      </IntlProvider>,
    )

    expect(errors).not.toHaveBeenCalled()
    expect(screen.getByRole('list')).toBeTruthy()
    expect(screen.getAllByRole('listitem').map((item) => item.textContent)).toEqual(['Row 1', 'Row 2'])
  })
})
