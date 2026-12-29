import { useId } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { WarehouseName } from '../sales/api'
import type { Scope } from './api'

/** The warehouses one can tick: the active ones, and any the member already has, so that it can be taken away. */
export const offered = (warehouses: WarehouseName[], held: string[]) =>
  warehouses.filter((warehouse) => warehouse.isActive !== false || held.includes(warehouse.id))

/** What is sent: no list for "all", and only warehouses that still exist, in the order of the list. */
export const sentScope = (scope: Scope, warehouses: WarehouseName[]): Scope => ({
  restrictLocations: scope.restrictLocations,
  warehouseIds: scope.restrictLocations
    ? warehouses.filter((warehouse) => scope.warehouseIds.includes(warehouse.id)).map((warehouse) => warehouse.id)
    : [],
})

/**
 * "All warehouses" or "Only chosen warehouses" with their list; used by the invitation, the new worker and the dialog of a
 * member. `required` is for those that refuse a choice of no warehouse.
 */
export function ScopeFields({
  scope,
  onChange,
  warehouses,
  held = [],
  required = false,
}: {
  scope: Scope
  onChange: (scope: Scope) => void
  warehouses: WarehouseName[]
  held?: string[]
  required?: boolean
}) {
  const intl = useIntl()
  const name = useId()
  const text = (id: MessageKey, values?: Record<string, number>) => intl.formatMessage(message(id), values)
  const listed = offered(warehouses, held)
  const chosen = listed.filter((warehouse) => scope.warehouseIds.includes(warehouse.id)).length

  const choice = (restrictLocations: boolean, title: MessageKey, note: MessageKey) => (
    <label className="member-scope-choice">
      <input
        type="radio"
        name={name}
        checked={scope.restrictLocations === restrictLocations}
        onChange={() => onChange({ ...scope, restrictLocations })}
      />
      <span>
        <strong>{text(title)}</strong> <small className="muted">{text(note)}</small>
      </span>
    </label>
  )

  return (
    <fieldset className="member-scope">
      <legend>{text('members.scope.title')}</legend>
      {choice(false, 'members.scope.all', 'members.scope.all.note')}
      {choice(true, 'members.scope.some', 'members.scope.some.note')}
      {scope.restrictLocations && (
        <>
          <div className="member-scope-list">
            <p className="muted">{text('members.scope.count', { n: chosen, of: listed.length })}</p>
            {listed.map((warehouse) => (
              <label key={warehouse.id}>
                <input
                  type="checkbox"
                  checked={scope.warehouseIds.includes(warehouse.id)}
                  onChange={(event) =>
                    onChange({
                      ...scope,
                      warehouseIds: event.target.checked
                        ? [...scope.warehouseIds, warehouse.id]
                        : scope.warehouseIds.filter((id) => id !== warehouse.id),
                    })
                  }
                />
                <span className="muted">{warehouse.code}</span> {warehouse.name}
              </label>
            ))}
          </div>
          {chosen === 0 && (
            <p role="note" className="dialog-note">
              {required ? (
                <strong>{text('members.scope.chooseOne')}</strong>
              ) : (
                <>
                  <strong>{text('members.scope.none')}.</strong> {text('members.scope.none.text')}
                </>
              )}
            </p>
          )}
          <p className="dialog-note">{text('members.scope.effect.closed')}</p>
        </>
      )}
    </fieldset>
  )
}
