// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import { useFormValidation } from './formValidation'

afterEach(cleanup)

function Sample({ onValid }: { onValid: () => void }) {
  const validation = useFormValidation()
  return (
    <form {...validation.form(onValid)} aria-label="sample">
      {validation.alert}
      <label>
        Kod *
        <input type="text" name="code" required />
      </label>
      <label>
        Ad
        <input type="text" name="name" required aria-describedby="name-hint" />
      </label>
      <span id="name-hint">hint</span>
      <label>
        E-poçt
        <input type="email" name="email" />
      </label>
      <label>
        Qiymət
        <input type="text" name="price" pattern="[0-9]+" title="Yalnız rəqəm" />
      </label>
      <button type="submit">Yadda saxla</button>
    </form>
  )
}

function Unlabelled() {
  const validation = useFormValidation()
  return (
    <form {...validation.form(vi.fn())} aria-label="unlabelled">
      {validation.alert}
      <input type="text" name="vatRate" required placeholder="ƏDV dərəcəsi" />
      <input type="text" name="hiddenName" required />
      <button type="submit">Yadda saxla</button>
    </form>
  )
}

const show = (messages: Record<string, string>, locale: string, onValid = vi.fn()) => {
  render(
    <IntlProvider locale={locale} messages={messages}>
      <Sample onValid={onValid} />
    </IntlProvider>,
  )
  return onValid
}

/** The box's lines, each a button that leads to its field. */
const lines = () => Array.from(screen.getByRole('alert').querySelectorAll('button')).map((line) => line.textContent)

const submit = () => fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))

describe('form validation in the app language', () => {
  it('names an empty required field in Azerbaijani, not in the browser language', () => {
    const onValid = show(az, 'az')
    submit()
    const alert = screen.getByRole('alert')
    expect(alert.textContent).toContain('Kod: doldurulmalıdır')
    expect(alert.textContent).toContain('Ad: doldurulmalıdır')
    expect(onValid).not.toHaveBeenCalled()
  })

  it('says it in Polish and in English too', () => {
    show(pl, 'pl')
    submit()
    expect(screen.getByRole('alert').textContent).toContain('Kod: pole jest wymagane')
    cleanup()
    show(en, 'en')
    submit()
    expect(screen.getByRole('alert').textContent).toContain('Kod: is required')
  })

  it('moves the focus to the first invalid field and marks it', () => {
    show(az, 'az')
    submit()
    const code = screen.getByRole('textbox', { name: /Kod/ })
    expect(document.activeElement).toBe(code)
    expect(code.getAttribute('aria-invalid')).toBe('true')
    const described = code.getAttribute('aria-describedby') ?? ''
    expect(document.getElementById(described)?.textContent).toBe('Kod: doldurulmalıdır')
  })

  it('keeps a field\'s own description next to the error', () => {
    show(az, 'az')
    submit()
    const described = screen.getByRole('textbox', { name: /Ad/ }).getAttribute('aria-describedby') ?? ''
    expect(described.split(' ')).toContain('name-hint')
    expect(described.split(' ').length).toBe(2)
  })

  it('reports a pattern with the field\'s own localized title and a bad e-mail with the catalog text', () => {
    show(az, 'az')
    fireEvent.change(screen.getByRole('textbox', { name: /Kod/ }), { target: { value: 'A' } })
    fireEvent.change(screen.getByRole('textbox', { name: /^Ad/ }), { target: { value: 'B' } })
    fireEvent.change(screen.getByRole('textbox', { name: /Qiymət/ }), { target: { value: 'x' } })
    fireEvent.change(screen.getByRole('textbox', { name: /E-poçt/ }), { target: { value: 'nope' } })
    submit()
    const text = screen.getByRole('alert').textContent
    expect(text).toContain('Qiymət: Yalnız rəqəm')
    expect(text).toContain('E-poçt: ' + az['validation.email'])
  })

  it('drops a message once its field is fixed and lets a valid form through', () => {
    const onValid = show(az, 'az')
    submit()
    fireEvent.input(screen.getByRole('textbox', { name: /Kod/ }), { target: { value: 'A1' } })
    expect(screen.getByRole('alert').textContent).not.toContain('Kod:')
    expect(screen.getByRole('textbox', { name: /Kod/ }).getAttribute('aria-invalid')).toBeNull()
    fireEvent.input(screen.getByRole('textbox', { name: /^Ad/ }), { target: { value: 'Ad' } })
    expect(screen.queryByRole('alert')).toBeNull()
    submit()
    expect(onValid).toHaveBeenCalledTimes(1)
  })
  it('never shows a technical field name: the placeholder is used, or the message has no label', () => {
    render(
      <IntlProvider locale="az" messages={az}>
        <Unlabelled />
      </IntlProvider>,
    )
    submit()
    const text = screen.getByRole('alert').textContent ?? ''
    expect(text).toContain('ƏDV dərəcəsi: doldurulmalıdır')
    expect(text).not.toContain('hiddenName')
    expect(text).not.toContain('vatRate')
    expect(lines()).toContain(az['validation.required'])
  })

  it('says that nothing was saved and how many to fix, and leads from a line to its field (GH #822)', () => {
    show(az, 'az')
    submit()
    expect(screen.getByRole('alert').textContent).toContain('Yadda saxlanmadı. Düzəldiləcək: 2')
    expect(lines()).toEqual(['Kod: doldurulmalıdır', 'Ad: doldurulmalıdır'])
    const second = screen.getByRole('button', { name: 'Ad: doldurulmalıdır' })
    // A line never sends the form.
    expect(second.getAttribute('type')).toBe('button')

    fireEvent.click(second)

    expect(document.activeElement).toBe(screen.getByRole('textbox', { name: /^Ad/ }))
  })

  it('counts down as fields are fixed and gives the last one without a count (GH #822)', () => {
    show(az, 'az')
    submit()
    const box = screen.getByRole('alert')

    fireEvent.input(screen.getByRole('textbox', { name: /Kod/ }), { target: { value: 'A1' } })

    // The same element: the box is not read out again for a fixed line.
    expect(screen.getByRole('alert')).toBe(box)
    expect(box.getAttribute('aria-atomic')).toBe('false')
    expect(box.textContent).toBe('Yadda saxlanmadı. Ad: doldurulmalıdır')
  })

  it('gives back a field\'s own description, and no old message, after a second failed submit', () => {
    show(az, 'az')
    submit()
    submit()
    const ids = (name: RegExp) => (screen.getByRole('textbox', { name }).getAttribute('aria-describedby') ?? '').split(' ')
    expect(ids(/Kod/)).toHaveLength(1)
    expect(ids(/^Ad/)).toHaveLength(2)
    fireEvent.input(screen.getByRole('textbox', { name: /Kod/ }), { target: { value: 'A1' } })
    expect(screen.getByRole('textbox', { name: /Kod/ }).getAttribute('aria-describedby')).toBeNull()
  })

  it('announces a second failed submit again: the alert is a new element each time', () => {
    show(az, 'az')
    submit()
    const first = screen.getByRole('alert')
    submit()
    expect(screen.getByRole('alert')).not.toBe(first)
  })
})
