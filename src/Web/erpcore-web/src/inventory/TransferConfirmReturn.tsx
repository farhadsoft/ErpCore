import { useRef, useState, type ReactNode } from 'react'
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
import { read } from './receiveForm'
import { confirmReturn, isPositive, minus } from './transit'
import { useTransferAction, type Outcome } from './transferAction'
import type { LineSeries, Products } from './TransferView'

type Props = {
  document: StockDocument
  products: Products
  series: LineSeries
  keys: ActionKeys
  outcome: Outcome
  from: string
  title: string
  close: ReactNode
}

/** The sending warehouse confirms that goods sent back by the receiving side are in it again. Filled in as all of them. */
export function TransferConfirmReturn({ document, products, series, keys, outcome, from, title, close }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const form = useRef<HTMLFormElement>(null)
  const lines = document.lines.filter((line) => isPositive(line.goingBack ?? '0'))
  const [typed, setTyped] = useState<Record<number, string>>(() =>
    Object.fromEntries(lines.map((line) => [line.lineNo, trimZeros(line.goingBack ?? '0')])),
  )
  const [note, setNote] = useState('')
  const { busy, failure, clearFailure, run } = useTransferAction(document, keys, outcome, 'transit.actionUnknown')
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const shown = (value: string, productId: string) => quantityText(intl, format, value, products[productId]?.unit ?? null)

  /** The line's product as a field label names it, with the series where it has one. */
  const lineName = (line: StockDocument['lines'][number]) => {
    const product = products[line.productId]?.name ?? ''
    return series[line.lineNo] ? text('series.ofProduct', { product, series: series[line.lineNo] }) : product
  }

  const rows = lines.map((line) => {
    const max = line.goingBack ?? '0'
    const value = read(typed[line.lineNo])
    return { line, max, value, tooMany: value !== null && isPositive(minus(value, max)) }
  })
  const entered = rows.filter((row) => row.value !== null && isPositive(row.value))
  const ready = entered.length > 0 && rows.every((row) => row.value !== null && !row.tooMany)

  /** One figure per unit of what would still be going back afterwards; empty when nothing. */
  const left = () =>
    totalsByUnit(
      rows.map((row) => ({ quantity: minus(row.max, row.value ?? '0'), unit: products[row.line.productId]?.unit ?? '' })),
    )
      .filter(({ total }) => total !== null && isPositive(total))
      .map(({ unit, total }) => quantityText(intl, format, total, unit || null))
      .join(' · ')

  function submit() {
    if (!ready) return
    const sent = entered.map((row) => ({ lineNo: row.line.lineNo, quantity: row.value as string }))
    const still = left()
    const trimmed = note.trim()
    void run(['return-confirmations', sent, trimmed], (key) => confirmReturn(document.id, sent, trimmed, key), {
      said: (sender) =>
        [text('transit.done.confirmed', { from: sender }), still && text('transit.done.stillBack', { q: still })].filter(Boolean).join(' '),
    })
  }

  useDocumentKeys(form, { postClose: submit })

  const damaged = (lineNo: number) =>
    (document.receipts ?? [])
      .flatMap((receipt) => receipt.lines)
      .filter((row) => row.lineNo === lineNo && row.outcome === 'damaged_back')
      .map((row, index) => (
        <small className="field-note transfer-note" key={index}>
          <b>{text('transit.reason.damaged')}</b>
          {row.note ? ` · ${row.note}` : ''}
        </small>
      ))

  const arrived = (row: (typeof rows)[number]) => (
    <div className="transfer-arrived">
      <label>
        <span>{text('transit.arrived')}</span>
        <input
          type="text"
          inputMode="decimal"
          value={typed[row.line.lineNo]}
          aria-label={`${text('transit.arrived')}: ${lineName(row.line)}`}
          aria-invalid={row.value === null || row.tooMany || undefined}
          disabled={busy}
          onChange={(event) => {
            clearFailure()
            setTyped((now) => ({ ...now, [row.line.lineNo]: event.target.value }))
          }}
          onFocus={(event) => event.target.select()}
        />
      </label>
      {row.value === null && <small className="transfer-fault">{text('transit.fault.quantity')}</small>}
      {row.tooMany && <small className="transfer-fault">{text('transit.fault.tooManyConfirmed', { q: shown(row.max, row.line.productId) })}</small>}
    </div>
  )

  const button = (
    <button type="submit" className="journal-button primary" disabled={busy || !ready} aria-keyshortcuts="Control+Enter">
      {text(busy ? 'transit.saving' : 'transit.confirmReturn')}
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
        submit()
      }}
    >
      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {!phone && button}
        <span className="journal-toolbar-end">{close}</span>
      </div>
      {!phone && failure && <Banner role="alert">{failure}</Banner>}
      {phone ? (
        <ul className="transfer-cards">
          {rows.map((row) => (
            <li key={row.line.lineNo}>
              <div className="transfer-card-head">
                <div>
                  <p className="transfer-card-title">
                    {row.line.lineNo}. <ProductName product={products[row.line.productId]} />
                  </p>
                  {series[row.line.lineNo] && <SeriesText name={series[row.line.lineNo]} />}
                  {damaged(row.line.lineNo)}
                  <p className="muted">
                    {text('transit.column.comingBack')}: <b>{shown(row.max, row.line.productId)}</b>
                  </p>
                </div>
                {arrived(row)}
              </div>
            </li>
          ))}
        </ul>
      ) : (
        <table className="document-lines transfer-table">
          <thead>
            <tr>
              <th>{text('form.line.no')}</th>
              <th>{text('form.line.product')}</th>
              <th className="amount">{text('transit.column.comingBack')}</th>
              <th className="amount">{text('transit.arrived')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.line.lineNo}>
                <td>{row.line.lineNo}</td>
                <td>
                  <ProductName product={products[row.line.productId]} />
                  {series[row.line.lineNo] && <SeriesText name={series[row.line.lineNo]} />}
                  {damaged(row.line.lineNo)}
                </td>
                <td className="amount">{shown(row.max, row.line.productId)}</td>
                <td className="amount">{arrived(row)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <label className="transfer-panel-note">
        {text('transit.note')}
        <input type="text" maxLength={500} value={note} disabled={busy} onChange={(event) => setNote(event.target.value)} />
      </label>
      <p className="muted">{text('transit.confirmReturn.cost', { from })}</p>
      {phone && (
        <div className="transfer-receive-bar">
          {failure && <Banner role="alert">{failure}</Banner>}
          {button}
        </div>
      )}
    </form>
  )
}
