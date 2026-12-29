import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { getDefinition } from '../metadata/api'
import { displayField, pick } from '../metadata/fields'
import type { EntityDefinition } from '../metadata/types'
import { listEntities, type EntitySummary } from './api'

/** The entity a new `reference` field points to, and the field of it that will name a record. */
export function ReferenceTarget({ value, onChange }: { value: string; onChange: (entity: string) => void }) {
  const intl = useIntl()
  const reasonOf = useReason()
  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const locale = intl.locale.split('-')[0]
  const [entities, setEntities] = useState<EntitySummary[]>([])
  const [target, setTarget] = useState<EntityDefinition | null>(null)
  const [problem, setProblem] = useState<{ cause: unknown } | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    listEntities(controller.signal)
      .then((found) => {
        if (!controller.signal.aborted) setEntities(found)
      })
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setProblem({ cause })
      })
    return () => controller.abort()
  }, [])

  useEffect(() => {
    if (value === '') return
    const controller = new AbortController()
    getDefinition(value, controller.signal)
      .then((definition) => {
        if (controller.signal.aborted) return
        setTarget(definition)
        setProblem(null)
      })
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setProblem({ cause })
      })
    return () => controller.abort()
  }, [value])

  // The definition of a target chosen earlier stays in state until the next one arrives, and must not name this one.
  const loaded = target?.name === value ? target : null
  const display = loaded ? displayField(loaded) : undefined

  return (
    <>
      <label>
        {text('studio.reference.pointsTo')}
        <select value={value} onChange={(event) => onChange(event.target.value)}>
          <option value="">{text('studio.reference.choose')}</option>
          {entities.map((entity) => (
            <option key={entity.name} value={entity.name}>
              {pick(entity.label, locale)}
            </option>
          ))}
        </select>
      </label>
      {loaded && (
        <small>
          {display ? text('studio.reference.shownBy', { field: pick(display.label, locale) }) : text('studio.reference.noName')}
        </small>
      )}
      {problem && <p className="field-error">{reasonOf(problem.cause)}</p>}
    </>
  )
}
