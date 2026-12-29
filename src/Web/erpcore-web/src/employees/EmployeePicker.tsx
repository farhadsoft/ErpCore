import { useState, type FormEvent } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { Skeleton } from '../components/states'
import { useWindowState } from '../components/windowContext'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import type { Employee } from './api'
import type { EmployeeChoice } from './useEmployeeChoice'

/*
 * The one picker of the employee on a document (ERPCO-548). A wide screen has an ordinary field; on a phone the chosen name
 * stands beside the post button and opens the list (ERPCO-810). Each form owns a choice (useEmployeeChoice) and hands it to
 * these.
 */

/** An employee of no particular shop works at every one. */
const worksAt = (employee: Employee, warehouseId: string) =>
  !warehouseId || employee.warehouseId === null || employee.warehouseId === warehouseId

/** Whether there is a name to show at all: without the list and without a remembered name there is nothing to draw. */
const hasNames = (choice: EmployeeChoice) => choice.shown && (choice.chosen !== null || choice.people.length > 0)

/** The labelled field: a wide screen's header, and the return form. */
export function EmployeeSelect({
  choice,
  warehouseId = '',
  label = 'employee.label',
}: {
  choice: EmployeeChoice
  warehouseId?: string
  /** What a window calls the employee, when it is not "employee". */
  label?: MessageKey
}) {
  const intl = useIntl()
  if (!hasNames(choice)) return null
  const { chosen, people } = choice
  const listed = people.some((person) => person.id === chosen?.id)
  const here = people.filter((person) => worksAt(person, warehouseId))
  const others = people.filter((person) => !worksAt(person, warehouseId))
  const option = (person: Employee) => (
    <option key={person.id} value={person.id}>
      {person.name}
    </option>
  )

  return (
    <label className="field-employee">
      {intl.formatMessage(message(label))}
      <select value={(listed && chosen?.id) || ''} onChange={(event) => choice.choose(event.target.value)}>
        {!listed && <option value="">{chosen?.name ?? '—'}</option>}
        {here.length > 0 && others.length > 0 ? (
          <>
            <optgroup label={intl.formatMessage(message('employee.here'))}>{here.map(option)}</optgroup>
            <optgroup label={intl.formatMessage(message('employee.others'))}>{others.map(option)}</optgroup>
          </>
        ) : (
          people.map(option)
        )}
      </select>
    </label>
  )
}

/** The chosen name on a phone: one button in the pinned bar beside the post button, which opens the list. */
export function EmployeeBar({ choice }: { choice: EmployeeChoice }) {
  const intl = useIntl()
  if (!hasNames(choice)) return null
  const { chosen } = choice
  return (
    <div className="employee-folded">
      <button
        type="button"
        aria-label={intl.formatMessage(message('employee.folded'), { name: chosen?.name ?? '—' })}
        onClick={choice.open}
      >
        <span>{intl.formatMessage(message('employee.label'))}</span>
        <strong>{chosen ? chosen.name.trim().split(/\s+/)[0] : '—'} ▾</strong>
      </button>
    </div>
  )
}

/** The first-use question and the full list. A form draws this once, wherever its field or row stands. */
export function EmployeeDialogs({
  choice,
  warehouseId = '',
  place,
  title = 'employee.choose',
}: {
  choice: EmployeeChoice
  warehouseId?: string
  /** The shop or warehouse of the document, which heads its own names. */
  place?: string
  title?: MessageKey
}) {
  const { shown: onScreen } = useWindowState()
  // In a window that is not on screen the dialog waits (GH #477).
  if (!onScreen) return null
  if (choice.needsName) return <OwnName choice={choice} />
  return choice.list ? <FullList choice={choice} warehouseId={warehouseId} place={place} title={title} /> : null
}

function FullList({
  choice,
  warehouseId,
  place,
  title,
}: {
  choice: EmployeeChoice
  warehouseId: string
  place?: string
  title: MessageKey
}) {
  const intl = useIntl()
  const reason = useReason('journal.forbidden')
  const [everywhere, setEverywhere] = useState(false)
  const here = choice.people.filter((person) => worksAt(person, warehouseId))
  const others = choice.people.filter((person) => !worksAt(person, warehouseId))
  const refusal = choice.list?.refusal
  const rows = (people: Employee[]) => (
    <ul className="employee-list">
      {people.map((person) => (
        <li key={person.id}>
          <button type="button" aria-pressed={person.id === choice.chosen?.id} onClick={() => choice.choose(person.id)}>
            {person.name}
          </button>
        </li>
      ))}
    </ul>
  )

  return (
    <ModalOverlay className="modal-overlay" isOpen onOpenChange={(open) => !open && choice.close()}>
      <Modal className="modal employee-sheet">
        <Dialog className="modal-dialog">
          <div className="employee-head">
            <Heading slot="title">{intl.formatMessage(message(title))}</Heading>
            <Button className="journal-button" onPress={choice.close}>
              {intl.formatMessage(message('form.close'))}
            </Button>
          </div>
          {refusal && (
            <p role="alert" className="error">
              {refusal.code === 'inactive' && refusal.name
                ? intl.formatMessage(message('employee.refused.inactive'), { name: refusal.name })
                : intl.formatMessage(message('employee.refused.unknown'))}
            </p>
          )}
          {choice.unread === 'reading' && <Skeleton />}
          {choice.unread !== null && choice.unread !== 'reading' && (
            <>
              <p role="alert" className="error">
                {intl.formatMessage(message('journal.error'), { reason: reason(choice.unread.cause) })}
              </p>
              <Button className="journal-button" onPress={choice.readAgain}>
                {intl.formatMessage(message('journal.retry'))}
              </Button>
            </>
          )}
          {here.length > 0 && (
            <>
              {place && <p className="muted">{place}</p>}
              {rows(here)}
            </>
          )}
          {others.length > 0 &&
            (everywhere || here.length === 0 ? (
              <>
                <p className="muted">{intl.formatMessage(message('employee.others'))}</p>
                {rows(others)}
              </>
            ) : (
              <Button className="journal-button employee-others" onPress={() => setEverywhere(true)}>
                {intl.formatMessage(message('employee.others'))}
              </Button>
            ))}
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}

/** Asked once: no sign-in carries a person's name. */
function OwnName({ choice }: { choice: EmployeeChoice }) {
  const intl = useIntl()
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<MessageKey | null>(null)

  async function save(event: FormEvent) {
    event.preventDefault()
    // The window may stand inside a form of its own page.
    event.stopPropagation()
    const typed = name.trim()
    if (!typed || typed.length > 100) return setError('employees.error.name')
    setBusy(true)
    setError(null)
    try {
      await choice.saveName(typed)
    } catch (cause) {
      setError(cause instanceof ProblemError && cause.status === 400 ? 'employees.error.name' : 'employees.error.failed')
      setBusy(false)
    }
  }

  return (
    <ModalOverlay className="modal-overlay" isOpen onOpenChange={(open) => !open && choice.later()}>
      <Modal className="modal employee-sheet">
        <Dialog className="modal-dialog">
          <form className="employee-own" onSubmit={save} noValidate>
            <Heading slot="title">{intl.formatMessage(message('employee.name.title'))}</Heading>
            <label>
              {intl.formatMessage(message('employee.name.field'))}
              <input type="text" autoFocus maxLength={100} value={name} onChange={(event) => setName(event.target.value)} />
            </label>
            <p className="muted">{intl.formatMessage(message('employee.name.hint'))}</p>
            {error && (
              <p role="alert" className="error">
                {intl.formatMessage(message(error))}
              </p>
            )}
            <button type="submit" className="journal-button primary" disabled={busy}>
              {intl.formatMessage(message('form.action.save'))}
            </button>
            <Button className="journal-button" onPress={choice.later}>
              {intl.formatMessage(message('employee.name.later'))}
            </Button>
            <p className="muted">{intl.formatMessage(message('employee.name.laterHint'))}</p>
          </form>
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}
