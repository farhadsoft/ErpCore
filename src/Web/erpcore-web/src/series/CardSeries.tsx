import { useEffect, useId, useState, type FormEvent, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { useFormValidation } from '../components/formValidation'
import { useWindowState } from '../components/windowContext'
import { DocumentDialog } from '../documents/DocumentDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { useProblemTitle } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { ProblemError } from '../metadata/api'
import type { RecordView } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { quantityText } from '../reporting/quantityText'
import { addSeries, getTracking, hasStockStates, listSeries, saveSeries, seriesStock, setTracking, totalStock, type Series, type Tracking } from './api'
import { isZero, unnamed, type ProductSeries } from './series'

type Loaded = ProductSeries & { tracking: Tracking; states: boolean }

/** The dialog's subject: a new series, or the one being renamed. */
type Editing = { series: Series | null }

async function load(productId: string, stocked: boolean): Promise<Loaded> {
  const tracking = await getTracking(productId)
  if (!tracking.isSwitchedOn || !tracking.isTracked) return { tracking, list: [], stock: null, total: null, states: false }
  const [list, stock, states] = await Promise.all([
    listSeries(productId),
    stocked ? seriesStock([productId]) : null,
    stocked ? hasStockStates() : false,
  ])
  // Series quantities count New only: with states of its own a company's totals are not comparable.
  const total = stocked && !states ? await totalStock([productId]) : null
  return { tracking, list, stock, total, states }
}

/**
 * What the product card says about series: the mark, which goes among the card's fields, and the list of the product's series
 * under them. Both are drawn only while the company keeps series.
 */
export function CardSeries({
  record,
  unsaved,
  onMarked,
  children,
}: {
  record: RecordView | null
  /** Whether the card holds something typed and not saved. */
  unsaved: () => boolean
  /** The mark is part of the product: setting it makes the record a new version, which the card reads again. */
  onMarked: () => Promise<void>
  children: (mark: ReactNode, list: ReactNode) => ReactNode
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const { user } = useAuth()
  const { visit } = useWindowState()
  const title = useProblemTitle()
  const refusal = useRecordRefusal()
  const validation = useFormValidation()
  const id = useId()
  // Only goods are kept by series.
  const productId = record && record.data.kind === 'goods' ? record.id : null
  const reads = can(user, 'catalog.read')
  const writes = can(user, 'catalog.write')
  const stocked = can(user, 'inventory.read')
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  const [loadError, setLoadError] = useState<{ cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [busy, setBusy] = useState(false)
  const [markRefused, setMarkRefused] = useState<{ cause: unknown } | 'saveFirst' | null>(null)
  const [listRefused, setListRefused] = useState<{ cause: unknown; series: string } | null>(null)
  const [editing, setEditing] = useState<Editing | null>(null)
  const [nameRefused, setNameRefused] = useState<{ cause: unknown; series: string } | null>(null)

  useEffect(() => {
    if (!productId || !reads) return
    let dropped = false
    load(productId, stocked).then(
      (next) => {
        if (dropped) return
        setLoaded(next)
        setLoadError(null)
      },
      (cause: unknown) => !dropped && setLoadError({ cause }),
    )
    return () => {
      dropped = true
    }
    // `visit`: stock posted or a series typed in another window shows when this one is shown again.
  }, [productId, reads, stocked, attempt, visit])

  const reread = () => setAttempt((previous) => previous + 1)

  if (!productId || !reads) return children(null, null)
  if (loadError) {
    return children(
      null,
      <p role="alert" className="error">
        {t('series.card.failed', { reason: refusal.text(loadError.cause) })}{' '}
        <button type="button" onClick={reread}>
          {t('record.reload')}
        </button>
      </p>,
    )
  }
  if (!loaded || !loaded.tracking.isSwitchedOn) return children(null, null)

  const unit = record && typeof record.data.unit === 'string' ? record.data.unit : null
  const figure = (quantity: string) => quantityText(intl, format, quantity, unit)
  /** What one series has in every warehouse the member reads. */
  const held = (seriesId: string) =>
    addDecimals(['0', ...(loaded.stock ?? []).filter((line) => line.characteristicId === seriesId).map((line) => line.quantity)]) ?? '0'
  const say = (cause: unknown) => (cause instanceof ProblemError ? title(cause) : refusal.text(cause))

  async function toggle(next: boolean) {
    if (unsaved()) return setMarkRefused('saveFirst')
    setBusy(true)
    setMarkRefused(null)
    try {
      await setTracking(productId!, next)
      reread()
      await onMarked()
    } catch (cause) {
      setMarkRefused({ cause })
    } finally {
      setBusy(false)
    }
  }

  function sayMark(refused: { cause: unknown } | 'saveFirst'): string {
    if (refused === 'saveFirst') return t('series.mark.saveFirst')
    const { cause } = refused
    const block = cause instanceof ProblemError ? cause.blocked : undefined
    if (cause instanceof ProblemError && cause.code === 'catalog.tracking_in_stock' && block?.values) {
      const names = block.values.map((name) => {
        const one = loaded!.list.find((series) => series.value === name)
        const quantity = one ? held(one.id) : '0'
        // Stock the member cannot read leaves the series with its name alone.
        return isZero(quantity) ? name : `${name} — ${figure(quantity)}`
      })
      return t('series.mark.inStock', { list: names.join(', ') })
    }
    if (cause instanceof ProblemError && cause.code === 'catalog.tracking_on_orders') {
      const orders = block?.orders
      if (!orders?.length) return t('series.mark.onOrdersCount', { count: block?.orderCount ?? 0 })
      const more = (block?.orderCount ?? 0) > orders.length ? ', …' : ''
      return t('series.mark.onOrders', { orders: orders.join(', ') + more })
    }
    return say(cause)
  }

  const limited = isLimited(user)
  const without = loaded.tracking.isTracked
    ? unnamed(loaded, (warehouseId) => !limited || (user?.warehouseIds?.includes(warehouseId) ?? false))
    : null

  const mark = (
    <div className="field series-mark">
      <label htmlFor={id}>{t('series.mark')}</label>
      <input
        id={id}
        type="checkbox"
        checked={loaded.tracking.isTracked}
        disabled={busy || !writes}
        aria-describedby={`${id}-hint`}
        onChange={(event) => {
          // Saved at once on its own: the card's form has nothing new to save.
          event.stopPropagation()
          void toggle(event.target.checked)
        }}
      />
      <p id={`${id}-hint`} className="series-mark-note muted">
        {t('series.mark.hint')}
      </p>
      {without !== null && !isZero(without) && <p className="series-mark-note series-mark-without">{t('series.mark.without', { qty: figure(without) })}</p>}
      {/* With stock states the figure cannot be told (see `load`): say so, or the old stock looks already split. */}
      {loaded.stock && loaded.states && <p className="series-mark-note series-mark-without">{t('series.mark.withoutStates')}</p>}
      {markRefused && (
        <p role="alert" className="series-mark-note error">
          {sayMark(markRefused)}
        </p>
      )}
    </div>
  )

  if (!loaded.tracking.isTracked) return children(mark, null)

  async function switchSeries(series: Series, isActive: boolean) {
    setBusy(true)
    setListRefused(null)
    try {
      await saveSeries(productId!, { ...series, isActive })
      reread()
    } catch (cause) {
      setListRefused({ cause, series: series.value })
      if (cause instanceof ProblemError && cause.code === 'catalog.characteristic_stale') reread()
    } finally {
      setBusy(false)
    }
  }

  async function saveName(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || !editing) return
    const value = String(new FormData(event.currentTarget).get('value')).trim()
    setBusy(true)
    setNameRefused(null)
    try {
      if (editing.series) await saveSeries(productId!, { ...editing.series, value })
      else await addSeries(productId!, value)
      setEditing(null)
      setListRefused(null)
      reread()
    } catch (cause) {
      setNameRefused({ cause, series: value })
      if (cause instanceof ProblemError && cause.code === 'catalog.characteristic_stale') reread()
    } finally {
      setBusy(false)
    }
  }

  function edit(series: Series | null) {
    setNameRefused(null)
    setEditing({ series })
  }

  const list = (
    <section className="product-prices product-series" aria-labelledby={`${id}-title`}>
      <div className="product-series-head">
        <h3 id={`${id}-title`}>{t('series.card.title')}</h3>
        {writes && (
          <button type="button" className="journal-button" onClick={() => edit(null)}>
            {t('series.card.add')}
          </button>
        )}
      </div>
      {listRefused && (
        <p role="alert" className="error">
          {listRefused.cause instanceof ProblemError && listRefused.cause.code === 'catalog.characteristic_in_stock'
            ? t('series.card.inStock', { series: listRefused.series })
            : say(listRefused.cause)}
        </p>
      )}
      {loaded.stock && loaded.states && <p className="muted">{t('series.card.stock.newOnly')}</p>}
      {loaded.list.length === 0 ? (
        <p className="muted">{t('series.card.none')}</p>
      ) : (
        <div className="journal">
          <table className="journal-table">
            <thead>
              <tr>
                <th scope="col">{t('series.label')}</th>
                {loaded.stock && (
                  <th scope="col" className="amount">
                    {t(limited ? 'series.card.stock.own' : 'series.card.stock')}
                  </th>
                )}
                <th scope="col">{t('series.card.status')}</th>
                {writes && <td />}
              </tr>
            </thead>
            <tbody>
              {loaded.list.map((series) => (
                <tr key={series.id}>
                  <th scope="row" data-label={t('series.label')}>
                    {series.value}
                  </th>
                  {loaded.stock && (
                    <td className="amount" data-label={t(limited ? 'series.card.stock.own' : 'series.card.stock')}>
                      {figure(held(series.id))}
                    </td>
                  )}
                  <td data-label={t('series.card.status')}>{t(series.isActive ? 'series.card.active' : 'series.card.off')}</td>
                  {writes && (
                    <td className="series-actions">
                      <button type="button" className="journal-button" disabled={busy} onClick={() => edit(series)}>
                        {t('series.card.rename')}
                      </button>
                      <button type="button" className="journal-button" disabled={busy} onClick={() => void switchSeries(series, !series.isActive)}>
                        {t(series.isActive ? 'series.card.switchOff' : 'series.card.switchOn')}
                      </button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && (
        <DocumentDialog title={t(editing.series ? 'series.card.renameTitle' : 'series.card.new')} onClose={() => setEditing(null)}>
          <form className="price-form dialog-fields" {...validation.form((event) => void saveName(event))}>
            {validation.alert}
            <label>
              {t('series.card.name')}
              <input name="value" type="text" required maxLength={100} autoFocus autoComplete="off" defaultValue={editing.series?.value ?? ''} />
            </label>
            {nameRefused && (
              <p role="alert" className="error">
                {nameRefused.cause instanceof ProblemError && nameRefused.cause.code === 'catalog.characteristic_value_taken'
                  ? t('series.card.nameTaken', { series: nameRefused.series })
                  : say(nameRefused.cause)}
              </p>
            )}
            <div className="modal-actions">
              <button type="submit" className="journal-button primary" disabled={busy}>
                {t('record.save')}
                <kbd aria-hidden="true">Enter</kbd>
              </button>
              <button type="button" className="journal-button" onClick={() => setEditing(null)}>
                {t('journal.confirm.cancel')}
                <kbd aria-hidden="true">Esc</kbd>
              </button>
            </div>
          </form>
        </DocumentDialog>
      )}
    </section>
  )

  return children(mark, list)
}
