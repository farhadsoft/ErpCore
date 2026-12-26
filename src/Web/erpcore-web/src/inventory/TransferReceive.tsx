import { useId, useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { Banner } from '../components/states'
import { usePhone } from '../components/usePhone'
import { useDocumentKeys } from '../documents/DocumentChrome'
import { useDisplayFormat } from '../i18n/displayFormat'
import { trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { totalsByUnit } from '../journal/decimal'
import { quantityText } from '../reporting/quantityText'
import { SeriesText } from '../series/SeriesText'
import type { ActionKeys } from '../sales/actionKeys'
import type { StockDocument } from './api'
import { faultsOf, toInput, weigh, type Entry, type Fault, type Reason } from './receiveForm'
import { expectedOf, isPositive, minus, receiveTransfer } from './transit'
import { useTransferAction, type Outcome, type Received } from './transferAction'
import type { LineSeries, Products } from './TransferView'

type Props = {
  document: StockDocument
  products: Products
  series: LineSeries
  keys: ActionKeys
  outcome: Outcome
  /** The form carries the document's toolbar, so its button stands where every document's does. */
  title: string
  close: ReactNode
}

const REASON_OPTIONS: [Reason, MessageKey][] = [
  ['short', 'transit.reason.short'],
  ['damaged', 'transit.reason.damaged'],
  ['wrong_goods', 'transit.reason.wrongGoods'],
  ['extra', 'transit.reason.extra'],
]

/** Whether all that was sent on this line is still expected: nothing of it received or going back. */
const asSent = (line: StockDocument['lines'][number]) => !isPositive(minus(line.quantity, expectedOf(line)))

/** What the expected quantity is called: after a part of it was received or sent back it is no longer what was sent. */
const expectedName = (lines: StockDocument['lines']): MessageKey =>
  lines.every(asSent) ? 'transit.column.sent' : 'transit.column.onTheWay'

/**
 * What arrived of a transfer (decisions 55, 57). Filled in as sent, so when all is right one press records it. A line that
 * differs needs a reason, and damaged goods need a choice: take them in or send them back.
 */
export function TransferReceive({ document, products, series, keys, outcome, title, close }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const ids = useId()
  const form = useRef<HTMLFormElement>(null)
  const [entries, setEntries] = useState<Record<number, Entry>>(() =>
    Object.fromEntries(
      document.lines.map((line) => [
        line.lineNo,
        { arrived: trimZeros(expectedOf(line)), open: false, reason: '', damaged: '', choice: '', note: '' } satisfies Entry,
      ]),
    ),
  )
  const [asked, setAsked] = useState(false)
  const { busy, failure, clearFailure, run } = useTransferAction(document, keys, outcome, 'transit.receiveUnknown')
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const unit = (productId: string) => products[productId]?.unit ?? null
  /** The line's product as a field label names it, with the series where it has one. */
  const lineName = (line: StockDocument['lines'][number]) => {
    const product = products[line.productId]?.name ?? ''
    return series[line.lineNo] ? text('series.ofProduct', { product, series: series[line.lineNo] }) : product
  }
  const shown = (value: string, productId: string) => quantityText(intl, format, value, unit(productId))
  const listed = document.lines.filter((line) => isPositive(expectedOf(line)))

  const set = (lineNo: number, patch: Partial<Entry>) => {
    clearFailure()
    setEntries((current) => ({ ...current, [lineNo]: { ...current[lineNo], ...patch } }))
  }

  /** One figure per unit, "2 pc · 1 l"; empty when there is nothing. */
  const perUnit = (rows: { quantity: string; unit: string }[]) =>
    totalsByUnit(rows.filter((row) => isPositive(row.quantity)))
      .map(({ unit: code, total }) => quantityText(intl, format, total, code || null))
      .join(' · ')

  const weighed = listed.map((line) => ({ line, entry: entries[line.lineNo], ...weigh(entries[line.lineNo], expectedOf(line)) }))
  const stays = perUnit(weighed.map((row) => ({ quantity: row.short, unit: unit(row.line.productId) ?? '' })))
  const back = perUnit(
    weighed.map((row) => ({
      quantity: row.entry.choice === 'back' ? (row.damaged ?? '0') : '0',
      unit: unit(row.line.productId) ?? '',
    })),
  )
  const differs = weighed.some((row) => isPositive(row.short) || row.entry.reason === 'damaged')
  const noReason = weighed.filter((row) => faultsOf(row.entry, expectedOf(row.line)).includes('reason')).length
  const summary = [stays && text('transit.summary.stays', { q: stays }), back && text('transit.summary.back', { q: back })]
    .filter(Boolean)
    .join(' · ')
  const action = text(differs ? 'transit.receiveDiffering' : 'transit.receive')

  const said = (): Received => {
    const key = stays
      ? back
        ? 'transit.done.staysAndBack'
        : 'transit.done.stays'
      : back
        ? 'transit.done.back'
        : 'transit.done.all'
    return { said: (from, to) => text(key, { from, to, s: stays, q: key === 'transit.done.stays' ? stays : back }) }
  }

  async function submit() {
    if (busy) return
    clearFailure()
    const wrong = document.lines.find((line) => faultsOf(entries[line.lineNo], expectedOf(line)).length > 0)
    if (wrong) {
      setAsked(true)
      // The panel holds the field that is missing, so it opens before the focus moves there.
      set(wrong.lineNo, { open: true })
      requestAnimationFrame(() => form.current?.querySelector<HTMLElement>(`[data-line="${wrong.lineNo}"] [aria-invalid="true"]`)?.focus())
      return
    }
    const lines = document.lines.map((line) => toInput(line.lineNo, entries[line.lineNo], expectedOf(line)))
    await run(lines, (key) => receiveTransfer(document.id, lines, key), said())
  }

  useDocumentKeys(form, { postClose: () => void submit() })

  const faults = (lineNo: number, expected: string): Fault[] => {
    const found = faultsOf(entries[lineNo], expected)
    // A wrong number is said at once; what is missing is said once the person has pressed the button.
    return asked ? found : found.filter((fault) => fault === 'quantity' || fault === 'tooMany')
  }
  const isOpen = (lineNo: number, expected: string) => {
    const entry = entries[lineNo]
    const { short, extra } = weigh(entry, expected)
    return entry.open || isPositive(short) || isPositive(extra)
  }
  const rowState = (lineNo: number, expected: string) =>
    faults(lineNo, expected).length > 0 ? 'fault' : isOpen(lineNo, expected) ? 'differs' : undefined

  function arrived(line: StockDocument['lines'][number]) {
    const expected = expectedOf(line)
    const entry = entries[line.lineNo]
    const found = faults(line.lineNo, expected)
    const { short } = weigh(entry, expected)
    const product = lineName(line)
    return (
      <div className="transfer-arrived">
        <label>
          <span>{text('transit.arrived')}</span>
          <input
            type="text"
            inputMode="decimal"
            value={entry.arrived}
            aria-label={`${text('transit.arrived')}: ${product}`}
            aria-invalid={found.includes('quantity') || found.includes('tooMany') || undefined}
            disabled={busy}
            onChange={(event) => set(line.lineNo, { arrived: event.target.value })}
            onFocus={(event) => event.target.select()}
          />
        </label>
        {found.includes('quantity') && <small className="transfer-fault">{text('transit.fault.quantity')}</small>}
        {found.includes('tooMany') && (
          <small className="transfer-fault">
            {text(asSent(line) ? 'transit.fault.tooMany' : 'transit.fault.tooManyOnWay', { q: shown(expected, line.productId) })}
          </small>
        )}
        {isPositive(short) && <small className="transfer-stays">{text('transit.line.stays', { q: shown(short, line.productId) })}</small>}
      </div>
    )
  }

  function problemLink(line: StockDocument['lines'][number]) {
    const open = isOpen(line.lineNo, expectedOf(line))
    const product = lineName(line)
    return (
      <button
        type="button"
        className="journal-button plain transfer-link"
        aria-expanded={open}
        aria-label={`${text(open ? 'transit.noProblem' : 'transit.problem')}: ${product}`}
        disabled={busy}
        onClick={() =>
          set(
            line.lineNo,
            open
              ? { open: false, arrived: trimZeros(expectedOf(line)), reason: '', damaged: '', choice: '', note: '' }
              : { open: true },
          )
        }
      >
        {text(open ? 'transit.noProblem' : 'transit.problem')}
      </button>
    )
  }

  function panel(line: StockDocument['lines'][number]) {
    const expected = expectedOf(line)
    const entry = entries[line.lineNo]
    const found = faults(line.lineNo, expected)
    const { arrived: figure, damaged } = weigh(entry, expected)
    const taken = figure === null ? null : isPositive(minus(figure, expected)) ? expected : figure
    const help =
      entry.reason === 'short' ? 'transit.help.short' : entry.reason === 'wrong_goods' ? 'transit.help.wrongGoods' : entry.reason === 'extra' ? 'transit.help.extra' : null
    const reasonHelp = `${ids}help${line.lineNo}`
    const damagedFault = `${ids}damaged${line.lineNo}`
    return (
      <div className="transfer-panel">
        {/* What is said about a field stands beside its label: inside, it would become part of the field's name. */}
        <div className="transfer-field">
          <label>
            {text('transit.reason')}
            <select
              value={entry.reason}
              aria-invalid={found.includes('reason') || undefined}
              aria-describedby={help ? reasonHelp : undefined}
              disabled={busy}
              onChange={(event) => set(line.lineNo, { open: true, reason: event.target.value as Entry['reason'], damaged: '', choice: '' })}
            >
              <option value="">{text('transit.reason.choose')}</option>
              {REASON_OPTIONS.map(([value, label]) => (
                <option key={value} value={value}>
                  {text(label)}
                </option>
              ))}
            </select>
          </label>
          {help && (
            <small className="muted" id={reasonHelp}>
              {text(help)}
            </small>
          )}
        </div>
        {entry.reason === 'damaged' && (
          <>
            <div className="transfer-field">
              <label>
                {text('transit.damagedQuantity')}
                <input
                  type="text"
                  inputMode="decimal"
                  value={entry.damaged}
                  aria-invalid={found.includes('damaged') || undefined}
                  aria-describedby={found.includes('damaged') ? damagedFault : undefined}
                  disabled={busy}
                  onChange={(event) => set(line.lineNo, { damaged: event.target.value })}
                />
              </label>
              {found.includes('damaged') && (
                <small className="transfer-fault" id={damagedFault}>
                  {text('transit.fault.damaged')}
                </small>
              )}
            </div>
            <fieldset className="transfer-choice" disabled={busy}>
              <legend>{text('transit.damagedWhat')}</legend>
              {(
                [
                  ['in', 'transit.takeIn'],
                  ['back', 'transit.sendBack'],
                ] as const
              ).map(([value, label]) => (
                <label key={value}>
                  <input
                    type="radio"
                    name={`${ids}choice${line.lineNo}`}
                    checked={entry.choice === value}
                    aria-invalid={found.includes('choice') || undefined}
                    onChange={() => set(line.lineNo, { choice: value })}
                  />
                  {text(label)}
                </label>
              ))}
              {found.includes('choice') && <small className="transfer-fault">{text('transit.fault.choice')}</small>}
              {entry.choice === 'in' && <small className="muted">{text('transit.allTaken')}</small>}
              {entry.choice === 'back' && damaged !== null && taken !== null && (
                <small className="transfer-back">
                  {text('transit.splitBack', {
                    a: shown(minus(taken, damaged), line.productId),
                    b: shown(damaged, line.productId),
                  })}
                </small>
              )}
            </fieldset>
          </>
        )}
        <label className="transfer-panel-note">
          {text('transit.note')}
          <input type="text" maxLength={500} value={entry.note} disabled={busy} onChange={(event) => set(line.lineNo, { open: true, note: event.target.value })} />
        </label>
      </div>
    )
  }

  const notes = (
    <>
      {failure && <Banner role="alert">{failure}</Banner>}
      {asked && noReason > 0 && (
        <p role="alert" className="error">
          {text('transit.fault.noReason', { n: noReason })}
        </p>
      )}
      {summary && <p className="transfer-summary">{summary}</p>}
    </>
  )
  const button = (
    <button type="submit" className="journal-button primary" disabled={busy} aria-keyshortcuts="Control+Enter">
      {action}
      {!phone && <kbd aria-hidden="true">Ctrl+Enter</kbd>}
    </button>
  )

  return (
    <form
      ref={form}
      className="transfer-receive"
      noValidate
      onSubmit={(event) => {
        event.preventDefault()
        void submit()
      }}
    >
      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {/* A phone keeps the button at the foot, under the thumb. */}
        {!phone && button}
        <span className="journal-toolbar-end">{close}</span>
      </div>
      {!phone && notes}
      {phone ? (
        <ul className="transfer-cards">
          {listed.map((line) => {
            const expected = expectedOf(line)
            return (
              <li key={line.lineNo} data-line={line.lineNo} data-state={rowState(line.lineNo, expected)}>
                <div className="transfer-card-head">
                  <div>
                    <p className="transfer-card-title">
                      {line.lineNo}. <ProductName product={products[line.productId]} />
                    </p>
                    {series[line.lineNo] && <SeriesText name={series[line.lineNo]} />}
                    <p className="muted">
                      {text(expectedName([line]))}: <b>{shown(expected, line.productId)}</b>
                    </p>
                  </div>
                  {arrived(line)}
                </div>
                {isOpen(line.lineNo, expected) && panel(line)}
                {problemLink(line)}
              </li>
            )
          })}
        </ul>
      ) : (
        <table className="document-lines transfer-table">
          <thead>
            <tr>
              <th>{text('form.line.no')}</th>
              <th>{text('form.line.product')}</th>
              <th className="amount">{text(expectedName(listed))}</th>
              <th className="amount">{text('transit.arrived')}</th>
              <th />
            </tr>
          </thead>
          {listed.map((line) => {
            const expected = expectedOf(line)
            return (
              <tbody key={line.lineNo} data-line={line.lineNo} data-state={rowState(line.lineNo, expected)}>
                <tr>
                  <td>{line.lineNo}</td>
                  <td>
                    <ProductName product={products[line.productId]} />
                    {series[line.lineNo] && <SeriesText name={series[line.lineNo]} />}
                  </td>
                  <td className="amount">{shown(expected, line.productId)}</td>
                  <td className="amount">{arrived(line)}</td>
                  <td>{problemLink(line)}</td>
                </tr>
                {isOpen(line.lineNo, expected) && (
                  <tr>
                    <td />
                    <td colSpan={4}>{panel(line)}</td>
                  </tr>
                )}
              </tbody>
            )
          })}
        </table>
      )}
      {phone && (
        <div className="transfer-receive-bar">
          {notes}
          {button}
        </div>
      )}
    </form>
  )
}
