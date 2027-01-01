import { useContext, useEffect, useState, useSyncExternalStore } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { DocumentsContext } from '../components/documentWindows'
import type { DocumentOpening } from '../components/windows'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime, formatMoney, formatTime, type ShownFormat } from '../i18n/format'
import { message } from '../i18n/locale'
import { deleteKept, keptWindow, openKeptIds } from './keptForm'
import { keptEntries, keptText, ownerOf, subscribeKept, sweepKept, type KeptEntry, type KeptKind } from './store'
import { storedIdOf } from './sale'

/** The window that goes on with an entry. */
function openingOf(entry: KeptEntry): DocumentOpening {
  const id = storedIdOf(entry)
  if (entry.kind === 'opening') return { type: 'opening', id: null, kept: entry.id }
  return id ? { type: 'invoice', id, kept: entry.id } : { type: 'invoice', id: null, kept: entry.id }
}

/** Today says the time only; an older entry says the day too. */
function when(at: string, format: ShownFormat): string {
  const day = (instant: string) => formatDateTime(instant, format).slice(0, -formatTime(instant, format).length)
  return day(at) === day(new Date().toISOString()) ? formatTime(at, format) : formatDateTime(at, format)
}

const LOCK_PREFIX = 'erpcore.kept.'

/** The entries a form in another tab holds; null until the browser has said. Without locks none is known to be held. */
function useHeldElsewhere(text: string): ReadonlySet<string> | null {
  const [held, setHeld] = useState<ReadonlySet<string> | null>(() => (navigator.locks ? null : new Set()))
  useEffect(() => {
    if (!navigator.locks) return
    let left = false
    const say = (names: string[]) => !left && setHeld(new Set(names))
    navigator.locks.query().then(
      (locks) => say((locks.held ?? []).flatMap(({ name }) => (name?.startsWith(LOCK_PREFIX) ? [name.slice(LOCK_PREFIX.length)] : []))),
      () => say([]),
    )
    return () => {
      left = true
    }
  }, [text])
  return held
}

/**
 * Offers back what was kept on this device, one strip per entry, newest first. A new form is never filled by itself: the next
 * customer must not get the last one's goods.
 */
export function KeptStrips({
  kind,
  except,
  onRestore,
  onElsewhere,
}: {
  kind?: KeptKind
  /** The entry of the form around the strip. */
  except?: string
  /** Fills that form; without it a window is opened. */
  onRestore?: (entry: KeptEntry) => void
  /** Another window takes over from this empty form. */
  onElsewhere?: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const owner = ownerOf(user)
  const documents = useContext(DocumentsContext)
  const text = useSyncExternalStore(subscribeKept, () => (owner ? keptText(owner) : '[]'))
  const held = useHeldElsewhere(text)
  const [asking, setAsking] = useState<KeptEntry | null>(null)
  // The app may stay open for days, so what grew old meanwhile goes when a strip is shown.
  useEffect(() => {
    sweepKept()
  }, [owner])

  if (!owner || !held) return null
  const own = openKeptIds()
  const entries = keptEntries(text).filter(
    (entry) => entry.id !== except && (!kind || entry.kind === kind) && (own.includes(entry.id) || !held.has(entry.id)),
  )

  const titleOf = (entry: KeptEntry) => intl.formatMessage(message(entry.kind === 'sale' ? 'kept.sale' : 'kept.opening'))
  const lineOf = (entry: KeptEntry) =>
    [
      entry.who,
      intl.formatMessage(message(entry.kind === 'sale' ? 'kept.goods' : 'kept.lines'), { n: entry.count }),
      entry.sum ? formatMoney(entry.sum.amount, entry.sum.currency, format) : '',
      when(entry.at, format),
    ]
      .filter(Boolean)
      .join(' · ')

  function carryOn(entry: KeptEntry) {
    // A form still open in this run is gone to; a stored sale has one window, wherever it was asked for.
    const elsewhere = keptWindow(entry.id) !== undefined || storedIdOf(entry) !== null || !onRestore
    if (documents && elsewhere) {
      onElsewhere?.()
      documents.open(openingOf(entry))
    } else onRestore?.(entry)
  }

  function remove(entry: KeptEntry) {
    const window = keptWindow(entry.id)
    deleteKept(owner!, entry.id)
    if (window) documents?.close?.(window)
    setAsking(null)
  }

  return (
    <>
      {entries.map((entry) => (
        <section key={entry.id} className="state-banner kept-strip" aria-label={titleOf(entry)}>
          <div className="kept-words">
            <strong>{titleOf(entry)}</strong>
            <span>{lineOf(entry)}</span>
          </div>
          <div className="kept-actions">
            <button type="button" className="journal-button primary" onClick={() => carryOn(entry)}>
              {intl.formatMessage(message('kept.continue'))}
            </button>
            <button type="button" className="journal-button" onClick={() => setAsking(entry)}>
              {intl.formatMessage(message('kept.delete'))}
            </button>
          </div>
        </section>
      ))}
      {asking && (
        <ConfirmDialog
          title={intl.formatMessage(message(asking.kind === 'sale' ? 'kept.delete.sale' : 'kept.delete.opening'))}
          message={intl.formatMessage(message('kept.delete.text'), { what: lineOf(asking) })}
          confirmLabel={intl.formatMessage(message('kept.delete'))}
          cancelLabel={intl.formatMessage(message('kept.delete.keep'))}
          onConfirm={() => remove(asking)}
          onCancel={() => setAsking(null)}
        />
      )}
    </>
  )
}
