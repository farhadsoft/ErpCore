import { useId, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { useIntl, type IntlShape } from 'react-intl'
import { message } from '../i18n/locale'

/**
 * Validation in the app's language (GH #771). The browser shows its own bubble ("Please fill in this field.") in the browser's
 * language, whatever language the app is in. A form is therefore `noValidate`, and this file does the checking: the browser still
 * *detects* (`element.validity` is computed with or without `noValidate`: required, pattern, e-mail type, range, length), but the
 * words come from the message catalog, name the field, and are linked to it for screen readers.
 */

export type Options = {
  /** The form checks `pattern` itself and shows the message beside the field: a control that fails only its pattern is not reported here. */
  ownPatterns?: boolean
}

/** One control that is not valid, with the message that names it. */
export type Invalid = {
  element: HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement
  /** The field's label, as the user reads it. */
  label: string
  /** What is wrong, without the label. */
  problem: string
  /** `<label>: <problem>`. */
  text: string
}

type Control = Invalid['element']

const isControl = (element: Element): element is Control =>
  element instanceof HTMLInputElement || element instanceof HTMLSelectElement || element instanceof HTMLTextAreaElement

const isRadio = (element: Element): element is HTMLInputElement => element instanceof HTMLInputElement && element.type === 'radio'

/** What an element says, without the controls inside it, the required star and a trailing colon. */
function wordsOf(element: Element | null | undefined): string {
  if (!element) return ''
  const copy = element.cloneNode(true) as Element
  copy.querySelectorAll('input, select, textarea, button, kbd').forEach((inner) => inner.remove())
  return (copy.textContent ?? '').replace(/\s+/g, ' ').replace(/[\s*:]+$/, '').trim()
}

/**
 * The label a user reads next to a control: its `<label>`. A radio button's own label is one of the choices, so a group of them is
 * named by the group (GH #957).
 */
function labelOf(element: Control): string {
  if (isRadio(element)) {
    const id = element.closest('[role="radiogroup"]')?.getAttribute('aria-labelledby')
    const name = wordsOf(id ? element.ownerDocument.getElementById(id) : null)
    if (name !== '') return name
  }
  const own = wordsOf(element.labels?.[0])
  if (own !== '') return own
  const named = element.getAttribute('aria-label')
  if (named) return named
  const group = element.closest('fieldset')?.querySelector('legend')?.textContent
  // Never the technical `name` (`vatRate`): the placeholder is words for a person, and with nothing else the message has no label.
  return (group ?? element.getAttribute('placeholder') ?? '').trim()
}

const isPatternOnly = (element: Control) => {
  const { validity } = element
  return validity.patternMismatch && !validity.valueMissing && !validity.typeMismatch && !validity.badInput
}

/**
 * What a person can pick where nothing is picked yet and the message can say it: every button of a radio group, or the two options of
 * a drop-down. A longer list is not spelled out.
 */
function choicesOf(element: Control): string[] {
  if (isRadio(element)) {
    return Array.from(element.form?.elements ?? [])
      .filter((other): other is HTMLInputElement => isRadio(other) && other.name === element.name)
      .map((radio) => wordsOf(radio.labels?.[0]))
      .filter((choice) => choice !== '')
  }
  if (!(element instanceof HTMLSelectElement)) return []
  const offered = Array.from(element.options).filter((option) => option.value !== '' && !option.disabled)
  return offered.length === 2 ? offered.map((option) => option.text) : []
}

/** What is wrong with a control that is not valid, in the app's language. The first thing the browser detected wins. */
function problemOf(element: Control, intl: IntlShape): string {
  const t = (key: Parameters<typeof message>[0], values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const { validity } = element
  if (validity.valueMissing) {
    const choices = choicesOf(element)
    if (choices.length < 2) return t('validation.required')
    const last = choices[choices.length - 1]
    return t('validation.choose', { choices: t('validation.choose.or', { first: choices.slice(0, -1).join(', '), second: last }) })
  }
  if (validity.typeMismatch && element.type === 'email') return t('validation.email')
  // A pattern says what it wants in its own `title`, already in the app's language (record.decimal on a number box); one without says so.
  if (validity.patternMismatch) return element.title !== '' ? element.title : t('validation.pattern')
  if (validity.badInput) return t('validation.number')
  // min and max are printed as written in the attribute. No wired form has one today; when one does, format it with the company's
  // number format (ADR-0012) before it is shown.
  if (validity.rangeUnderflow) return t('validation.min', { min: element.getAttribute('min') ?? '' })
  if (validity.rangeOverflow) return t('validation.max', { max: element.getAttribute('max') ?? '' })
  if (validity.tooShort) return t('validation.tooShort', { min: element.getAttribute('minlength') ?? '' })
  if (validity.tooLong) return t('validation.tooLong', { max: element.getAttribute('maxlength') ?? '' })
  return t('validation.invalid')
}

/**
 * Every control of the form that is not valid, in page order, each with its message. A radio group is reported once. Nothing is
 * changed in the page: the caller decides where the messages go.
 */
export function invalidControls(form: HTMLFormElement, intl: IntlShape, options: Options = {}): Invalid[] {
  const seen = new Set<string>()
  const found: Invalid[] = []
  for (const element of Array.from(form.elements)) {
    if (!isControl(element) || !element.willValidate || element.validity.valid) continue
    // A form that checks its own patterns (and says them next to the field) leaves a pattern-only failure to that check.
    if (options.ownPatterns && isPatternOnly(element)) continue
    if (isRadio(element)) {
      if (seen.has(element.name)) continue
      seen.add(element.name)
    }
    const label = labelOf(element)
    const problem = problemOf(element, intl)
    found.push({ element, label, problem, text: label === '' ? problem : `${label}: ${problem}` })
  }
  return found
}

type Shown = { id: string; text: string; element: Control; described: string | null }

/**
 * App-level validation for a plain form. Spread `validation.form(onValid)` on the `<form>` (it carries `noValidate`, the submit check
 * and the clearing of a message once its field is fixed) and render `validation.alert` inside it. On a failed submit the first
 * invalid control gets the focus, `aria-invalid` and a `aria-describedby` that names its message (its own description is kept).
 */
export function useFormValidation(options: Options = {}) {
  const intl = useIntl()
  const base = useId()
  const [shown, setShown] = useState<Shown[]>([])
  // Counts failed submits: it keys the alert, so the same text on a second failed submit is announced again.
  const [round, setRound] = useState(0)
  const marked = useRef<Shown[]>([])

  function unmark(items: Shown[]) {
    for (const item of items) {
      item.element.removeAttribute('aria-invalid')
      if (item.described === null) item.element.removeAttribute('aria-describedby')
      else item.element.setAttribute('aria-describedby', item.described)
    }
  }

  function show(items: Shown[]) {
    unmark(marked.current)
    marked.current = items
    for (const item of items) {
      item.element.setAttribute('aria-invalid', 'true')
      item.element.setAttribute('aria-describedby', [item.described, item.id].filter(Boolean).join(' '))
    }
    setShown(items)
    if (items.length > 0) setRound((count) => count + 1)
  }

  function check(form: HTMLFormElement): boolean {
    const found = invalidControls(form, intl, options)
    if (found.length === 0) {
      show([])
      return true
    }
    show(
      found.map((item, index) => ({
        id: `${base}-${index}`,
        text: item.text,
        element: item.element,
        // What the control already pointed at, unless it is a message of an earlier failed submit.
        described: marked.current.find((old) => old.element === item.element)?.described ?? item.element.getAttribute('aria-describedby'),
      })),
    )
    found[0].element.focus()
    return false
  }

  return {
    /** Props for the `<form>`: `<form {...validation.form(save)}>`. `onValid` runs only when every control is valid. */
    form(onValid: (event: FormEvent<HTMLFormElement>) => void) {
      return {
        noValidate: true as const,
        onSubmit(event: FormEvent<HTMLFormElement>) {
          if (check(event.currentTarget)) onValid(event)
          else event.preventDefault()
        },
        onInput(event: FormEvent<HTMLFormElement>) {
          const target = event.target
          if (!(target instanceof Element) || !isControl(target) || !target.validity.valid) return
          // A radio group is reported on its first button and fixed by any of them.
          const fixed = (item: Shown) =>
            item.element === target || (isRadio(target) && isRadio(item.element) && item.element.name === target.name)
          const now = marked.current.filter((item) => !fixed(item))
          if (now.length === marked.current.length) return
          unmark(marked.current.filter(fixed))
          marked.current = now
          setShown(now)
        },
      }
    },
    /** The messages of the last failed submit, one line each; nothing when the form is valid. */
    alert: (shown.length > 0 ? (
      <div role="alert" key={round} className="form-errors">
        {shown.map((item) => (
          <p key={item.id} id={item.id} className="error">
            {item.text}
          </p>
        ))}
      </div>
    ) : null) as ReactNode,
  }
}
