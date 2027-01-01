import { Fragment, useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import {
  activeFields,
  decimalPattern,
  normalizeDecimal,
  pick,
} from '../metadata/fields'
import type { EntityDefinition, FieldDefinition, FieldErrors, Money } from '../metadata/types'
import { useUnsavedChanges } from '../unsaved'
import { useAmountMark } from './amountMark'
import { useFormValidation, type Problem } from './formValidation'
import { ReferencePicker } from './ReferencePicker'
import { useWindowState } from './windowContext'

/** What a decimal input accepts, as the same whole-string check the API's schema makes. */
function decimal(field: FieldDefinition): RegExp {
  return new RegExp(`^(?:${decimalPattern(field)})$`)
}

const NONE: FieldErrors = {}

function text(value: FormDataEntryValue | null): string {
  return typeof value === 'string' ? value : ''
}

/**
 * The create/edit form of one entity, rendered from its definition. Numbers and money are text inputs with a decimal keyboard: the
 * value the user typed is what is shown and what is sent, so an amount cannot lose its last digits on the way through a double. Field
 * errors are keyed by JSON Pointer, from the server (an RFC 7807 `errors` extension) or from the form's own checks.
 */
export function MetadataForm({
  definition,
  initial,
  fieldErrors = NONE,
  onSubmit,
  busy = false,
  locale = navigator.language.split('-')[0],
  actions,
  lead,
  radios = [],
  className,
  onChanged,
  readOnly = false,
  extra,
  after,
  checks,
  notes,
}: {
  definition: EntityDefinition
  initial?: Record<string, unknown>
  fieldErrors?: FieldErrors
  /** `submitter` is the value of the button that sent the form, when it has one. */
  onSubmit: (data: Record<string, unknown>, submitter?: string) => void
  busy?: boolean
  locale?: string
  /** A card's own buttons, above the fields, in place of the Save button below them. */
  actions?: ReactNode
  /** A note about the whole record, between the buttons and the fields. */
  lead?: ReactNode
  /** Choices shown as radio buttons rather than a list. */
  radios?: string[]
  className?: string
  /** Told of everything typed, chosen or toggled. */
  onChanged?: (event: FormEvent<HTMLFormElement>) => void
  /** Every field is shown but none can be changed, and there is no Save button. */
  readOnly?: boolean
  /** Something that is not a field of the record, drawn at the end of the group that holds the field `beside`. */
  extra?: { beside: string; node: ReactNode }
  /** Something that is not a field of the record, drawn right under the field `field`. */
  after?: { field: string; node: ReactNode }
  /** What is wrong in it, said in the same box as the form's own faults. */
  checks?: () => Problem[]
  /** Something to say under a field that does not stop the save, by the field's name. */
  notes?: Record<string, ReactNode>
}) {
  const intl = useIntl()
  // Two windows can hold forms with the same field names (GH #477): an id carries its window's key.
  const { key: windowKey } = useWindowState()
  const ids = windowKey === null ? '' : `${windowKey}-`
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const amountMark = useAmountMark()
  const validation = useFormValidation({ ownPatterns: true, also: ownChecks })
  const formRef = useRef<HTMLFormElement>(null)
  // A form a reload would throw away: anything typed, chosen or toggled here counts until the parent unmounts it after a save.
  const [changed, setChanged] = useState(false)
  useUnsavedChanges(changed)

  // Only a new record gets a code from the company's rule: a record that has one cannot be saved without it.
  const fields = activeFields(definition).map((field) =>
    field.autoCode && initialText(initial, field.name) ? { ...field, required: true } : field,
  )
  const byName = new Map(fields.map((field) => [field.name, field]))
  // A message whose pointer names no field on screen still has to be read; it belongs to the form, not to one input.
  const unmatched = Object.entries(fieldErrors).filter(([pointer]) => !byName.has(pointer.replace(/^\//, '').split('/')[0]))

  const below = (name: string) => `${ids}${name}-error`

  /** The box of a field (a money field has two), and the label its line starts with. */
  function problemAt(form: HTMLFormElement, field: FieldDefinition, part: 'amount' | 'currency' | undefined, problem: string): Problem[] {
    const named = form.elements.namedItem(field.type === 'money' ? `${field.name}.${part ?? 'amount'}` : field.name)
    let element = named instanceof RadioNodeList ? (named[0] as HTMLElement) : (named as HTMLElement | null)
    // A reference keeps its id in a hidden input: the box a person types into stands beside it.
    if (field.type === 'reference') element = element?.parentElement?.querySelector<HTMLElement>('input:not([type="hidden"])') ?? null
    if (element === null) return []
    const label = pick(field.label, locale)
    return [{ element, label: part === 'currency' ? `${label} (${t('record.currency')})` : label, problem, field: field.name }]
  }

  /** What the browser cannot check by itself. */
  function ownChecks(formElement: HTMLFormElement): Problem[] {
    const form = new FormData(formElement)
    const own = fields.flatMap((field) => {
      // A wrong format says more than "required", so it is said under the field too.
      const wrongFormat = (part?: 'amount') =>
        problemAt(formElement, field, part, t('record.decimal')).map((problem) => ({ ...problem, saidBelow: below(field.name) }))
      if (field.type === 'money') {
        const amount = text(form.get(`${field.name}.amount`))
        if (amount === '') return []
        // What was stored is not "typed": only a value put into the box is asked about.
        const mark = amount === initialMoney(initial, field.name).amount ? null : amountMark(amount)
        const marked = mark === null ? [] : problemAt(formElement, field, 'amount', mark).map((one) => ({ ...one, saidBelow: below(field.name) }))
        return [
          ...(mark !== null ? marked : decimal(field).test(amount) ? [] : wrongFormat('amount')),
          ...(text(form.get(`${field.name}.currency`)) === '' ? problemAt(formElement, field, 'currency', t('validation.required')) : []),
        ]
      }
      if (field.type === 'number') {
        const value = text(form.get(field.name))
        return value === '' || decimal(field).test(value) ? [] : wrongFormat()
      }
      // A hidden input is not validated by the browser.
      if (field.type === 'reference' && field.required === true && text(form.get(field.name)) === '') {
        return problemAt(formElement, field, undefined, t('validation.required')).map((problem) => ({ ...problem, chosenOnly: true }))
      }
      return []
    })
    return [...own, ...(checks?.() ?? [])]
  }

  // A refusal of the server arrives after the save: it joins the same box, each field's words under the field as well.
  useEffect(() => {
    const form = formRef.current
    if (!form) return
    validation.refuse(
      fields.flatMap((field) => {
        const parts = field.type === 'money' ? (['amount', 'currency'] as const) : ([undefined] as const)
        return parts.flatMap((part) => {
          const said = Object.entries(fieldErrors).flatMap(([pointer, messages]) => {
            const [name, inner] = pointer.replace(/^\//, '').split('/')
            const here = name === field.name && (part !== 'currency' ? inner !== 'currency' : inner === 'currency')
            return here ? messages : []
          })
          if (said.length === 0) return []
          return problemAt(form, field, part, said.join(' ')).map((problem) => ({
            ...problem,
            saidBelow: below(field.name),
            chosenOnly: field.type === 'reference',
          }))
        })
      }),
    )
    // Only a new refusal: the fields and the words are those of the render it came with.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [fieldErrors])

  function collect(form: FormData): Record<string, unknown> {
    const data: Record<string, unknown> = {}
    for (const field of fields) {
      switch (field.type) {
        case 'boolean':
          data[field.name] = form.get(field.name) !== null
          break
        case 'money': {
          const amount = text(form.get(`${field.name}.amount`))
          if (amount !== '') {
            data[field.name] = {
              amount: normalizeDecimal(amount),
              currency: text(form.get(`${field.name}.currency`)),
            }
          }
          break
        }
        case 'number': {
          const value = text(form.get(field.name))
          if (value !== '') data[field.name] = normalizeDecimal(value)
          break
        }
        default: {
          const value = text(form.get(field.name))
          if (value !== '') data[field.name] = value
        }
      }
    }

    return data
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const value = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value')
    if (value) onSubmit(collect(form), value)
    else onSubmit(collect(form))
  }

  function renderControl(field: FieldDefinition) {
    const shared = {
      id: `${ids}${field.name}`,
      name: field.name,
      required: field.required,
    }

    switch (field.type) {
      case 'text':
        return (
          <textarea
            {...shared}
            maxLength={field.maxLength}
            rows={3}
            defaultValue={initialText(initial, field.name)}
          />
        )
      case 'number':
        return (
          <input
            {...shared}
            type="text"
            inputMode="decimal"
            pattern={decimalPattern(field)}
            title={t('record.decimal')}
            defaultValue={initialText(initial, field.name)}
          />
        )
      case 'money': {
        const money = initialMoney(initial, field.name)
        return (
          <span className="money">
            <input
              {...shared}
              name={`${field.name}.amount`}
              type="text"
              inputMode="decimal"
              pattern={decimalPattern(field)}
              title={t('record.decimal')}
              defaultValue={money.amount}
            />
            <input
              id={`${ids}${field.name}.currency`}
              name={`${field.name}.currency`}
              type="text"
              maxLength={3}
              pattern="[A-Z]{3}"
              autoCapitalize="characters"
              aria-label={t('record.currency')}
              required={field.required}
              defaultValue={money.currency}
            />
          </span>
        )
      }
      case 'date':
        return <input {...shared} type="date" defaultValue={initialText(initial, field.name)} />
      case 'boolean':
        return <input {...shared} type="checkbox" defaultChecked={initial?.[field.name] === true} />
      case 'enum':
        return (
          // No stored value is the empty string, not undefined: with undefined React selects the first option that is not disabled,
          // which silently chose the first country of the list (Poland) in every company.
          <select {...shared} defaultValue={initialText(initial, field.name) ?? ''}>
            {!field.required && <option value="">{field.emptyLabel}</option>}
            {field.required && <option value="" disabled hidden />}
            {field.options?.map((option) => (
              <option key={option.value} value={option.value}>
                {pick(option.label, locale)}
              </option>
            ))}
          </select>
        )
      case 'reference':
        return (
          <ReferencePicker
            field={field}
            value={initialText(initial, field.name) || undefined}
            locale={locale}
            onChosen={() => validation.drop(field.name)}
          />
        )
      case 'string':
        return (
          <input
            {...shared}
            type="text"
            maxLength={field.maxLength}
            // Only while the program can give the code: a record that has one made the field required above.
            placeholder={field.autoCode && !field.required ? t('record.code.auto') : undefined}
            defaultValue={initialText(initial, field.name)}
          />
        )
    }
  }

  function renderField(field: FieldDefinition) {
    // Under a field only what says more than "required": a refusal of the server, a wrong format.
    const said = validation.shown.filter((one) => one.field === field.name && one.saidBelow !== undefined)
    const error = said.length > 0 && (
      <p className="field-error" id={below(field.name)}>
        {said.map((one) => one.problem).join(' ')}
      </p>
    )
    if (field.type === 'enum' && radios.includes(field.name)) {
      return (
        <div
          key={field.name}
          className="field field-radios"
          role="radiogroup"
          aria-labelledby={`${ids}${field.name}-label`}
        >
          <span id={`${ids}${field.name}-label`}>
            {pick(field.label, locale)}
            {field.required && ' *'}
          </span>
          <span className="field-choices">
            {field.options?.map((option) => (
              <label key={option.value}>
                <input
                  type="radio"
                  name={field.name}
                  value={option.value}
                  required={field.required}
                  defaultChecked={initialText(initial, field.name) === option.value}
                />
                {pick(option.label, locale)}
              </label>
            ))}
          </span>
          {error}
        </div>
      )
    }
    return (
      <div key={field.name} className={field.type === 'boolean' ? 'field field-inline' : 'field'}>
        <label htmlFor={`${ids}${field.name}`}>
          {pick(field.label, locale)}
          {field.required && ' *'}
        </label>
        {renderControl(field)}
        {error}
        {notes?.[field.name]}
      </div>
    )
  }

  const layout = definition.form?.layout
  let sections: { key: string; title?: string; fields: FieldDefinition[] }[]
  if (layout) {
    const used = new Set<string>()
    sections = layout.map((section, index) => ({
      key: String(index),
      title: section.title && pick(section.title, locale),
      fields: section.fields.flatMap((name) => {
        const field = byName.get(name)
        if (!field) return []
        used.add(name)
        return [field]
      }),
    }))
    const rest = fields.filter((field) => !used.has(field.name))
    if (rest.length) sections.push({ key: 'rest', fields: rest })
  } else {
    sections = [{ key: 'all', fields }]
  }

  return (
    <form
      ref={formRef}
      className={className}
      {...validation.form(submit)}
      onChange={(event) => {
        setChanged(true)
        onChanged?.(event)
      }}
    >
      {actions}
      {lead}
      {validation.alert}
      {unmatched.length > 0 && (
        <div className="error" role="alert">
          {unmatched.flatMap(([, messages]) => messages).join(' ')}
        </div>
      )}
      {sections.map((section) => (
        <fieldset key={section.key} disabled={readOnly}>
          {section.title && <legend>{section.title}</legend>}
          {section.fields.map((field) => (
            <Fragment key={field.name}>
              {renderField(field)}
              {field.name === after?.field && after.node}
            </Fragment>
          ))}
          {section.fields.some((field) => field.name === extra?.beside) && extra?.node}
        </fieldset>
      ))}
      {!actions && !readOnly && (
        <button type="submit" disabled={busy}>
          {t('record.save')}
        </button>
      )}
    </form>
  )
}

function initialText(initial: Record<string, unknown> | undefined, name: string): string | undefined {
  const value = initial?.[name]
  return typeof value === 'string' ? value : undefined
}

function initialMoney(initial: Record<string, unknown> | undefined, name: string): { amount: string; currency: string } {
  const value = initial?.[name]
  if (value === null || typeof value !== 'object') return { amount: '', currency: '' }
  const money = value as Partial<Money>
  return {
    amount: typeof money.amount === 'string' ? money.amount : '',
    currency: typeof money.currency === 'string' ? money.currency : '',
  }
}
