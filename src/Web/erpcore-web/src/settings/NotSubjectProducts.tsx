import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatPercent } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useProblemTitle } from '../i18n/useProblemTitle'
import type { VatRate } from '../journal/api'
import { ProblemError } from '../metadata/api'
import { answerLost } from '../sales/actionKeys'
import { changeVatRate, listNotSubject, type ProductAtNotSubject, type RateChanged } from './vatApi'

/** Above this many products the list gets a search box. */
const SEARCH_FROM = 10

/**
 * What is ticked. "All" covers products that are not loaded yet, so it is kept as the ones left out; otherwise the ticked ones
 * are kept with the version they were read at, which the server checks before it writes.
 */
type Selection = { all: true; except: ReadonlySet<string> } | { all: false; picked: ReadonlyMap<string, number> }

const EVERYTHING: Selection = { all: true, except: new Set() }
const NOTHING: Selection = { all: false, picked: new Map() }

const isTicked = (selection: Selection, id: string) =>
  selection.all ? !selection.except.has(id) : selection.picked.has(id)

function toggled(selection: Selection, product: ProductAtNotSubject): Selection {
  if (selection.all) {
    const except = new Set(selection.except)
    if (!except.delete(product.id)) except.add(product.id)
    return { all: true, except }
  }

  const picked = new Map(selection.picked)
  if (!picked.delete(product.id)) picked.set(product.id, product.version)
  return { all: false, picked }
}

type Shown = { items: ProductAtNotSubject[]; matching: number; next: string | null }

/** The products whose rate is still "not subject": a change of status leaves them as they are, so they are changed here. */
export function NotSubjectProducts({ rates, hint }: { rates: VatRate[]; hint?: string }) {
  const intl = useIntl()
  const t = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)
  const format = useDisplayFormat()
  const problemTitle = useProblemTitle()

  const [search, setSearch] = useState('')
  const [shown, setShown] = useState<Shown | null>(null)
  /** Of the whole list, whatever the search says. */
  const [total, setTotal] = useState(0)
  const [selection, setSelection] = useState<Selection>(EVERYTHING)
  const [chosenRate, setChosenRate] = useState('')
  const [asking, setAsking] = useState(false)
  const [busy, setBusy] = useState(false)
  const [outcome, setOutcome] = useState<(RateChanged & { rate: string }) | null>(null)
  const [failure, setFailure] = useState<string | null>(null)
  /** The list could not be read. Kept apart, so that a lost answer's message outlives the reread it causes. */
  const [loadFailure, setLoadFailure] = useState<string | null>(null)
  const [tick, setTick] = useState(0)
  // A page asked for under another search or before a change is thrown away.
  const generation = useRef(0)

  const said = (cause: unknown) =>
    cause instanceof ProblemError ? problemTitle(cause) : cause instanceof Error ? cause.message : String(cause)

  useEffect(() => {
    const abort = new AbortController()
    const current = ++generation.current
    Promise.all([listNotSubject(search, null, abort.signal), search === '' ? null : listNotSubject('', null, abort.signal)]).then(
      ([page, everything]) => {
        if (current !== generation.current) return
        setLoadFailure(null)
        setShown({ items: page.items, matching: page.total, next: page.next })
        setTotal((everything ?? page).total)
      },
      (cause: unknown) => {
        if (current !== generation.current || abort.signal.aborted) return
        setLoadFailure(said(cause))
      },
    )
    return () => abort.abort()
    // `said` is rebuilt on every render; the search and `tick` are what ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [search, tick])

  async function more() {
    if (shown?.next == null) return
    const current = generation.current
    setLoadFailure(null)
    try {
      const page = await listNotSubject(search, shown.next)
      if (current !== generation.current) return
      setShown((now) => now && { items: [...now.items, ...page.items], matching: page.total, next: page.next })
    } catch (cause) {
      if (current === generation.current) setLoadFailure(said(cause))
    }
  }

  // Of two rates that both read "0%" the name is what tells them apart.
  const options = rates
    .filter((rate) => rate.isEnabled && rate.category !== 'NotSubject')
    .sort((a, b) => b.percent - a.percent)
    .map((rate) => ({
      code: rate.code,
      text: rate.percent > 0 ? formatPercent(String(rate.percent), format) : (rate.label ?? rate.code),
    }))
  const rate = options.find((option) => option.code === chosenRate) ?? options[0]
  const count = selection.all ? Math.max(0, total - selection.except.size) : selection.picked.size
  const everyTicked = selection.all && selection.except.size === 0

  async function apply() {
    setAsking(false)
    if (rate === undefined || count === 0) return
    setBusy(true)
    setFailure(null)
    setOutcome(null)
    try {
      const result = await changeVatRate(
        selection.all
          ? { vatRate: rate.code, all: true, except: [...selection.except] }
          : { vatRate: rate.code, products: [...selection.picked].map(([id, version]) => ({ id, version })) },
      )
      setOutcome({ ...result, rate: rate.text })
      // What stays in the list was left out or refused: nothing of it is ticked again by itself.
      setSelection(NOTHING)
      setTick((now) => now + 1)
    } catch (cause) {
      if (answerLost(cause)) {
        setFailure(`${t('lost.unknown')} ${t('settings.vat.status.products.lost')}`)
        setSelection(NOTHING)
        setTick((now) => now + 1)
      } else {
        setFailure(said(cause))
      }
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="vat-products">
      {shown !== null && <h4>{t('settings.vat.status.products.title', { count: total })}</h4>}
      {hint !== undefined && <p>{hint}</p>}
      {outcome !== null && outcome.changed > 0 && (
        <p role="status" className="vat-products-done">
          {t('settings.vat.status.products.changed', { count: outcome.changed, rate: outcome.rate })}
        </p>
      )}
      {outcome !== null && outcome.notChanged.length > 0 && (
        <div role="alert" className="state-banner">
          <p>{t('settings.vat.status.products.notChanged', { count: outcome.notChanged.length })}</p>
          <ul>
            {outcome.notChanged.map((product) => {
              const reason = t(
                product.reason === 'catalog.not_found'
                  ? 'record.refusal.catalog.not_found'
                  : 'settings.vat.status.products.reason.changed',
              )
              // A product that is gone has no code and name any more.
              return <li key={product.id}>{product.name ? `${product.code} ${product.name}: ${reason}` : reason}</li>
            })}
          </ul>
        </div>
      )}
      {failure !== null && (
        <p role="alert" className="error">
          {failure}
        </p>
      )}
      {loadFailure !== null && (
        <>
          <p role="alert" className="error">
            {t('settings.loadError', { reason: loadFailure })}
          </p>
          <button type="button" className="journal-button" onClick={() => setTick((now) => now + 1)}>
            {t('journal.retry')}
          </button>
        </>
      )}
      {shown !== null && total === 0 && <p className="muted">{t('settings.vat.status.products.none')}</p>}
      {shown !== null && total > 0 && (
        <>
          <p className="muted">{t('settings.vat.status.products.hint')}</p>
          {(total > SEARCH_FROM || search !== '') && (
            <input
              type="search"
              className="vat-products-search"
              aria-label={t('settings.vat.status.products.search')}
              placeholder={t('settings.vat.status.products.search')}
              maxLength={100}
              value={search}
              onChange={(event) => setSearch(event.target.value)}
            />
          )}
          <div className="vat-products-bar">
            <label className="journal-toggle">
              <input
                type="checkbox"
                checked={everyTicked}
                ref={(box) => {
                  if (box) box.indeterminate = !everyTicked && count > 0
                }}
                onChange={() => setSelection(everyTicked ? NOTHING : EVERYTHING)}
              />
              {t('settings.vat.status.products.all', { count: total })}
            </label>
            <label>
              {t('settings.vat.status.products.rate')}{' '}
              <select value={rate?.code ?? ''} onChange={(event) => setChosenRate(event.target.value)}>
                {options.map((option) => (
                  <option key={option.code} value={option.code}>
                    {option.text}
                  </option>
                ))}
              </select>
            </label>
            <button
              type="button"
              className="journal-button primary"
              disabled={busy || count === 0 || rate === undefined}
              onClick={() => setAsking(true)}
            >
              {t('settings.vat.status.products.change', { count })}
            </button>
          </div>
          <div className="records journal">
            <table className="journal-table vat-products-table" data-cards>
              <thead>
                <tr>
                  <th>
                    <span className="visually-hidden">{t('settings.vat.status.products.tick')}</span>
                  </th>
                  <th>{t('journal.column.name')}</th>
                  <th>{t('settings.vat.status.products.code')}</th>
                </tr>
              </thead>
              <tbody>
                {shown.items.map((product) => (
                  <tr key={product.id}>
                    <td data-card="tick">
                      <input
                        type="checkbox"
                        aria-label={product.name}
                        checked={isTicked(selection, product.id)}
                        onChange={() => setSelection((now) => toggled(now, product))}
                      />
                    </td>
                    <td data-card="title">{product.name}</td>
                    <td data-card="code">{product.code}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {shown.next !== null && (
            <button type="button" className="journal-button" onClick={() => void more()}>
              {t('sales.list.more')} ({Math.max(0, shown.matching - shown.items.length)})
            </button>
          )}
        </>
      )}
      {asking && rate !== undefined && (
        <ConfirmDialog
          title={t('settings.vat.status.products.ask')}
          details={[
            [t('settings.vat.status.products.count'), String(count)],
            [t('settings.vat.status.products.rate'), rate.text],
          ]}
          message={t('settings.vat.status.products.askNote')}
          confirmLabel={t('journal.confirm.yes')}
          cancelLabel={t('journal.confirm.no')}
          onConfirm={() => void apply()}
          onCancel={() => setAsking(false)}
        />
      )}
    </div>
  )
}
