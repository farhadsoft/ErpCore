import { useId, useState, type FormEvent, type InputHTMLAttributes, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { LeaveDialog } from '../components/LeaveDialog'
import { DocumentDialog } from '../documents/DocumentDialog'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { useUnsavedChanges } from '../unsaved'
import type { PartyDetail } from './api'
import { useRefusalText } from './useRefusalText'
import { useFormValidation } from '../components/formValidation'

/** What the server's refusal of one input means; every other pointer it sends is a required value left empty. */
const INVALID: Record<string, MessageKey> = {
  '/country': 'parties.country.invalid',
  '/email': 'parties.email.invalid',
}

export type FieldMessages = Record<string, string>

/** The add and edit window of an address or a contact person. It asks before typed values are thrown away. */
export function ChildDialog({
  title,
  save,
  onSaved,
  onClose,
  children,
}: {
  title: string
  save: (form: FormData) => Promise<PartyDetail>
  onSaved: (party: PartyDetail) => void
  onClose: () => void
  children: (errors: FieldMessages) => ReactNode
}) {
  const intl = useIntl()
  const validation = useFormValidation()
  const refusalText = useRefusalText()
  const [changed, setChanged] = useState(false)
  const [leaving, setLeaving] = useState(false)
  const [busy, setBusy] = useState(false)
  const [refused, setRefused] = useState<{ cause: unknown } | null>(null)
  const [errors, setErrors] = useState<FieldMessages>({})
  useUnsavedChanges(changed)

  function close() {
    // Closing while the save is on its way would hide how it ended.
    if (busy) return
    if (changed) setLeaving(true)
    else onClose()
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const form = new FormData(event.currentTarget)
    setBusy(true)
    setRefused(null)
    setErrors({})
    try {
      onSaved(await save(form))
    } catch (cause) {
      setRefused({ cause })
      if (cause instanceof ProblemError) {
        setErrors(
          Object.fromEntries(
            Object.keys(cause.errors).map((pointer) => [pointer, intl.formatMessage(message(INVALID[pointer] ?? 'record.rule.required'))]),
          ),
        )
      }
      setBusy(false)
    }
  }

  return (
    <DocumentDialog title={title} onClose={close}>
      <form {...validation.form(submit)} onChange={() => setChanged(true)}>
        {validation.alert}
        {refused && (
          <p role="alert" className="error">
            {refusalText(refused.cause)}
          </p>
        )}
        {children(errors)}
        <div className="modal-actions">
          <button type="submit" className="journal-button" disabled={busy}>
            {intl.formatMessage(message('record.save'))}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" disabled={busy} onClick={close}>
            {intl.formatMessage(message('journal.confirm.cancel'))}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
    </DocumentDialog>
  )
}

export function TextField({
  label,
  errors,
  ...input
}: { name: string; label: string; errors: FieldMessages } & InputHTMLAttributes<HTMLInputElement>) {
  const id = useId()
  const error = errors[`/${input.name}`]
  return (
    <div className="field">
      <label htmlFor={id}>
        {[label, input.required && '*'].filter(Boolean).join(' ')}
      </label>
      <input type="text" id={id} aria-invalid={error ? true : undefined} aria-describedby={error ? `${id}-error` : undefined} {...input} />
      {error && (
        <p className="field-error" id={`${id}-error`}>
          {error}
        </p>
      )}
    </div>
  )
}

/** A form value as the API takes it: trimmed, and null for an optional one left empty. */
export const formText = (form: FormData, name: string) => String(form.get(name) ?? '').trim()
export const formOptional = (form: FormData, name: string) => formText(form, name) || null
