import { useId, useState, useSyncExternalStore, type FormEvent } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { useWindowState } from '../components/windowContext'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import type { Employee } from './api'
import type { EmployeeChoice } from './useEmployeeChoice'

/*
 * The one picker of the employee on a document (ERPCO-548). A wide screen has an ordinary field, a phone has a row of names
 * above the post button. On a sale, and on a low phone screen, the chosen name stands alone beside the post button and opens
 * the list (ERPCO-762). Each form owns a choice (useEmployeeChoice) and hands it to these.
 */

/** How many names the row on a phone holds; the rest are behind "…". */
const IN_ROW = 3
/** Under this height the row of names would hide the line being typed, so it folds into one button. */
const LOW = '(max-height: 699px)'

const low = () => (typeof window.matchMedia === 'function' ? window.matchMedia(LOW) : null)

function watchHeight(changed: () => void) {
  const media = low()
  media?.addEventListener?.('change', changed)
  return () => media?.removeEventListener?.('change', changed)
}

/** An employee of no particular shop works at every one. */
const worksAt = (employee: Employee, warehouseId: string) =>
  !warehouseId || employee.warehouseId === null || employee.warehouseId === warehouseId

/** Whether there is a name to show at all: without the list and without a remembered name there is nothing to draw. */
const hasNames = (choice: EmployeeChoice) => choice.shown && (choice.chosen !== null || choice.people.length > 0)

/** The first name; the surname's initial only where two on screen are alike. */
function shortNames(names: string[]): string[] {
  const words = names.map((name) => name.trim().split(/\s+/))
  return words.map(([first, ...rest], index) =>
    rest.length > 0 && words.some(([other], at) => at !== index && other === first)
      ? `${first} ${rest[rest.length - 1][0]}.`
      : first,
  )
}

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

/** The row above the post button on a phone, or the chosen name beside it: where one line is asked for, or the screen is low. */
export function EmployeeBar({
  choice,
  warehouseId = '',
  oneLine = false,
}: {
  choice: EmployeeChoice
  warehouseId?: string
  oneLine?: boolean
}) {
  const intl = useIntl()
  const labelId = useId()
  const lowScreen = useSyncExternalStore(watchHeight, () => low()?.matches === true)
  const folded = oneLine || lowScreen
  const [row, setRow] = useState<string[]>([])
  const { chosen, people, recent } = choice
  const chosenId = chosen?.id ?? null
  const byId = new Map(people.map((person) => [person.id, person]))
  const here = people.filter((person) => worksAt(person, warehouseId))
  const onThisPlace = (id: string) => id === chosenId || here.some((person) => person.id === id)
  const wanted = [...new Set([chosenId, ...recent, ...here.map((person) => person.id)])]
    .filter((id): id is string => id !== null && byId.has(id) && onThisPlace(id))
    .slice(0, IN_ROW)
  // The names stay where they are while the form is open: a tap must not move them under the finger.
  const keeps =
    row.length === wanted.length && row.every((id) => byId.has(id) && onThisPlace(id)) && (!chosenId || !byId.has(chosenId) || row.includes(chosenId))
  const ids = keeps ? row : wanted
  if (!keeps && wanted.join() !== row.join()) setRow(wanted)

  if (!hasNames(choice)) return null

  const label = intl.formatMessage(message('employee.label'))
  if (folded) {
    const name = chosen ? shortNames([chosen.name])[0] : '—'
    return (
      <div className="employee-folded">
        <button
          type="button"
          aria-label={intl.formatMessage(message('employee.folded'), { name: chosen?.name ?? '—' })}
          onClick={choice.open}
        >
          <span>{label}</span>
          <strong>{name} ▾</strong>
        </button>
      </div>
    )
  }

  // A name the list does not hold (the own name after "Later", or a list that did not load) has its own button.
  const loose = chosen && !(chosenId && byId.has(chosenId)) ? chosen : null
  const inRow = ids.map((id) => byId.get(id)!).slice(0, loose ? IN_ROW - 1 : IN_ROW)
  const names = shortNames([...(loose ? [loose.name] : []), ...inRow.map((person) => person.name)])

  return (
    <div className="employee-quick" role="group" aria-labelledby={labelId}>
      <span id={labelId}>{label}</span>
      <div className="employee-names">
        {loose && (
          <button type="button" className="journal-button employee-name" aria-pressed>
            {names[0]}
          </button>
        )}
        {inRow.map((person, index) => (
          <button
            key={person.id}
            type="button"
            className="journal-button employee-name"
            aria-pressed={person.id === chosenId}
            onClick={() => choice.choose(person.id)}
          >
            {names[index + (loose ? 1 : 0)]}
          </button>
        ))}
        {people.length > 0 && (
          <button type="button" className="journal-button employee-all" aria-label={intl.formatMessage(message('employee.all'))} onClick={choice.open}>
            …
          </button>
        )}
      </div>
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
