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
    expect(Array.from(screen.getByRole('alert').querySelectorAll('p')).map((p) => p.textContent)).toContain(az['validation.required'])
  })

  it('announces a second failed submit again: the alert is a new element each time', () => {
    show(az, 'az')
    submit()
    const first = screen.getByRole('alert')
    submit()
    expect(screen.getByRole('alert')).not.toBe(first)
  })
})
