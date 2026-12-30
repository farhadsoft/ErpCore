import { Fragment, useRef, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { OffToolbar } from '../components/OffToolbar'
import { pinnedBar } from '../components/pinnedBar'
import { SoonButton } from '../components/Soon'
import { useShellKey } from '../components/shellKeys'
import { usePhone } from '../components/usePhone'
import { MoreMenu, type MoreItem } from '../documents/MoreMenu'
import { message, type MessageKey } from '../i18n/locale'

/**
 * What a toolbar action does right now. `live` runs; `off` is disabled because of the data (nothing selected, a posted document)
 * and says why: it is `aria-disabled`, keyboard-reachable and does nothing.
 */
export type JournalAction =
  /** `label` replaces the button's usual name, for a toggle such as taking a deletion mark off again, or a list's own word. */
  /** `deletesDraft`: this list's Del removes a draft for good, and the key bar says so instead of "mark for deletion". */
  /** `pays`: this list's Ins pays instead of creating, and the key bar says so. */
  (
    | { kind: 'live'; onClick: () => void; busy?: boolean; label?: MessageKey }
    | { kind: 'off'; reason: string; label?: MessageKey }
  ) & { deletesDraft?: boolean; pays?: boolean }

/** A journal names only the actions it really has; the others get no button and no key. */
export type JournalActions = {
  create?: JournalAction
  importFile?: JournalAction
  copy?: JournalAction
  open?: JournalAction
  post?: JournalAction
  markDeleted?: JournalAction
  reverse?: JournalAction
  print?: JournalAction
}

type ActionName = keyof JournalActions

const ORDER: ReadonlyArray<readonly [ActionName, MessageKey]> = [
  ['create', 'journal.action.create'],
  ['importFile', 'openingFile.button'],
  ['copy', 'journal.action.copy'],
  ['open', 'journal.action.open'],
  ['post', 'journal.action.post'],
  ['markDeleted', 'journal.action.markDeleted'],
  ['reverse', 'journal.action.reverse'],
  ['print', 'journal.action.print'],
]

/** The keys of the actions that have one: the hint printed on the button and the `KeyboardEvent.key` that runs it. */
const KEYS: Partial<Record<ActionName, { hint: string; key: string }>> = {
  create: { hint: 'Ins', key: 'Insert' },
  copy: { hint: 'F9', key: 'F9' },
  open: { hint: 'F2', key: 'F2' },
  markDeleted: { hint: 'Del', key: 'Delete' },
}

/** A key pressed while typing belongs to the field. */
const isTyping = (target: EventTarget | null) =>
  target instanceof HTMLElement && (target.matches('input, textarea, select') || target.isContentEditable)

/** A list that opens with the cursor in its search (ERPCO-882) marks that box: Ins, F2 and F9 mean nothing to it and still run the buttons. */
const isListShortcut = ({ target, key }: KeyboardEvent) =>
  target instanceof HTMLElement && target.dataset.listKeys !== undefined && ['Insert', 'F2', 'F9'].includes(key)

/** The journal's button row: the actions it has, which row they act on, then the column and export slots. */
export function JournalToolbar({
  actions,
  selected,
  chosen,
  columns,
  exports,
}: {
  actions: JournalActions
  /** How the selected row is named, where the journal can say it. */
  selected?: string | null
  /** A row of the list is chosen. Only a journal says so, and only its row turns into the phone's bar: a record list keeps this one. */
  chosen?: boolean
  /** The column chooser, where the journal has one. */
  columns?: ReactNode
  /** The list's download links, where it has an export route. */
  exports?: ReactNode
}) {
  const intl = useIntl()
  const bar = useRef<HTMLDivElement>(null)
  const phone = usePhone()

  useShellKey((event) => {
    if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey || (isTyping(event.target) && !isListShortcut(event))) return false
    const name = ORDER.find(([candidate]) => KEYS[candidate]?.key === event.key)?.[0]
    const action = name && actions[name]
    if (!action) return false
    if (action.kind === 'live' && !action.busy && !event.repeat) action.onClick()
    // An off button says why when its key is pressed, as when it is clicked (GH #820).
    if (action.kind === 'off' && !event.repeat) bar.current?.querySelector<HTMLElement>(`[aria-keyshortcuts="${event.key}"]`)?.click()
    return true
  })

  // A phone's filter row holds the columns and the downloads (ERPCO-927).
  if (phone && chosen !== undefined) return <PhoneBar actions={actions} selected={selected} chosen={chosen} />

  // A list with no action, column choice or export has no bar at all (GH #820).
  if (!ORDER.some(([name]) => actions[name]) && !selected && !columns && !exports) return null

  return (
    <OffToolbar
      ref={bar}
      keepPlace={ORDER.some(([name]) => actions[name])}
      className="journal-toolbar list-toolbar"
      role="toolbar"
      aria-label={intl.formatMessage(message('journal.toolbar'))}
    >
      {ORDER.map(([name, key], index) => {
        const action = actions[name]
        if (!action) return null
        const shortcut = KEYS[name]
        const className = name === 'create' ? 'journal-button primary' : 'journal-button'
        const content = (
          <>
            {intl.formatMessage(message(action.label ?? key))}
            {shortcut && <kbd aria-hidden="true">{shortcut.hint}</kbd>}
          </>
        )
        const button =
          action.kind === 'off' ? (
            <SoonButton className={className} reason={action.reason} shortcut={shortcut?.key}>
              {content}
            </SoonButton>
          ) : (
            <button
              type="button"
              className={className}
              disabled={action.busy}
              aria-keyshortcuts={shortcut?.key}
              onClick={action.onClick}
            >
              {content}
            </button>
          )
        return (
          <Fragment key={name}>
            {name === 'print' && ORDER.slice(0, index).some(([other]) => actions[other]) && (
              <span className="journal-separator" aria-hidden="true" />
            )}
            {button}
          </Fragment>
        )
      })}
      {actions.markDeleted?.deletesDraft && <span hidden data-deletes-draft />}
      {actions.create?.pays && <span hidden data-insert-pays />}
      <span className="journal-toolbar-end">
        {selected && <span className="muted">{intl.formatMessage(message('journal.selected'), { name: selected })}</span>}
        {columns}
        {exports}
      </span>
    </OffToolbar>
  )
}

/**
 * The bar at the foot of a journal on a phone (ERPCO-927): "Yarat" alone while no card is chosen; with one, also the one of
 * "Təsdiqlə" and "Çap" that works, and "Daha çox" with the rest. No button stands greyed: the menu says why one does not work.
 */
function PhoneBar({ actions, selected, chosen }: { actions: JournalActions; selected?: string | null; chosen: boolean }) {
  const intl = useIntl()
  const create = actions.create?.kind === 'live' ? actions.create : null
  const main = chosen ? (['post', 'print'] as const).find((name) => actions[name]?.kind === 'live') : undefined
  // Loading from a file needs no row: it stands with the other file actions, on the filter screen.
  const rest: MoreItem[] = !chosen
    ? []
    : ORDER.flatMap(([name, key]) => {
        const action = actions[name]
        if (!action || name === 'importFile' || name === main || (name === 'create' && create)) return []
        return [
          {
            id: name,
            label: action.label ?? key,
            offReason: action.kind === 'off' ? action.reason : null,
            onChoose: () => {
              if (action.kind === 'live' && !action.busy) action.onClick()
            },
          },
        ]
      })
  if (!create && !main && rest.length === 0) return null

  const button = (name: ActionName, className: string) => {
    const action = actions[name]
    if (action?.kind !== 'live') return null
    const key = action.label ?? ORDER.find(([candidate]) => candidate === name)![1]
    return (
      <button
        type="button"
        className={className}
        disabled={action.busy}
        aria-keyshortcuts={KEYS[name]?.key}
        onClick={action.onClick}
      >
        {intl.formatMessage(message(key))}
      </button>
    )
  }

  return (
    <div
      ref={pinnedBar}
      className="journal-toolbar list-toolbar phone-list-bar"
      role="toolbar"
      aria-label={intl.formatMessage(message('journal.toolbar'))}
    >
      {chosen && selected && (
        <span className="muted phone-list-bar-selected">{intl.formatMessage(message('journal.selected'), { name: selected })}</span>
      )}
      {button('create', 'journal-button primary')}
      {main && button(main, 'journal-button')}
      {rest.length > 0 && <MoreMenu items={rest} busy={false} />}
      {actions.markDeleted?.deletesDraft && <span hidden data-deletes-draft />}
      {actions.create?.pays && <span hidden data-insert-pays />}
    </div>
  )
}
