import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { moveFocus } from './arrowKeys'
import { Close } from './icons'
import { useNavigation } from '../useNavigation'
import { visibleWindows, windowKey, type OpenWindow } from './windows'

type WindowStripProps = {
  windows: OpenWindow[]
  /** The item on screen, or null on Home and in a section with no screen. */
  itemId: string | null
  /** True on Home. */
  home: boolean
  onHome: () => void
  onPick: (window: OpenWindow) => void
  onClose: (window: OpenWindow) => void
}

/** The strip under the header: Home's fixed tab, then one tab per open screen, each with its own close button. */
export function WindowStrip({ windows, itemId, home, onHome, onPick, onClose }: WindowStripProps) {
  const intl = useIntl()
  const menu = useNavigation()
  const current = windowKey(menu.items, itemId)

  return (
    <nav
      className="window-strip"
      aria-label={intl.formatMessage(message('nav.windows'))}
      onKeyDown={(event) => moveFocus(event, 'horizontal')}
    >
      <span className="window-tab" data-current={home || undefined}>
        <button type="button" className="window-open" aria-current={home ? 'page' : undefined} onClick={onHome}>
          {intl.formatMessage(message('nav.window.home'))}
        </button>
      </span>
      {visibleWindows(windows, menu.items).map((open) => {
        const item = menu.items.find((candidate) => candidate.id === open.itemId)
        if (!item) return null
        const label = intl.formatMessage(message(item.label))
        const active = open.key === current
        return (
          <span key={open.key} className="window-tab" data-current={active || undefined}>
            <button
              type="button"
              className="window-open"
              aria-current={active ? 'page' : undefined}
              // Named apart from the sub-menu button of the same screen; the visible words come first.
              aria-label={intl.formatMessage(message('nav.window.open'), { name: label })}
              onClick={() => onPick(open)}
            >
              {label}
            </button>
            <button
              type="button"
              className="window-close"
              aria-label={intl.formatMessage(message('nav.window.close'), { name: label })}
              onClick={() => onClose(open)}
            >
              <Close />
            </button>
          </span>
        )
      })}
    </nav>
  )
}
