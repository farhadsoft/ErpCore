import { act, cleanup, fireEvent, render as renderPlain, screen } from '@testing-library/react'
import { useState, type ReactElement, type ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it } from 'vitest'
import { DecimalInput } from './DecimalInput'

const wrapper = ({ children }: { children: ReactNode }) => (
  <IntlProvider locale="en" messages={{}} onError={() => undefined}>
    {children}
  </IntlProvider>
)
const render = (ui: ReactElement) => renderPlain(ui, { wrapper })

// The company's "10,00" for the typed "10": the box shows the one while it rests and the other while it is edited.
const show = (wire: string) => (wire.includes('.') ? wire.replace('.', ',') : `${wire},00`)

function Box({ label, start }: { label: string; start: string }) {
  const [value, setValue] = useState(start)
  return <DecimalInput label={label} value={value} show={show} onChange={setValue} />
}

function box(label = 'Price') {
  return screen.getByLabelText<HTMLInputElement>(label)
}

/** Tab or Shift+Tab as a browser does it: everything in the box is selected, then it has the focus. */
function tabTo(target: HTMLInputElement) {
  act(() => {
    target.setSelectionRange(0, target.value.length)
    target.focus()
  })
}

/** A mouse press or a finger tap as a browser does it: the focus, the cursor where the press was, then the release. */
function press(target: HTMLInputElement, at = target.value.length) {
  const takesFocus = fireEvent.mouseDown(target)
  act(() => target.focus())
  if (takesFocus) target.setSelectionRange(at, at)
  fireEvent.mouseUp(target)
}

/** Another window is used for a moment: the box loses the focus and gets it back, and stays the page's active element throughout. */
function leaveWindowAndReturn(target: HTMLInputElement) {
  fireEvent.blur(target)
  expect(document.activeElement).toBe(target)
  fireEvent.focus(target)
}

/** Keys pressed one by one: each replaces what is selected, or goes where the cursor is. */
function type(target: HTMLInputElement, text: string) {
  for (const key of text) {
    const from = target.selectionStart!
    const next = target.value.slice(0, from) + key + target.value.slice(target.selectionEnd!)
    fireEvent.change(target, { target: { value: next } })
    target.setSelectionRange(from + 1, from + 1)
  }
}

afterEach(cleanup)

describe('a number box that already has a value', () => {
  it.each([
    ['Tab or Shift+Tab', (target: HTMLInputElement) => tabTo(target)],
    ['a click', (target: HTMLInputElement) => press(target, 1)],
    ['a tap on a phone', (target: HTMLInputElement) => press(target)],
  ])('is replaced by what is typed after %s', (_, enter) => {
    render(<Box label="Price" start="10" />)

    enter(box())
    type(box(), '25')

    expect(box().value).toBe('25')
  })

  it('takes a number typed with a comma, and keeps it on leaving', () => {
    render(<Box label="Price" start="10" />)

    tabTo(box())
    type(box(), '2,5')
    act(() => box().blur())

    expect(box().value).toBe('2,5')
  })

  it('is selected again on coming back to it', () => {
    render(
      <>
        <Box label="Price" start="10" />
        <Box label="Discount" start="3" />
      </>,
    )

    press(box())
    type(box(), '25')
    tabTo(box('Discount'))
    type(box('Discount'), '5')
    tabTo(box())
    type(box(), '40')

    expect(box().value).toBe('40')
    expect(box('Discount').value).toBe('5,00')
  })

  it('lets a second press put the cursor inside the value', () => {
    render(<Box label="Price" start="10" />)

    press(box())
    press(box(), 1)
    type(box(), '5')

    expect(box().value).toBe('150')
  })

  it('goes on with a half-typed number after another window was used', () => {
    render(<Box label="Price" start="10" />)

    tabTo(box())
    type(box(), '25')
    leaveWindowAndReturn(box())
    type(box(), '7')

    expect(box().value).toBe('257')
  })
})

describe('a value that arrives while the empty box is in use', () => {
  const field = (value: string) => <DecimalInput label="Price" value={value} show={show} onChange={() => undefined} />

  it('is replaced by what is typed next', () => {
    const { rerender } = render(field(''))
    tabTo(box())

    rerender(field('12.5'))

    expect(box().value).toBe('12.5')
    expect([box().selectionStart, box().selectionEnd]).toEqual([0, 4])
  })

  it('does not disturb a number being typed into the empty box', () => {
    render(<Box label="Price" start="" />)

    tabTo(box())
    fireEvent.change(box(), { target: { value: '2' } })

    // The cursor stays after the 2; selected, the next key would replace it.
    expect([box().selectionStart, box().selectionEnd]).toEqual([1, 1])
  })
})
