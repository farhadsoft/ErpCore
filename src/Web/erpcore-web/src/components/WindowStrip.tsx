import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Button, Dialog, DialogTrigger, Heading, Popover } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { useNavigation } from '../useNavigation'
import { useDirtyWindows } from '../unsaved'
import { moveFocus } from './arrowKeys'
import { ChevronDown, ChevronLeft, ChevronRight, Close, PencilIcon } from './icons'
import { titledDocuments, type WindowNames } from './windowNames'
import { visibleWindows, type OpenWindow } from './windows'

type WindowStripProps = {
  windows: OpenWindow[]
  /** The key of the window on screen; undefined on Home and in a section with no screen. */
  current: string | undefined
  /** True on Home. */
  home: boolean
  onHome: () => void
  onPick: (window: OpenWindow) => void
  onClose: (window: OpenWindow) => void
  /** Closes every window but the one on screen. */
  onCloseOthers: () => void
  onCloseAll: () => void
  /** The list in the phone menu: a row that opens it, not a strip of tabs. */
  list?: boolean
}

/** One open window as the strip and the lists show it. */
type Entry = { window: OpenWindow; label: string; tooltip: string; detail?: string; current: boolean; unsaved: boolean }

/** The screens whose window is a list that documents or cards are opened from: the list of windows says so under the name. */
const LISTS = new Set(['sales', 'returns'])

/**
 * The open windows (GH #817). On a wide screen, the strip under the header: Home's fixed tab, one tab per open screen with its own
 * close button, and at the end the button that lists them all. On a phone, the same list at the top of the menu.
 */
export function WindowStrip({ list = false, ...props }: WindowStripProps) {
  const intl = useIntl()
  const menu = useNavigation()
  const dirty = useDirtyWindows()
  const documents = titledDocuments(intl, props.windows)
  const entries = visibleWindows(props.windows, menu.items).flatMap((window): Entry[] => {
    const item = menu.items.find((candidate) => candidate.id === window.itemId)
    if (!item) return []
    const screen = intl.formatMessage(message(item.label))
    const names: Pick<WindowNames, 'title' | 'tooltip'> & { detail?: string } = documents.get(window.key) ?? {
          title: screen,
          tooltip: screen,
          detail: item.dest && LISTS.has(item.dest.view) ? intl.formatMessage(message('nav.window.kind.list')) : undefined,
        }
    const { title: label, tooltip, detail } = names
    return [{ window, label, tooltip, detail, current: window.key === props.current, unsaved: dirty.has(window.key) }]
  })

  return list ? <PhoneWindows {...props} entries={entries} /> : <Strip {...props} entries={entries} />
}

type Shown = Omit<WindowStripProps, 'list'> & { entries: Entry[] }

/** Less than this of a tab's name in view at the start, and all that reads of it is its "×" (GH #1005). */
const NAME_SEEN = 32

/** Marks the tabs scrolled so far out at the start that their name cannot be read; the style sheet takes them out of sight. */
function markCutTabs(scroller: HTMLElement) {
  const start = scroller.getBoundingClientRect().left
  for (const tab of scroller.children) {
    const name = tab.firstElementChild!.getBoundingClientRect()
    tab.toggleAttribute('data-cut', name.width > 0 && name.right - start < NAME_SEEN)
  }
}

function Strip({ entries, home, onHome, onPick, onClose, onCloseOthers, onCloseAll }: Shown) {
  const intl = useIntl()
  const nav = useRef<HTMLElement>(null)
  const scroller = useRef<HTMLDivElement>(null)
  const shownTab = useRef<HTMLSpanElement>(null)
  const [overflows, setOverflows] = useState(false)
  const current = entries.find((entry) => entry.current)?.window.key
  const homeTab = useRef<HTMLButtonElement>(null)
  const hadWindows = useRef(entries.length > 0)

  // The last window takes the list button and the tabs with it, so whatever gives the focus back finds nothing and it falls to the
  // page. It goes to Home's tab, a frame later, after the list or the question has had its turn; a focus placed elsewhere stays.
  useEffect(() => {
    const emptied = hadWindows.current && entries.length === 0
    hadWindows.current = entries.length > 0
    if (!emptied) return
    const frame = requestAnimationFrame(() => {
      if (document.activeElement === document.body) homeTab.current?.focus()
    })
    return () => cancelAnimationFrame(frame)
  }, [entries.length])

  // The arrows are there only while the tabs do not fit. Their own width counts as room, or showing them would be its own reason.
  useLayoutEffect(() => {
    const element = scroller.current
    if (!element) return
    const measure = () => {
      const arrows = [...nav.current!.querySelectorAll<HTMLElement>('.window-scroll-button')]
      const room = element.clientWidth + arrows.reduce((width, arrow) => width + arrow.offsetWidth, 0)
      setOverflows(element.scrollWidth > room)
      markCutTabs(element)
    }
    measure()
    if (typeof ResizeObserver === 'undefined') return
    const observer = new ResizeObserver(measure)
    observer.observe(element)
    observer.observe(nav.current!)
    return () => observer.disconnect()
  })

  // With many windows the tabs scroll, and the tab of the screen on show must not be left outside (GH #817).
  // Only the tabs move: scrolled down a list, the page would otherwise jump up to the strip and lose the place (decision 175).
  useEffect(() => {
    const top = window.scrollY
    shownTab.current?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' })
    if (window.scrollY !== top) window.scrollTo(window.scrollX, top)
  }, [current, entries.length, overflows])

  const scroll = (direction: number) => scroller.current?.scrollBy?.({ left: direction * scroller.current.clientWidth * 0.8 })
  // For the mouse only: the keyboard moves along the tabs themselves, which scroll into view as they take the focus.
  const arrow = (direction: number) =>
    overflows && (
      <button type="button" className="window-scroll-button" tabIndex={-1} aria-hidden="true" onClick={() => scroll(direction)}>
        {direction < 0 ? <ChevronLeft /> : <ChevronRight />}
      </button>
    )

  return (
    <nav
      ref={nav}
      className="window-strip"
      aria-label={intl.formatMessage(message('nav.windows'))}
      onKeyDown={(event) => moveFocus(event, 'horizontal')}
    >
      <span className="window-tab window-home" data-current={home || undefined}>
        <button ref={homeTab} type="button" className="window-open" aria-current={home ? 'page' : undefined} onClick={onHome}>
          {intl.formatMessage(message('nav.window.home'))}
        </button>
      </span>
      {arrow(-1)}
      <div className="window-scroll" ref={scroller} onScroll={(event) => markCutTabs(event.currentTarget)}>
        {entries.map(({ window, label, tooltip, current: active, unsaved }) => (
          <span key={window.key} ref={active ? shownTab : undefined} className="window-tab" data-current={active || undefined}>
            <button
              type="button"
              className="window-open"
              aria-current={active ? 'page' : undefined}
              // Named apart from the sub-menu button of the same screen; the visible words come first.
              aria-label={intl.formatMessage(message(unsaved ? 'nav.window.openUnsaved' : 'nav.window.open'), { name: label })}
              title={tooltip}
              onClick={() => onPick(window)}
            >
              {unsaved && <PencilIcon />}
              {label}
            </button>
            <button
              type="button"
              className="window-close"
              aria-label={intl.formatMessage(message('nav.window.close'), { name: label })}
              onClick={() => onClose(window)}
            >
              <Close />
            </button>
          </span>
        ))}
      </div>
      {arrow(1)}
      {entries.length > 0 && (
        <span className="window-tools">
          <ListButton entries={entries} home={home} onPick={onPick} onClose={onClose} onCloseOthers={onCloseOthers} onCloseAll={onCloseAll} />
        </span>
      )}
    </nav>
  )
}

type ListProps = Pick<Shown, 'entries' | 'home' | 'onPick' | 'onClose' | 'onCloseOthers' | 'onCloseAll'>

/** "Windows (N)" and the list it opens: every window with its own close button, then the two ways to close several. */
function ListButton({ entries, home, onPick, onClose, onCloseOthers, onCloseAll }: ListProps) {
  const intl = useIntl()
  const [open, setOpen] = useState(false)
  const count = entries.length
  // Whatever leaves the list closes it first, so a question that follows is not left under it.
  const leaving =
    <T extends unknown[]>(act: (...args: T) => void) =>
    (...args: T) => {
      setOpen(false)
      act(...args)
    }

  return (
    <DialogTrigger isOpen={open} onOpenChange={setOpen}>
      <Button
        className="window-list-button"
        aria-haspopup="dialog"
        aria-label={intl.formatMessage(message('nav.window.listName'), { count })}
      >
        {intl.formatMessage(message('nav.window.list'), { count })}
        <ChevronDown />
      </Button>
      <Popover className="window-list" placement="bottom end">
        <Dialog className="window-list-dialog">
          <Heading slot="title">{intl.formatMessage(message('nav.window.listTitle'), { count })}</Heading>
          <Rows
            entries={entries}
            focusCurrent
            onPick={leaving(onPick)}
            // A clean window goes and the list stays; one with unsaved work is shown, with its question.
            onClose={(entry) => (entry.unsaved ? leaving(onClose)(entry.window) : onClose(entry.window))}
          />
          <CloseSeveral count={count} others={entries.filter((entry) => !entry.current).length} home={home} onCloseOthers={leaving(onCloseOthers)} onCloseAll={leaving(onCloseAll)} />
        </Dialog>
      </Popover>
    </DialogTrigger>
  )
}

/** The list at the top of the phone menu, closed until asked for. */
function PhoneWindows({ entries, home, onPick, onClose, onCloseOthers, onCloseAll }: Shown) {
  const intl = useIntl()
  const [expanded, setExpanded] = useState(false)
  const count = entries.length
  if (count === 0) return null

  return (
    <nav className="phone-windows" aria-label={intl.formatMessage(message('nav.windows'))}>
      <button type="button" className="phone-menu-section" aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
        {intl.formatMessage(message('nav.window.listTitle'), { count })}
        {expanded ? <ChevronDown /> : <ChevronRight />}
      </button>
      {expanded && (
        <>
          <CloseSeveral count={count} others={entries.filter((entry) => !entry.current).length} home={home} onCloseOthers={onCloseOthers} onCloseAll={onCloseAll} />
          <Rows entries={entries} onPick={onPick} onClose={(entry) => onClose(entry.window)} />
        </>
      )}
    </nav>
  )
}

function Rows({
  entries,
  focusCurrent = false,
  onPick,
  onClose,
}: {
  entries: Entry[]
  focusCurrent?: boolean
  onPick: (window: OpenWindow) => void
  onClose: (entry: Entry) => void
}) {
  const intl = useIntl()
  const rows = useRef<HTMLUListElement>(null)
  // The place of a row just closed from here: the focus goes to the row now there.
  const closed = useRef<number | null>(null)
  const current = entries.findIndex((entry) => entry.current)

  useEffect(() => {
    if (closed.current === null) return
    const buttons = rows.current!.querySelectorAll<HTMLButtonElement>('.window-row-open')
    buttons[Math.min(closed.current, buttons.length - 1)]?.focus()
    closed.current = null
  }, [entries.length])

  return (
    <ul
      ref={rows}
      onKeyDown={(event) =>
        moveFocus(event, 'vertical', (event.target as Element).matches('.window-row-close') ? '.window-row-close' : '.window-row-open')
      }
    >
      {entries.map((entry, index) => (
        <li key={entry.window.key} className="window-row" data-current={entry.current || undefined}>
          <button
            type="button"
            className="window-row-open"
            aria-current={entry.current ? 'true' : undefined}
            autoFocus={focusCurrent && index === Math.max(current, 0)}
            onClick={() => onPick(entry.window)}
          >
            {entry.unsaved && <PencilIcon />}
            <span className="window-row-name">
              <span className="window-row-text">
                <span>{entry.label}</span>{' '}
                {entry.detail && <span className="window-row-detail">{entry.detail}</span>}
              </span>{' '}
              {entry.unsaved && <span className="window-row-state">{intl.formatMessage(message('nav.window.unsaved'))}</span>}
            </span>
          </button>
          <button
            type="button"
            className="window-row-close"
            aria-label={intl.formatMessage(message('nav.window.close'), { name: entry.label })}
            onClick={() => {
              if (!entry.unsaved) closed.current = index
              onClose(entry)
            }}
          >
            <Close />
          </button>
        </li>
      ))}
    </ul>
  )
}

function CloseSeveral({
  count,
  others,
  home,
  onCloseOthers,
  onCloseAll,
}: {
  count: number
  others: number
  home: boolean
  onCloseOthers: () => void
  onCloseAll: () => void
}) {
  const intl = useIntl()
  const none = others === 0

  return (
    <div className="window-actions">
      {/* Home is not a window, so there is no "all others" from it. Off, the button stays reachable and says why. */}
      {!home && (
        <button type="button" className="journal-button" aria-disabled={none || undefined} onClick={none ? undefined : onCloseOthers}>
          {intl.formatMessage(message('nav.window.closeOthers'))}
        </button>
      )}
      <button type="button" className="journal-button" disabled={count === 0} onClick={onCloseAll}>
        {intl.formatMessage(message('nav.window.closeAll'))}
      </button>
      {!home && none && <p className="window-actions-reason">{intl.formatMessage(message('nav.window.noOthers'))}</p>}
    </div>
  )
}
