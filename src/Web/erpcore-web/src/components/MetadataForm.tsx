import { useState, type FormEvent, type ReactNode } from 'react'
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
import { useFormValidation } from './formValidation'
import { ReferencePicker } from './ReferencePicker'
import { useWindowState } from './windowContext'

/** What a decimal input accepts, as the same whole-string check the API's schema makes. */
function decimal(field: FieldDefinition): RegExp {
  return new RegExp(`^(?:${decimalPattern(field)})$`)
}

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
  fieldErrors = {},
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
  onChanged?: () => void
  /** Every field is shown but none can be changed, and there is no Save button. */
  readOnly?: boolean
  /** Something that is not a field of the record, drawn at the end of the group that holds the field `beside`. */
  extra?: { beside: string; node: ReactNode }
  /** Something to say under a field that does not stop the save, by the field's name. */
  notes?: Record<string, ReactNode>
}) {
  const intl = useIntl()
  // Two windows can hold forms with the same field names (GH #477): an id carries its window's key.
  const { key: windowKey } = useWindowState()
  const ids = windowKey === null ? '' : `${windowKey}-`
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const [local, setLocal] = useState<FieldErrors>({})
  const validation = useFormValidation({ ownPatterns: true })
  // A form a reload would throw away: anything typed, chosen or toggled here counts until the parent unmounts it after a save.
  const [changed, setChanged] = useState(false)
  useUnsavedChanges(changed)

  // Only a new record gets a code from the company's rule: a record that has one cannot be saved without it.
  const fields = activeFields(definition).map((field) =>
    field.autoCode && initialText(initial, field.name) ? { ...field, required: true } : field,
  )
  const byName = new Map(fields.map((field) => [field.name, field]))
  const shown: FieldErrors = { ...fieldErrors, ...local }

  function messages(name: string): string[] {
    return Object.entries(shown).flatMap(([pointer, messages]) =>
      pointer === `/${name}` || pointer.startsWith(`/${name}/`) ? messages : [],
    )
  }

  // A message whose pointer names no field on screen still has to be read; it belongs to the form, not to one input.
  const unmatched = Object.entries(shown).filter(([pointer]) => !byName.has(pointer.replace(/^\//, '').split('/')[0]))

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
    const found: FieldErrors = {}

    const add = (pointer: string, problem: string) => {
      found[pointer] = [...(found[pointer] ?? []), problem]
    }

    for (const field of fields) {
      if (field.type === 'money') {
        const amount = text(form.get(`${field.name}.amount`))
        const currency = text(form.get(`${field.name}.currency`))
        if (amount !== '' && !decimal(field).test(amount)) {
          add(`/${field.name}/amount`, t('record.decimal'))
        }

        if (amount !== '' && currency === '') {
          add(`/${field.name}/currency`, t('record.required'))
        }
      }

      if (field.type === 'number') {
        const value = text(form.get(field.name))
        if (value !== '' && !decimal(field).test(value)) {
          add(`/${field.name}`, t('record.decimal'))
        }
      }

      // A hidden input is not validated by the browser: a required reference is the form's own check.
      if (field.type === 'reference' && field.required === true && text(form.get(field.name)) === '') {
        add(`/${field.name}`, t('record.required'))
      }
    }

    setLocal(found)
    if (Object.keys(found).length > 0) return

    const value = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value')
    if (value) onSubmit(collect(form), value)
    else onSubmit(collect(form))
  }

  function renderControl(field: FieldDefinition, invalid: boolean, describedBy?: string) {
    const shared = {
      id: `${ids}${field.name}`,
      name: field.name,
      required: field.required,
      'aria-invalid': invalid || undefined,
      'aria-describedby': describedBy,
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
              aria-invalid={invalid || undefined}
              aria-describedby={describedBy}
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
            invalid={invalid}
            describedBy={describedBy}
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
    const found = messages(field.name)
    const invalid = found.length > 0
    const describedBy = invalid ? `${ids}${field.name}-error` : undefined
    const error = invalid && (
      <p className="field-error" id={`${ids}${field.name}-error`}>
        {found.join(' ')}
      </p>
    )
    if (field.type === 'enum' && radios.includes(field.name)) {
      return (
        <div
          key={field.name}
          className="field field-radios"
          role="radiogroup"
          aria-labelledby={`${ids}${field.name}-label`}
          aria-invalid={invalid || undefined}
          aria-describedby={describedBy}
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
        {renderControl(field, invalid, describedBy)}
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
      className={className}
      {...validation.form(submit)}
      onChange={() => {
        setChanged(true)
        onChanged?.()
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
          {section.fields.map(renderField)}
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
