import { useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { LeaveDialog } from '../components/LeaveDialog'
import { DocumentDialog } from '../documents/DocumentDialog'
import { message, type MessageKey } from '../i18n/locale'
import { useUnsavedChanges } from '../unsaved'
import type { Member, Role } from './api'
import { roleHint, roleName } from './roleName'

/**
 * The roles of one member. `roles` is what may be offered; saving replaces the member's whole list, and the server checks every
 * role in it, so a ticked role in `blocked` (one the user cannot give) has to be unticked first.
 */
export function RolesDialog({
  member,
  roles,
  known,
  blocked,
  onSave,
  onClose,
}: {
  member: Member
  roles: Role[]
  /** Every role of the company with what it holds, also those that may not be offered. */
  known: Role[]
  blocked: string[]
  onSave: (roles: string[]) => void
  onClose: () => void
}) {
  const intl = useIntl()
  const [picked, setPicked] = useState(member.roles)
  const [leaving, setLeaving] = useState(false)
  const whyId = useId()
  const changed = picked.length !== member.roles.length || picked.some((name) => !member.roles.includes(name))
  const inTheWay = picked.filter((name) => blocked.includes(name))
  // A role that cannot be given is shown too, switched off with the reason; one already held can still be taken away.
  const listed = [
    ...roles,
    ...blocked.filter((name) => !roles.some((role) => role.name === name)).map((name) => known.find((role) => role.name === name) ?? { id: name, name, permissions: [] }),
  ]
  useUnsavedChanges(changed)

  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const close = () => (changed ? setLeaving(true) : onClose())

  function save(event: FormEvent) {
    event.preventDefault()
    onSave(picked)
  }

  return (
    <>
      <DocumentDialog title={text('members.roles.title', { email: member.email })} onClose={close}>
        <form onSubmit={save}>
          <fieldset className="dialog-roles">
            <legend>{text('members.invite.roles')}</legend>
            {listed.map((role) => {
              const off = blocked.includes(role.name) && !member.roles.includes(role.name)
              const why = blocked.includes(role.name) ? `${whyId}-${role.id}` : undefined
              const hint = roleHint(intl, role)
              const hintId = hint ? `${whyId}-${role.id}-hint` : undefined
              return (
                <div key={role.id}>
                  <label>
                    <input
                      type="checkbox"
                      checked={picked.includes(role.name)}
                      disabled={off}
                      aria-describedby={[hintId, why].filter(Boolean).join(' ') || undefined}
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
                  {why && (
                    <p id={why} className="dialog-note">
                      {text('dialog.role.blocked')}
                    </p>
                  )}
                </div>
              )
            })}
          </fieldset>
          {inTheWay.length > 0 && (
            <p role="alert" className="error">
              {text('members.roles.untick', { roles: inTheWay.map((name) => roleName(intl, name)).join(', ') })}
            </p>
          )}
          <div className="modal-actions">
            <button type="submit" className="journal-button" disabled={!changed || inTheWay.length > 0}>
              {text('members.roles.save')}
              <kbd aria-hidden="true">Enter</kbd>
            </button>
            <button type="button" className="journal-button" onClick={close}>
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
