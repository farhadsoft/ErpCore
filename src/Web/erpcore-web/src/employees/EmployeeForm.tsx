import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useFormValidation } from '../components/formValidation'
import { LeaveDialog } from '../components/LeaveDialog'
import { DocumentDialog } from '../documents/DocumentDialog'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import type { Warehouse } from '../journal/api'
import type { Member } from '../members/api'
import { ProblemError } from '../metadata/api'
import { useUnsavedChanges } from '../unsaved'
import { saveEmployee, type Employee, type EmployeeInput } from './api'

const REFUSALS: Partial<Record<string, MessageKey>> = {
  'identity.employee_name_invalid': 'employees.error.name',
  'identity.employee_user_taken': 'employees.error.userTaken',
  'identity.employee_user_not_member': 'employees.error.notMember',
  'identity.employee_warehouse_unknown': 'employees.error.warehouse',
  'identity.employee_not_found': 'employees.error.gone',
}

const inputOf = (employee: Employee | null): EmployeeInput => ({
  name: employee?.name ?? '',
  warehouseId: employee?.warehouseId ?? null,
  userId: employee?.userId ?? null,
  isActive: employee?.isActive ?? true,
})

/** One employee: name, shop or warehouse, the login that is theirs, and whether they still work here. */
export function EmployeeForm({
  employee,
  warehouses,
  members,
  others,
  onSaved,
  onClose,
}: {
  employee: Employee | null
  warehouses: Warehouse[]
  members: Member[]
  /** The rest of the list, to say who has a sign-in already. */
  others: Employee[]
  onSaved: () => void
  onClose: () => void
}) {
  const intl = useIntl()
  const validation = useFormValidation()
  const [draft, setDraft] = useState(() => inputOf(employee))
  const [leaving, setLeaving] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const changed = JSON.stringify(draft) !== JSON.stringify(inputOf(employee))
  useUnsavedChanges(changed)

  const reasonOf = useReason()
  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const edit = (patch: Partial<EmployeeInput>) => setDraft((current) => ({ ...current, ...patch }))
  const close = () => (changed ? setLeaving(true) : onClose())

  async function save(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    setBusy(true)
    setError(null)
    try {
      await saveEmployee(employee?.id ?? null, draft)
      onSaved()
    } catch (cause) {
      const code = cause instanceof ProblemError ? (cause.code ?? '') : ''
      const known = REFUSALS[code]
      const holder = code === 'identity.employee_user_taken' ? others.find((other) => other.userId === draft.userId) : undefined
      setError(
        holder
          ? text('employees.error.userTakenBy', { name: holder.name })
          : known
            ? text(known)
            : cause instanceof ProblemError || cause instanceof ForbiddenError
              ? reasonOf(cause)
              : text('employees.error.failed'),
      )
      setBusy(false)
    }
  }

  // A login that is nobody's to choose any more (a revoked member) is still shown while it is the stored one.
  const logins = members.filter((member) => member.status !== 'Revoked' || member.userId === draft.userId)
  const unlisted = (id: string | null, listed: boolean) =>
    id !== null && !listed ? <option value={id}>{text('employees.form.unlisted')}</option> : null

  return (
    <>
      <DocumentDialog title={text(employee ? 'employees.form.title' : 'employees.form.titleNew')} onClose={close}>
        <form {...validation.form((event) => void save(event))}>
          {validation.alert}
          {error && (
            <p role="alert" className="error">
              {error}
            </p>
          )}
          <fieldset className="form-body dialog-fields" disabled={busy}>
            <label>
              {text('employees.column.name')}
              <input
                type="text"
                autoComplete="off"
                autoFocus
                required
                maxLength={100}
                value={draft.name}
                onChange={(event) => edit({ name: event.target.value })}
              />
            </label>
            <label>
              {text('employees.column.warehouse')}
              <select value={draft.warehouseId ?? ''} onChange={(event) => edit({ warehouseId: event.target.value || null })}>
                <option value="">{text('employees.allWarehouses')}</option>
                {warehouses
                  .filter((warehouse) => warehouse.isActive || warehouse.id === draft.warehouseId)
                  .map((warehouse) => (
                    <option key={warehouse.id} value={warehouse.id}>
                      {warehouse.name}
                    </option>
                  ))}
                {unlisted(draft.warehouseId, warehouses.some((warehouse) => warehouse.id === draft.warehouseId))}
              </select>
            </label>
            <label>
              {text('employees.form.signIn')}
              <select value={draft.userId ?? ''} onChange={(event) => edit({ userId: event.target.value || null })}>
                <option value="">{text('employees.form.noSignIn')}</option>
                {logins.map((member) => (
                  <option key={member.userId} value={member.userId}>
                    {member.email}
                  </option>
                ))}
                {unlisted(draft.userId, logins.some((member) => member.userId === draft.userId))}
              </select>
            </label>
            <p className="dialog-note">{text('employees.form.signInHint')}</p>
            <label className="journal-toggle check">
              <input type="checkbox" checked={draft.isActive} onChange={(event) => edit({ isActive: event.target.checked })} />
              {text('employees.column.active')}
            </label>
            <p className="dialog-note">{text('employees.form.noDelete')}</p>
            <p className="dialog-note">{text('employees.form.rename')}</p>
          </fieldset>
          <div className="modal-actions">
            <button type="submit" className="journal-button primary" disabled={busy}>
              {text('form.action.save')}
              <kbd aria-hidden="true">Enter</kbd>
            </button>
            <button type="button" className="journal-button" onClick={close}>
              {text('employees.form.cancel')}
              <kbd aria-hidden="true">Esc</kbd>
            </button>
          </div>
        </form>
      </DocumentDialog>
      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
    </>
  )
}
