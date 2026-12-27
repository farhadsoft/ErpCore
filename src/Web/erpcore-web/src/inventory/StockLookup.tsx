import { Fragment, useEffect, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { EmptyState, LoadError } from '../components/states'
import { usePhone } from '../components/usePhone'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { byState, bySeries, nothingToSell } from '../series/parts'
import { NothingToSell, StateLine } from '../series/StockMarks'
import { findStock, listed, moreStock, type Found, type Page, type Product } from './stockLookupApi'

/** The search starts by itself at this length, after a pause; Enter (and so a scanner) searches anything at once. */
const MIN_TYPED = 2
const PAUSE = 300
/** Up to this many products open by themselves. */
const OPEN_AT_ONCE = 3
/** More series rows than this under a warehouse wait behind a button. */
const SERIES_AT_ONCE = 5

/** One search as asked; a new object is a new search, the same words included. */
type Asked = { q: string }

type Result = { asked: Asked; found?: Found; cause?: unknown }

type More = { busy: boolean; cause?: unknown }

const visibleIn = (found: Found) => found.pages.flatMap((page) => listed(page).map((product) => ({ page, product })))

function openAtStart(found: Found): Set<string> {
  const shown = visibleIn(found).map(({ product }) => product.id)
  return new Set(shown.length <= OPEN_AT_ONCE && found.next === null ? shown : shown.filter((id) => found.exact.includes(id)))
}

/**
 * The stock screen of a member without the stock report (GH #893): one search box, then the products found with the quantity
 * in each warehouse. It shows quantities only, never a cost or a price.
 */
export function StockLookup() {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const phone = usePhone()
  const { shown, visit } = useWindowState()
  const [text, setText] = useState('')
  const [asked, setAsked] = useState<Asked | null>(null)
  const [result, setResult] = useState<Result | null>(null)
  const [opened, setOpened] = useState<ReadonlySet<string>>(new Set())
  const [more, setMore] = useState<More>({ busy: false })
  const input = useRef<HTMLInputElement>(null)
  const pause = useRef<number | undefined>(undefined)
  const current = useRef<AbortController | null>(null)
  /** The search on screen and how many pages of it, so that reading it again reads as much. */
  const loaded = useRef<{ asked: Asked; pages: number } | null>(null)

  // Reads on a new search, and again when the window is shown again. The newest read alone may answer.
  useEffect(() => {
    if (!asked) return
    const abort = new AbortController()
    current.current = abort
    const again = loaded.current?.asked === asked
    findStock(asked.q, again ? (loaded.current?.pages ?? 1) : 1, abort.signal).then(
      (found) => {
        // A late answer never replaces a newer one.
        if (abort.signal.aborted) return
        loaded.current = { asked, pages: found.pages.length }
        setResult({ asked, found })
        if (!again) setOpened(openAtStart(found))
      },
      (cause: unknown) => {
        if (abort.signal.aborted) return
        setResult({ asked, cause: cause ?? null })
      },
    )
    return () => {
      abort.abort()
      setMore({ busy: false })
    }
  }, [asked, visit])

  useEffect(() => () => window.clearTimeout(pause.current), [])

  // A keyboard or a scanner is ready at once; a phone would cover the screen with its keyboard.
  useEffect(() => {
    if (!shown || phone) return
    input.current?.focus()
    input.current?.select()
  }, [shown, visit, phone])

  function type(value: string) {
    setText(value)
    window.clearTimeout(pause.current)
    const q = value.trim()
    if (q.length < MIN_TYPED) setAsked(null)
    else pause.current = window.setTimeout(() => setAsked((before) => (before?.q === q ? before : { q })), PAUSE)
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    window.clearTimeout(pause.current)
    const q = text.trim()
    setAsked(q ? { q } : null)
    // The next scan replaces this one.
    input.current?.select()
  }

  function clear() {
    window.clearTimeout(pause.current)
    setText('')
    setAsked(null)
    input.current?.focus()
  }

  function loadMore(found: Found) {
    const abort = current.current
    if (!asked || !abort) return
    setMore({ busy: true })
    moreStock(asked.q, found, abort.signal).then(
      (next) => {
        if (abort.signal.aborted) return
        loaded.current = { asked, pages: next.pages.length }
        setResult({ asked, found: next })
        setMore({ busy: false })
      },
      (cause: unknown) => {
        if (!abort.signal.aborted) setMore({ busy: false, cause: cause ?? null })
      },
    )
  }

  function toggle(id: string) {
    setOpened((before) => {
      const next = new Set(before)
      if (!next.delete(id)) next.add(id)
      return next
    })
  }

  // Until the answer of the search asked for is here, it is loading.
  const answer = asked && result?.asked === asked ? result : null
  const found = answer?.found
  const products = found ? visibleIn(found) : []

  return (
    <section className="records journal stock-screen">
      <div className="journal-heading">
        <h2>{t('nav.item.stockBalances')}</h2>
      </div>
      <div className="stock-body">
        <form className="find" role="search" onSubmit={submit}>
          <label htmlFor="stock-find">{t('stockLookup.find')}</label>
          <span className="find-box">
            <input
              id="stock-find"
              ref={input}
              type="search"
              enterKeyHint="search"
              autoComplete="off"
              maxLength={200}
              placeholder={t('stockLookup.hint')}
              value={text}
              onChange={(event) => type(event.target.value)}
            />
            {text && (
              <button type="button" className="journal-button find-clear" aria-label={t('stockLookup.clear')} onClick={clear}>
                ✕
              </button>
            )}
          </span>
        </form>

        {!asked && <p className="prompt muted">{t('stockLookup.prompt')}</p>}

        {asked && !answer && (
          <div role="status">
            <p className="muted">{t('stockLookup.loading')}</p>
            <div className="state-skeleton" aria-hidden="true">
              {[0, 1, 2, 3, 4].map((row) => (
                <span key={row} className="state-bar" />
              ))}
            </div>
          </div>
        )}

        {answer && !found && (
          <LoadError text={t('stockLookup.failed')} cause={answer.cause} onRetry={() => setAsked({ q: answer.asked.q })} />
        )}

        {asked && found && products.length === 0 && (
          <EmptyState title={t('stockLookup.none', { q: asked.q })}>
            <button type="button" className="journal-button" onClick={clear}>
              {t('stockLookup.clear')}
            </button>
          </EmptyState>
        )}

        {found && products.length > 0 && (
          <>
            <p className="found muted" role="status">
              {t(found.next === null ? 'stockLookup.found' : 'stockLookup.first', { count: products.length })}
            </p>
            <Products found={found} products={products} opened={opened} onToggle={toggle} />
            {found.next !== null && (
              <button type="button" className="journal-button stock-more" disabled={more.busy} onClick={() => loadMore(found)}>
                {t('sales.list.more')}
              </button>
            )}
            {more.cause !== undefined && (
              <LoadError text={t('stockLookup.failed')} cause={more.cause} onRetry={() => loadMore(found)} />
            )}
            <p className="foot-note muted">{t('stockLookup.onHand')}</p>
          </>
        )}
      </div>
    </section>
  )
}

function Products({
  found,
  products,
  opened,
  onToggle,
}: {
  found: Found
  products: ReadonlyArray<{ page: Page; product: Product }>
  opened: ReadonlySet<string>
  onToggle: (id: string) => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  /** The places whose series are all shown, by product and warehouse. */
  const [all, setAll] = useState<ReadonlySet<string>>(new Set())
  const names = new Map(found.warehouses.map((warehouse) => [warehouse.id, warehouse.name]))
  const figure = (quantity: string | null) => (quantity === null ? '—' : formatTrimmedQuantity(quantity, format))
  const tone = (quantity: string | null) => (quantity?.startsWith('-') ? 'fig negative' : 'fig')

  return (
    <table className="stock-list" role="table">
      <thead role="rowgroup">
        <tr role="row">
          <th role="columnheader" scope="col">
            {t('reports.stock.column.productWarehouse')}
          </th>
          <th role="columnheader" scope="col" className="code">
            {t('journal.column.code')}
          </th>
          <th role="columnheader" scope="col" className="unit">
            {t('form.line.unit')}
          </th>
          <th role="columnheader" scope="col" className="fig">
            {t('reports.column.quantity')}
          </th>
        </tr>
      </thead>
      <tbody role="rowgroup">
        {products.map(({ page, product }) => {
          const stock = page.stock.get(product.id) ?? []
          // Most first; a negative quantity ends the list.
          const places = [...stock].sort(
            (a, b) =>
              Number(b.quantity) - Number(a.quantity) ||
              (names.get(a.warehouseId) ?? '').localeCompare(names.get(b.warehouseId) ?? ''),
          )
          const canOpen = !product.service && places.length > 0
          const open = canOpen && opened.has(product.id)
          const total = places.length > 0 ? addDecimals(places.map((place) => place.quantity)) : null
          // A warehouse with no split may sell all it holds.
          const sellable =
            places.length > 0 ? addDecimals(places.map((place) => place.sellableQuantity ?? place.quantity)) : null
          const elsewhere = found.warehouses.some(
            (warehouse) => warehouse.isActive && !stock.some((place) => place.warehouseId === warehouse.id),
          )

          return (
            <Fragment key={product.id}>
              <tr
                role="row"
                className={`group${open ? ' open' : ''}${places.length > 0 ? '' : ' bare'}`}
                onClick={canOpen ? () => onToggle(product.id) : undefined}
              >
                <th role="rowheader" scope="row">
                  {canOpen ? (
                    <button type="button" aria-expanded={open}>
                      <span aria-hidden="true" className="chev">
                        {open ? '▾' : '▸'}
                      </span>
                      <span className="name">{product.name}</span>
                    </button>
                  ) : (
                    <span className="closed">
                      <span aria-hidden="true" className="chev" />
                      <span className="name">{product.name}</span>
                    </span>
                  )}
                  {!product.service && nothingToSell(total, sellable) && (
                    <>
                      {' '}
                      <NothingToSell />
                    </>
                  )}
                </th>
                <td role="cell" className="code">
                  {product.code}
                </td>
                <td role="cell" className="unit">
                  {!product.service && unitName(intl, product.unit)}
                </td>
                <td role="cell" className={tone(total)}>
                  {product.service ? (
                    <span className="none">{t('stockLookup.service')}</span>
                  ) : places.length === 0 ? (
                    <span className="none">{t('stockLookup.noStock')}</span>
                  ) : (
                    figure(total)
                  )}
                </td>
              </tr>
              {open && (
                <>
                  {places.map((place) => {
                    const id = `${product.id}.${place.warehouseId}`
                    const series = bySeries(place.parts)
                    const rows = all.has(id) ? series : series.slice(0, SERIES_AT_ONCE)
                    return (
                      <Fragment key={place.warehouseId}>
                        <tr role="row" className="detail">
                          <td role="cell" colSpan={3}>
                            {names.get(place.warehouseId) ?? '—'}
                            <StateLine states={byState(place.parts)} figure={figure} />
                          </td>
                          <td role="cell" className={tone(place.quantity)}>
                            {figure(place.quantity)}
                          </td>
                        </tr>
                        {rows.map((line) => (
                          <tr role="row" key={line.id ?? ''} className="detail series-row">
                            <td role="cell" colSpan={3}>
                              {line.name ?? t('series.none')}
                              <StateLine states={line.states} figure={figure} />
                            </td>
                            <td role="cell" className={tone(line.quantity)}>
                              {figure(line.quantity)}
                            </td>
                          </tr>
                        ))}
                        {rows.length < series.length && (
                          <tr role="row" className="detail series-row">
                            <td role="cell" colSpan={4}>
                              <button
                                type="button"
                                className="journal-button"
                                onClick={() => setAll((before) => new Set(before).add(id))}
                              >
                                {t('stockLookup.moreSeries', { count: series.length - rows.length })}
                              </button>
                            </td>
                          </tr>
                        )}
                      </Fragment>
                    )
                  })}
                  {elsewhere && (
                    <tr role="row" className="detail rest">
                      <td role="cell" colSpan={4}>
                        {t('stockLookup.noOther')}
                      </td>
                    </tr>
                  )}
                </>
              )}
            </Fragment>
          )
        })}
      </tbody>
    </table>
  )
}
