import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { useShellKey } from '../components/shellKeys'
import { EmptyState } from '../components/states'
import { useWindowState } from '../components/windowContext'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { useWarehouses } from '../inventory/useWarehouses'
import { listMembers, type Member } from '../members/api'
import { listEmployees, type Employee } from './api'
import { EmployeeForm } from './EmployeeForm'

/** The employee list (decision 47): who can be named on a document. Only the name is kept about a person. */
export function Employees() {
  const intl = useIntl()
  const { visit } = useWindowState()
  // Hides the controls; the host checks every call.
  const { user } = useAuth()
  // A member limited to some shops reads the list but changes no record (GH #620).
  const manage = can(user, 'identity.employees.manage') && !isLimited(user)
  const warehouses = useWarehouses()
  const [employees, setEmployees] = useState<Employee[] | null>(null)
  // Empty for someone who may not read the users: the logins are then not shown, and cannot be changed by mistake.
  const [members, setMembers] = useState<Member[]>([])
  const [loadError, setLoadError] = useState<{ cause: unknown } | null>(null)
  const [version, setVersion] = useState(0)
  const [open, setOpen] = useState<{ employee: Employee | null } | null>(null)
  const [saved, setSaved] = useState(false)

  const reasonOf = useReason()
  const text = (id: MessageKey) => intl.formatMessage(message(id))

  useEffect(() => {
    const abort = new AbortController()
    listEmployees(abort.signal).then(
      (list) => {
        if (abort.signal.aborted) return
        setEmployees(list)
        setLoadError(null)
      },
      (cause: unknown) => {
        if (abort.signal.aborted) return
        setLoadError({ cause })
      },
    )
    listMembers(abort.signal).then(
      (list) => !abort.signal.aborted && setMembers(list),
      () => undefined,
    )
    return () => abort.abort()
  }, [version, visit])

  const add = () => {
    setSaved(false)
    setOpen({ employee: null })
  }

  useShellKey((event) => {
    if (event.key !== 'Insert' || !manage) return false
    if (!event.repeat) add()
    return true
  })

  const warehouseName = (id: string | null) =>
    id === null ? text('employees.allWarehouses') : (warehouses.find((warehouse) => warehouse.id === id)?.name ?? '')
  const email = (userId: string | null) => members.find((member) => member.userId === userId)?.email ?? ''

  return (
    <section className="records journal employees" aria-busy={employees === null && loadError === null}>
      <div className="journal-heading">
        <h2>{text('nav.item.employees')}</h2>
      </div>
      {manage && employees !== null && employees.length > 0 && (
        <div className="journal-toolbar">
          <button type="button" className="journal-button primary" aria-keyshortcuts="Insert" onClick={add}>
            {text('employees.add')}
            <kbd aria-hidden="true">Ins</kbd>
          </button>
        </div>
      )}

      {saved && <p role="status">{text('form.saved')}</p>}
      {loadError && (
        <p role="alert" className="error">
          <span>{reasonOf(loadError.cause)}</span>
          <button type="button" className="inline-action" onClick={() => setVersion(version + 1)}>
            {text('journal.retry')}
          </button>
        </p>
      )}
      {employees === null && loadError === null && (
        <p className="muted" role="status">
          {text('sales.list.loading')}
        </p>
      )}

      {employees && (
        <>
          {employees.length > 0 && (
          <table className="journal-table" data-cards>
            <thead>
              <tr>
                <th>{text('employees.column.name')}</th>
                <th>{text('employees.column.warehouse')}</th>
                <th>{text('employees.column.signIn')}</th>
                <th>{text('employees.column.active')}</th>
              </tr>
            </thead>
            <tbody>
              {employees.map((employee) => (
                <tr key={employee.id}>
                  <td data-card="title">
                    {manage ? (
                      <button
                        type="button"
                        className="journal-number"
                        onClick={() => {
                          setSaved(false)
                          setOpen({ employee })
                        }}
                      >
                        {employee.name}
                      </button>
                    ) : (
                      employee.name
                    )}
                    {!employee.isActive && <span className="tag employee-inactive">{text('employees.inactive')}</span>}
                  </td>
                  <td data-label={text('employees.column.warehouse')}>{warehouseName(employee.warehouseId)}</td>
                  <td data-label={text('employees.column.signIn')} data-empty={!email(employee.userId) || undefined}>
                    {email(employee.userId)}
                  </td>
                  <td data-card="skip">
                    {employee.isActive ? (
                      <span role="img" aria-label={text('employees.column.active')}>
                        ✓
                      </span>
                    ) : (
                      <span className="tag">{text('employees.inactive')}</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          )}
          {employees.length === 0 && (
            <EmptyState title={text('employees.empty')}>
              {manage && (
                <button type="button" className="journal-button primary" onClick={add}>
                  {text('employees.add')}
                </button>
              )}
            </EmptyState>
          )}
          <p className="muted">{text('employees.onlyName')}</p>
        </>
      )}

      {open && (
        <EmployeeForm
          employee={open.employee}
          warehouses={warehouses}
          members={members}
          others={(employees ?? []).filter((other) => other.id !== open.employee?.id)}
          onClose={() => setOpen(null)}
          onSaved={() => {
            setOpen(null)
            setSaved(true)
            setVersion((current) => current + 1)
          }}
        />
      )}
    </section>
  )
}
