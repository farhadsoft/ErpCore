import { useSyncExternalStore } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { useNavigation } from '../useNavigation'

/** The keys of a document form, in the order the status bar names them. */
const FORM_KEYS: [string, string, MessageKey][] = [
  ['F4', 'F4', 'status.picker'],
  ['Insert', 'Ins', 'status.addLine'],
  ['F2', 'F2', 'status.editCell'],
  ['Delete', 'Del', 'status.deleteLine'],
  ['Control+S', 'Ctrl+S', 'status.save'],
  ['Control+Enter', 'Ctrl+Enter', 'status.postClose'],
  ['Escape', 'Esc', 'status.close'],
]

/** The keys of a record card, in the order the status bar names them. */
const CARD_KEYS: [string, string, MessageKey][] = [
  ['Insert', 'Ins', 'status.addPrice'],
  ['F9', 'F9', 'status.copyRow'],
  ['Control+S', 'Ctrl+S', 'status.save'],
  ['Control+Enter', 'Ctrl+Enter', 'status.saveClose'],
  ['Escape', 'Esc', 'status.close'],
]

/** The keys of a partner card: its two tables take the row keys. */
const PARTNER_KEYS: [string, string, MessageKey][] = [
  ['Insert', 'Ins', 'status.addRow'],
  ['F2', 'F2', 'status.editRow'],
  ['Delete', 'Del', 'status.deleteRow'],
  ['F9', 'F9', 'status.copyRow'],
  ['Control+S', 'Ctrl+S', 'status.save'],
  ['Control+Enter', 'Ctrl+Enter', 'status.saveClose'],
  ['Escape', 'Esc', 'status.close'],
]

/**
 * What on screen takes a key: a list row (Enter opens, Space selects, the arrows move), an open document form, and the controls
 * that name their shortcut. One string, so an unchanged page changes nothing.
 */
const onScreen = (selector: string) =>
  Array.from(document.querySelectorAll(selector)).filter((found) => !found.closest('.window-pane[hidden]'))

const pageKeys = () =>
  [
    // The lines of a document are not a list: their keys are the form's.
    onScreen('main tr[tabindex]').some((row) => !row.closest('.document')) ? 'rows' : '',
    onScreen('main .document').length > 0 ? 'form' : '',
    onScreen('main .product-card .card-form').length > 0 ? 'card' : '',
    onScreen('main .partner-card').length > 0 ? 'partner' : '',
    // These two have rows with keys of their own: nothing to open or select there.
    onScreen('main .members').length > 0 ? 'members' : '',
    onScreen('main .audit').length > 0 ? 'audit' : '',
    onScreen('main [data-deletes-draft]').length > 0 ? 'drafts' : '',
    onScreen('main [data-insert-pays]').length > 0 ? 'pays' : '',
    ...['F9', ...FORM_KEYS.map(([key]) => key)].filter((key) => onScreen(`main [aria-keyshortcuts="${key}"]`).length > 0),
  ].join(' ')

function watchPage(onChange: () => void) {
  const observer = new MutationObserver(onChange)
  // `hidden`: switching windows adds and removes nothing.
  observer.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['hidden'] })
  return () => observer.disconnect()
}

type StatusBarProps = {
  /** Whose session this is; absent when signed out, and then there is no search to point at. */
  email?: string
}

/** The foot of the window: the keys that work here (only ones that do), and who is signed in. */
export function StatusBar({ email }: StatusBarProps) {
  const intl = useIntl()
  const { sections } = useNavigation()
  const keys = useSyncExternalStore(watchPage, pageKeys).split(' ')
  const rows = keys.includes('rows')
  const hints: [string, MessageKey][] = sections.length > 0 ? [[`Alt+1…${sections.length}`, 'status.sections']] : []
  if (email) hints.push(['Ctrl+F', 'status.search'])
  if (keys.includes('form')) {
    for (const [key, hint, label] of FORM_KEYS) if (keys.includes(key)) hints.push([hint, label])
  } else if (keys.includes('partner')) {
    for (const [key, hint, label] of PARTNER_KEYS) if (keys.includes(key)) hints.push([hint, label])
  } else if (keys.includes('card')) {
    for (const [key, hint, label] of CARD_KEYS) if (keys.includes(key)) hints.push([hint, label])
  } else if (keys.includes('members')) {
    if (keys.includes('Control+Enter')) hints.push(['Ctrl+Enter', 'status.invite'])
    if (keys.includes('F2')) hints.push(['F2', 'status.changeRoles'])
  } else if (keys.includes('audit')) {
    if (rows) hints.push(['→', 'status.details'], ['←', 'status.closeDetails'])
  } else {
    if (keys.includes('Insert')) hints.push(['Ins', keys.includes('pays') ? 'status.pay' : 'status.create'])
    if (rows) hints.push(['Enter', 'status.openRow'])
    if (keys.includes('F9')) hints.push(['F9', 'status.copyRow'])
    if (keys.includes('Delete')) hints.push(['Del', keys.includes('drafts') ? 'status.deleteDraft' : 'status.markRow'])
    if (keys.includes('Control+Enter')) hints.push(['Ctrl+Enter', 'status.generate'])
    if (keys.includes('Control+S')) hints.push(['Ctrl+S', 'status.save'])
  }
  if (rows && !keys.includes('members') && !keys.includes('audit')) {
    hints.push([intl.formatMessage(message('status.spaceKey')), 'status.selectRow'])
  }
  if (rows) hints.push(['↑↓', 'status.rows'])
  hints.push(['Tab', 'status.next'])

  return (
    <footer className="status-bar">
      <ul className="status-keys" aria-label={intl.formatMessage(message('status.shortcuts'))}>
        {hints.map(([key, label]) => (
          <li key={label}>
            <kbd>{key}</kbd>
            {intl.formatMessage(message(label))}
          </li>
        ))}
      </ul>
      {email && <span className="status-user">{email}</span>}
    </footer>
  )
}
