import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { message } from '../i18n/locale'
import { getRecord } from '../metadata/api'
import { displayField, pick } from '../metadata/fields'
import { getDefinitionCached } from '../metadata/references'
import type { EntityDefinition, FieldDefinition } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { useUnsavedChanges } from '../unsaved'

/**
 * A reference field of a metadata form: the shared field with its selection window (ERPCO-270), and the chosen id in a hidden
 * input, so the form submits an id like any other field.
 */
export function ReferencePicker({
  field,
  value,
  locale,
  onChosen,
}: {
  field: FieldDefinition
  value?: string
  locale: string
  /** Told when a record is chosen or cleared: the hidden input changes with no event the form could hear. */
  onChosen?: () => void
}) {
  const intl = useIntl()
  const { user } = useAuth()
  const [target, setTarget] = useState<EntityDefinition | null>(null)
  const [selected, setSelected] = useState(value ?? '')
  const [label, setLabel] = useState('')
  const [error, setError] = useState<{ cause: unknown } | null>(null)
  const refusal = useRecordRefusal()

  const entity = field.reference

  // Choosing or clearing a reference changes the hidden input through state alone, which no `change` event reports to the form.
  useUnsavedChanges(selected !== (value ?? ''))

  // The target's definition names a row and words the empty field; a company's overlay decides it, so it is cached per tenant.
  useEffect(() => {
    if (!entity) return
    let cancelled = false
    getDefinitionCached(user?.tenantId ?? '', entity)
      .then((definition) => {
        if (!cancelled) setTarget(definition)
      })
      .catch((cause: unknown) => {
        if (!cancelled) setError({ cause })
      })
    return () => {
      cancelled = true
    }
  }, [entity, user?.tenantId])

  // A record that is already chosen needs its label; the row's own data only carries the id.
  useEffect(() => {
    if (!entity || !value) return
    let cancelled = false
    getRecord(entity, value)
      .then((record) => {
        if (cancelled) return
        // Named as the selection window names it: by `name` where the record has one.
        const first = target ? displayField(target) : undefined
        const text = record.data.name || (first ? record.data[first.name] : undefined)
        setLabel(typeof text === 'string' && text !== '' ? text : '—')
      })
      .catch(() => {
        if (!cancelled) setLabel('—')
      })
    return () => {
      cancelled = true
    }
  }, [entity, value, target])

  const choose = (id: string, text: string) => {
    setSelected(id)
    setLabel(text)
    onChosen?.()
  }

  return (
    <div>
      <input type="hidden" name={field.name} value={selected} />
      {entity && (
        <ReferenceSelect
          entity={entity}
          ariaLabel={pick(field.label, locale)}
          value={selected}
          label={label}
          onChange={choose}
          inputProps={{
            id: field.name,
            placeholder: target ? pick(target.label, locale) : '',
          }}
        />
      )}
      {selected !== '' && (
        <button type="button" className="journal-button" onClick={() => choose('', '')}>
          {intl.formatMessage(message('record.clear'))}
        </button>
      )}
      {error && <p className="field-error">{refusal.text(error.cause)}</p>}
    </div>
  )
}
