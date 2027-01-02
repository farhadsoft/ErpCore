import type { ReactNode, RefObject } from 'react'
import { useIntl } from 'react-intl'
import { SoonButton } from '../components/Soon'
import { useShellKey } from '../components/shellKeys'
import { message } from '../i18n/locale'
import type { NotKept } from '../kept/keptForm'
import { StateIcon, type RowState } from '../journal/StatusMark'

/** The title line of a document form: what it is, its date and state, and whether it holds unsaved changes. */
export function DocumentHeading({
  title,
  date,
  status,
  unsaved,
  saved,
  note,
  kept,
}: {
  title: string
  /** Shown after the title, already formatted. */
  date?: string | null
  status?: { state: RowState; text: string } | null
  unsaved: boolean
  /** What a document with nothing unsaved says of itself, in the same place. */
  saved?: string
  /** A line under the title, such as the money held on an order. */
  note?: ReactNode
  /** What the device keeps of unsaved work, for the forms that are kept: or why it does not. */
  kept?: 'kept' | NotKept | null
}) {
  const intl = useIntl()
  return (
    <div className="document-heading">
      <div className="document-title">
        <h2>{title}</h2>
        {date && <span>, {date}</span>}
      </div>
      {status && (
        <span className="state document-status" data-state={status.state}>
          <StateIcon state={status.state} />
          {status.text}
        </span>
      )}
      {unsaved && (!kept || kept === 'kept') && <span className="muted">{intl.formatMessage(message(kept ? 'kept.status' : 'form.unsaved'))}</span>}
      {!unsaved && saved && <span className="muted">{saved}</span>}
      {note && <p className="document-note">{note}</p>}
      {kept && kept !== 'kept' && (
        <p role="alert" className="state-banner document-note">
          {intl.formatMessage(message(kept === 'signedOut' ? 'kept.signedOut' : 'kept.failed'))}
        </p>
      )}
    </div>
  )
}

/** The keys of a document form: what `aria-keyshortcuts` says and what is printed on the button. */
const SHORTCUTS = {
  postClose: { aria: 'Control+Enter', hint: 'Ctrl+Enter' },
  save: { aria: 'Control+S', hint: 'Ctrl+S' },
  close: { aria: 'Escape', hint: 'Esc' },
} as const

/** A button of the form's bar. With `offReason` it is visibly off, says why, and names no key. */
export function FormButton({
  text,
  shortcut,
  primary = false,
  offReason,
  busy = false,
  onClick,
}: {
  text: string
  shortcut?: keyof typeof SHORTCUTS
  primary?: boolean
  offReason?: string | null
  busy?: boolean
  onClick: () => void
}) {
  const className = primary ? 'journal-button primary' : shortcut === 'close' ? 'journal-button close-link' : 'journal-button'
  if (offReason) {
    return (
      <SoonButton className={className} reason={offReason} offKey={shortcut && SHORTCUTS[shortcut].aria}>
        {text}
      </SoonButton>
    )
  }
  const keys = shortcut ? SHORTCUTS[shortcut] : null
  return (
    <button type="button" className={className} disabled={busy} aria-keyshortcuts={keys?.aria} onClick={onClick}>
      {text}
      {keys && <kbd aria-hidden="true">{keys.hint}</kbd>}
    </button>
  )
}

/** True for a key pressed in the form, or with nothing focused; the side navigation and the top bar keep their own. */
export const inForm = (form: RefObject<HTMLElement | null>, target: EventTarget | null) =>
  target === document.body || (target instanceof Node && form.current?.contains(target) === true)

/**
 * Ctrl+Enter, Ctrl+S and Esc. A button that is off says why when its key is pressed (GH #820). Ctrl+Enter only asks the same question the button asks, and Enter alone does nothing. A key with
 * no action here is left to the browser; Ctrl+S is taken even when nothing is to be saved, so the page is never "saved".
 */
export function useDocumentKeys(
  form: RefObject<HTMLElement | null>,
  actions: { postClose?: () => void; save?: () => void; close?: () => void },
) {
  useShellKey((event) => {
    if (event.metaKey || event.altKey || event.shiftKey) return false
    if (event.ctrlKey) {
      // A Cyrillic layout gives another letter for the same key.
      const isSave = event.key.toLowerCase() === 's' || (event.code === 'KeyS' && !/^[a-z]$/i.test(event.key))
      const off = form.current?.querySelector<HTMLElement>(
        `[data-off-key="${event.key === 'Enter' ? SHORTCUTS.postClose.aria : isSave ? SHORTCUTS.save.aria : ''}"]`,
      )
      if (off) {
        if (!event.repeat) off.click()
        return true
      }
      const action = event.key === 'Enter' ? actions.postClose : isSave ? actions.save : undefined
      if (!action) return false
      if (!event.repeat) action()
      return true
    }
    if (event.key !== 'Escape' || !actions.close || !inForm(form, event.target)) return false
    if (!event.repeat) actions.close()
    return true
  })
}
