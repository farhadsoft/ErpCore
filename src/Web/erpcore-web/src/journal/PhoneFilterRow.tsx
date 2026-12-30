import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { FilterScreen } from './searchRow'

/** What the filter screen holds: whether it has any field besides the search, and the values that narrow the list. */
type Held = { fields: boolean; values: string[] }

/** A chosen option of a select, or what a filter that is no select says of itself in `data-filter-value`. */
function valueOf(field: HTMLElement): string {
  if (!(field instanceof HTMLSelectElement)) return field.dataset.filterValue ?? ''
  return field.value ? (field.selectedOptions[0]?.textContent ?? '') : ''
}

/**
 * The filter row of a journal on a phone (ERPCO-927): the search and "Süzgəc" in one row, under it how many rows there are
 * and which filters narrow them. "Süzgəc" opens a full screen with the journal's own filters; a choice works at once.
 */
export function PhoneFilterRow({
  children,
  files,
  action,
  count,
  onClear,
}: {
  children?: ReactNode
  /** The downloads and the column chooser: at the foot of the screen, or in the row where there is none. */
  files?: ReactNode
  /** A list's own action that is no filter and must stay in sight (loading from a file). */
  action?: ReactNode
  count?: string
  onClear?: () => void
}) {
  const intl = useIntl()
  const [open, setOpen] = useState(false)
  const [slot, setSlot] = useState<HTMLDivElement | null>(null)
  const [held, setHeld] = useState<Held>({ fields: false, values: [] })
  const fields = useRef<HTMLDivElement>(null)
  const opener = useRef<HTMLButtonElement>(null)
  const closer = useRef<HTMLButtonElement>(null)

  // Read from the fields themselves after every change, so no journal names its filters a second time.
  useLayoutEffect(() => {
    const node = fields.current
    if (!node) return
    const next: Held = {
      fields: node.childElementCount > 0,
      values: Array.from(node.querySelectorAll<HTMLElement>('select, [data-filter-value]'), valueOf).filter(Boolean),
    }
    setHeld((before) => (JSON.stringify(before) === JSON.stringify(next) ? before : next))
  }, [children])

  useEffect(() => {
    if (open) closer.current?.focus()
  }, [open])

  function close() {
    setOpen(false)
    opener.current?.focus()
  }

  const title = intl.formatMessage(message('journal.filter.button'))
  const shut = intl.formatMessage(message('form.close'))
  const clear = onClear && (
    <button type="button" className="journal-button phone-filters-clear" onClick={onClear}>
      {intl.formatMessage(message('journal.filter.clear'))}
    </button>
  )

  return (
    <>
      <div className="journal-filters phone-filters" role="group" aria-label={intl.formatMessage(message('journal.filter.dialog'))}>
        <div className="phone-filters-search" ref={setSlot} />
        {held.fields && (
          <button
            ref={opener}
            type="button"
            className={held.values.length > 0 ? 'journal-button phone-filters-open set' : 'journal-button phone-filters-open'}
            aria-haspopup="dialog"
            onClick={() => setOpen(true)}
          >
            {held.values.length > 0 ? `${title} (${held.values.length})` : title}
          </button>
        )}
        {action}
        <div className="phone-filters-line">
          {held.values.length > 0 && <span className="phone-filters-values">{held.values.join(' · ')}</span>}
          {clear}
          {count && <span className="journal-count">{count}</span>}
        </div>
        {!held.fields && files && <div className="phone-filters-files">{files}</div>}
      </div>
      {/* Always drawn, for the values above; a dialog only while open, or the shell's keys would stay quiet. */}
      <div
        className="phone-filter-screen"
        hidden={!open}
        role={open ? 'dialog' : undefined}
        aria-modal={open || undefined}
        aria-label={open ? title : undefined}
        onKeyDown={(event) => {
          if (event.key !== 'Escape' || event.defaultPrevented) return
          event.preventDefault()
          close()
        }}
      >
        <div className="phone-filter-head">
          <h3>{title}</h3>
          <button ref={closer} type="button" className="journal-button" aria-label={shut} onClick={close}>
            ×
          </button>
        </div>
        <div className="phone-filter-body">
          <div className="phone-filter-fields" ref={fields}>
            <FilterScreen.Provider value={{ slot }}>{children}</FilterScreen.Provider>
          </div>
          {held.fields && files && (
            <div className="phone-filter-files">
              <h4>{intl.formatMessage(message('export.group'))}</h4>
              <div className="phone-filters-files">{files}</div>
            </div>
          )}
        </div>
        <div className="phone-filter-foot">
          {clear}
          <button type="button" className="journal-button primary" onClick={close}>
            {count ? `${shut} · ${count}` : shut}
          </button>
        </div>
      </div>
    </>
  )
}
