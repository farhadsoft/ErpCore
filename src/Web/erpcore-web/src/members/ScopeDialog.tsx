import { useState, type FormEvent, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { LeaveDialog } from '../components/LeaveDialog'
import { isSaveKey } from '../components/shellKeys'
import { DocumentDialog } from '../documents/DocumentDialog'
import { message, type MessageKey } from '../i18n/locale'
import type { WarehouseName } from '../sales/api'
import { useUnsavedChanges } from '../unsaved'
import type { Member, Scope } from './api'
import { ScopeFields, sentScope } from './ScopeFields'

/** The warehouses of one member (GH #620). Saving replaces the member's whole choice. */
export function ScopeDialog({
  member,
  warehouses,
  onSave,
  onClose,
}: {
  member: Member
  warehouses: WarehouseName[]
  onSave: (scope: Scope) => void
  onClose: () => void
}) {
  const intl = useIntl()
  const [scope, setScope] = useState<Scope>({
    restrictLocations: member.restrictLocations,
    warehouseIds: member.warehouseIds,
  })
  const [leaving, setLeaving] = useState(false)
  const stored = sentScope(member, warehouses)
  const wanted = sentScope(scope, warehouses)
  const changed =
    wanted.restrictLocations !== stored.restrictLocations || wanted.warehouseIds.join() !== stored.warehouseIds.join()
  useUnsavedChanges(changed)

  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const close = () => (changed ? setLeaving(true) : onClose())

  function save(event: FormEvent) {
    event.preventDefault()
    onSave(wanted)
  }

  function onKey(event: KeyboardEvent<HTMLFormElement>) {
    if (!isSaveKey(event.nativeEvent)) return
    event.preventDefault()
    if (changed && !event.repeat) event.currentTarget.requestSubmit()
  }

  return (
    <>
      <DocumentDialog title={text('members.scope.dialog', { email: member.email })} onClose={close}>
        <form onSubmit={save} onKeyDown={onKey}>
          <ScopeFields scope={scope} onChange={setScope} warehouses={warehouses} held={member.warehouseIds} />
          <div className="modal-actions">
            <button type="submit" className="journal-button primary" disabled={!changed} aria-keyshortcuts="Control+S">
              {text('members.roles.save')}
              <kbd aria-hidden="true">Ctrl+S</kbd>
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
