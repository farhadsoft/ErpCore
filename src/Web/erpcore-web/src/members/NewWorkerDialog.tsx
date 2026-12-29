import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { LeaveDialog } from '../components/LeaveDialog'
import { ProblemText } from '../components/ProblemText'
import { DocumentDialog } from '../documents/DocumentDialog'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import type { WarehouseName } from '../sales/api'
import { useUnsavedChanges } from '../unsaved'
import { createWorker, type GivenPassword, type Member, type NewWorker, type Role, type Scope, type WorkerFault } from './api'
import { roleHint, roleName } from './roleName'
import { limitSent, NO_CHOICE, type NewLimit } from './newLimit'
import { NewWorkerLimit } from './NewWorkerLimit'
import { REFUSALS } from './refusals'
import { startingScope } from './startingScope'
import { ScopeFields, sentScope } from './ScopeFields'
import { faultText, workerFaults } from './workerFaults'

const CASHIER = 'Cashier'

/**
 * A worker without email (ERPCO-782). `roles` are the ones such a worker may hold; a role in `blocked` is one the user cannot
 * give. A refusal stays in the dialog with everything typed; the first password goes to the caller, which shows it once.
 */
export function NewWorkerDialog({
  members,
  roles,
  blocked,
  warehouses,
  code,
  onCreated,
  onClose,
}: {
  members: Member[]
  roles: Role[]
  blocked: string[]
  warehouses: WarehouseName[] | null
  /** The company's sign-in code; null before its first worker. */
  code: string | null
  onCreated: (given: GivenPassword) => void
  onClose: () => void
}) {
  const intl = useIntl()
  const [personName, setPersonName] = useState('')
  const [userName, setUserName] = useState('')
  const [picked, setPicked] = useState<string[]>(() =>
    roles.some((role) => role.name === CASHIER) && !blocked.includes(CASHIER) ? [CASHIER] : [],
  )
  // Null until the person chooses: the choice then follows the roles.
  const [chosen, setChosen] = useState<Scope | null>(null)
  const [limit, setLimit] = useState<NewLimit>(NO_CHOICE)
  const [faults, setFaults] = useState<WorkerFault[]>([])
  // The roles the refused request held: the ticks may change after it.
  const [sent, setSent] = useState<string[]>([])
  const [failure, setFailure] = useState<string | null>(null)
  // Counts refusals, so that the same list is announced again.
  const [round, setRound] = useState(0)
  const [busy, setBusy] = useState(false)
  const [leaving, setLeaving] = useState(false)
  const form = useRef<HTMLFormElement>(null)
  const refusal = useRef<HTMLDivElement>(null)
  const id = useId()

  const scope = chosen ?? startingScope(picked, roles, warehouses)
  // Only a worker who may sell has a lowest price to set.
  const sells = roles.some((role) => picked.includes(role.name) && role.permissions.includes('sales.write'))
  const changed = personName !== '' || userName !== '' || limit.mode !== null
  useUnsavedChanges(changed)

  const reasonOf = useReason()
  const text = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  // While the server is making the account, closing would lose the only sight of its password.
  const close = () => {
    if (busy) return
    if (changed) setLeaving(true)
    else onClose()
  }

  // The button is at the foot of a long window and the refusal at its head: bring it into view, and the keyboard to it.
  useEffect(() => {
    refusal.current?.scrollIntoView?.({ block: 'nearest' })
    refusal.current?.focus({ preventScroll: true })
  }, [round, failure])

  function goTo(field: string) {
    const part = form.current?.querySelector<HTMLElement>(`[data-field="${field}"]`)
    // In a group of choices the tick boxes come first: for warehouses the first one, not "all warehouses".
    const control = part?.matches('input, select')
      ? part
      : (part?.querySelector<HTMLElement>('input[type="checkbox"]:not(:disabled)') ??
        part?.querySelector<HTMLElement>('input:not(:disabled)'))
    control?.focus()
  }

  function refuse(found: WorkerFault[]) {
    setFaults(found)
    setRound((count) => count + 1)
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    setFailure(null)
    const worker: NewWorker = {
      personName: personName.trim(),
      userName: userName.trim(),
      roles: picked,
      ...(scope.restrictLocations && warehouses ? sentScope(scope, warehouses) : {}),
      ...(sells && limit.mode === 'limit' ? { sellingLimit: limitSent(limit) } : {}),
    }
    setSent(worker.roles)
    const known = workerFaults(worker, members, sells ? limit : null)
    if (known.length > 0) return refuse(known)
    setFaults([])
    setBusy(true)
    try {
      const answer = await createWorker(worker)
      if ('given' in answer) onCreated(answer.given)
      else refuse(answer.faults)
    } catch (cause) {
      const refused = cause instanceof ProblemError || cause instanceof ForbiddenError
      const known = refused && cause.code ? REFUSALS[cause.code] : undefined
      setFailure(known ? text(known, { email: worker.userName }) : refused ? reasonOf(cause) : text('members.error.failed'))
    } finally {
      setBusy(false)
    }
  }

  const wrong = (field: string) => (faults.some((fault) => fault.field === field) ? true : undefined)
  // A company's limit has no field to go to: it is a sentence under the list, not a link.
  const linked = faults.filter((fault) => fault.field !== '')
  const limits = faults.filter((fault) => fault.field === '')
  const said = (fault: WorkerFault) => faultText(intl, fault, members, sent)

  return (
    <>
      <DocumentDialog title={text('members.worker.new')} onClose={close}>
        <form ref={form} className="worker-form" noValidate onSubmit={(event) => void save(event)}>
          {(faults.length > 0 || failure) && (
            <div role="alert" key={round} ref={refusal} tabIndex={-1} className="error worker-faults">
              <ProblemText
                said={{
                  text: faults.length > 0 ? text('members.worker.refused') : failure!,
                  items: linked.length > 0 ? linked.map(said) : undefined,
                  next: limits.length > 0 ? limits.map(said).join(' ') : undefined,
                }}
                onItem={(index) => goTo(linked[index].field)}
              />
            </div>
          )}
          <label>
            {text('members.worker.personName')}
            <input
              data-field="personName"
              maxLength={100}
              autoComplete="off"
              aria-invalid={wrong('personName')}
              value={personName}
              onChange={(event) => setPersonName(event.target.value)}
            />
          </label>
          <div className="worker-name">
            <label htmlFor={`${id}-name`}>{text('members.worker.userName')}</label>
            <span>
              <input
                id={`${id}-name`}
                data-field="userName"
                autoComplete="off"
                autoCapitalize="none"
                spellCheck={false}
                aria-invalid={wrong('userName')}
                aria-describedby={`${id}-rule`}
                value={userName}
                onChange={(event) => setUserName(event.target.value)}
              />
              {code && <span className="muted">@{code}</span>}
            </span>
            <small id={`${id}-rule`} className="muted">
              {text('members.worker.userName.rule')}
            </small>
          </div>
          <fieldset className="dialog-roles" data-field="roles">
            <legend>{text('members.invite.roles')}</legend>
            {roles.map((role) => {
              const off = blocked.includes(role.name)
              const hint = roleHint(intl, role)
              const hintId = hint ? `${id}-${role.id}-hint` : undefined
              const whyId = off ? `${id}-${role.id}-why` : undefined
              return (
                <div key={role.id}>
                  <label>
                    <input
                      type="checkbox"
                      checked={picked.includes(role.name)}
                      disabled={off}
                      aria-describedby={[hintId, whyId].filter(Boolean).join(' ') || undefined}
                      onChange={(event) =>
                        setPicked(event.target.checked ? [...picked, role.name] : picked.filter((name) => name !== role.name))
                      }
                    />
                    {roleName(intl, role.name)}
                  </label>
                  {hint && (
                    <p id={hintId} className="dialog-note">
                      {hint}
                    </p>
                  )}
                  {off && (
                    <p id={whyId} className="dialog-note">
                      {text('dialog.role.blocked')}
                    </p>
                  )}
                </div>
              )
            })}
            <p className="dialog-note">{text('members.worker.noAdmin')}</p>
          </fieldset>
          {warehouses && (
            <div data-field="warehouseIds">
              <ScopeFields scope={scope} onChange={setChosen} warehouses={warehouses} required />
            </div>
          )}
          {sells && <NewWorkerLimit value={limit} onChange={setLimit} version={round} wrong={wrong} />}
          <div className="modal-actions">
            <button type="submit" className="journal-button primary" disabled={busy}>
              {text('members.worker.create')}
            </button>
            <button type="button" className="journal-button" disabled={busy} onClick={close}>
              {text('members.cancel')}
              <kbd aria-hidden="true">Esc</kbd>
            </button>
          </div>
        </form>
      </DocumentDialog>
      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
    </>
  )
}
