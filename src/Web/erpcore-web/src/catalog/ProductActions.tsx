import { useRef, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useShellKey } from '../components/shellKeys'
import { message, type MessageKey } from '../i18n/locale'

/**
 * The buttons of the product card (UI redesign v1, Product.dc.html), inside its form: the two that save submit it, and say in
 * their value whether the card stays open. Every key here has its button.
 */
export function ProductActions({
  busy,
  onCopy,
  onClose,
  extra,
  readOnly = false,
}: {
  busy: boolean
  onCopy?: () => void
  onClose: () => void
  /** A card's own action, before Copy. */
  extra?: ReactNode
  /** The member may not save this card: no Save buttons, and so no keys for them. */
  readOnly?: boolean
}) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const saveAndClose = useRef<HTMLButtonElement>(null)
  const save = useRef<HTMLButtonElement>(null)

  useShellKey((event) => {
    if (event.altKey || event.shiftKey || event.metaKey) return false
    if (event.ctrlKey) {
      // The physical key: the Ukrainian layout writes another letter there.
      const button = event.key === 'Enter' ? saveAndClose.current : event.code === 'KeyS' ? save.current : null
      if (!button) return false
      if (!event.repeat) button.click()
      return true
    }
    if (event.key === 'F9' && onCopy) {
      onCopy()
      return true
    }
    if (event.key === 'Escape') {
      onClose()
      return true
    }
    return false
  })

  return (
    <div className="journal-toolbar list-toolbar">
      {!readOnly && (
        <>
          <button ref={saveAndClose} type="submit" value="close" className="journal-button primary" disabled={busy} aria-keyshortcuts="Control+Enter">
            {t('product.saveClose')}
            <kbd aria-hidden="true">Ctrl+Enter</kbd>
          </button>
          <button ref={save} type="submit" value="stay" className="journal-button" disabled={busy} aria-keyshortcuts="Control+S">
            {t('record.save')}
            <kbd aria-hidden="true">Ctrl+S</kbd>
          </button>
          <span className="journal-separator" aria-hidden="true" />
        </>
      )}
      {extra}
      {onCopy && (
        <button type="button" className="journal-button" aria-keyshortcuts="F9" onClick={onCopy}>
          {t('journal.action.copy')}
          <kbd aria-hidden="true">F9</kbd>
        </button>
      )}
      <button type="button" className="journal-button close-link" aria-keyshortcuts="Escape" onClick={onClose}>
        {t('product.close')}
        <kbd aria-hidden="true">Esc</kbd>
      </button>
    </div>
  )
}
