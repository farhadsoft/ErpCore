import { useState } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { Banner } from '../components/states'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { shareAndRound, totalsByCurrency, totalsByUnit } from '../journal/decimal'
import { quantityText } from '../reporting/quantityText'
import { SeriesText } from '../series/SeriesText'
import type { ActionKeys } from '../sales/actionKeys'
import type { StockDocument } from './api'
import { read } from './receiveForm'
import { expectedOf, isPositive, minus, returnUnarrived, sum, type WriteOffLineInput, writeOffTransfer } from './transit'
import { useTransferAction, type Outcome } from './transferAction'
import type { LineSeries, Products } from './TransferView'

/* The two questions about goods on the way that have no undo: taking back what never arrived, and writing it off. */

type Line = StockDocument['lines'][number]

type Props = {
  document: StockDocument
  products: Products
  series: LineSeries
  keys: ActionKeys
  outcome: Outcome
  from: string
  onCancel: () => void
}

/** One quantity the question asks for: of a line, up to what it may take. */
type Field = { id: string; line: Line; max: string; state: MessageKey; goingBack: boolean }

function useFields(fields: Field[], initial: (field: Field) => string) {
  const [typed, setTyped] = useState<Record<string, string>>(() =>
    Object.fromEntries(fields.map((field) => [field.id, initial(field)])),
  )
  const values = fields.map((field) => {
    const value = read(typed[field.id] ?? '0')
    return { field, value, tooMany: value !== null && isPositive(minus(value, field.max)) }
  })
  const entered = values.filter((row) => row.value !== null && isPositive(row.value))
  const ready = entered.length > 0 && values.every((row) => row.value !== null && !row.tooMany)
  return { typed, setTyped, values, entered, ready }
}

type FieldsProps = {
  rows: ReturnType<typeof useFields>['values']
  typed: Record<string, string>
  products: Products
  series: LineSeries
  label: MessageKey
  tooMany: MessageKey
  busy: boolean
  onType: (id: string, value: string) => void
}

function Fields({ rows, typed, products, series, label, tooMany, busy, onType }: FieldsProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  return (
    <ul className="transfer-cards transfer-question">
      {rows.map(({ field, value, tooMany: over }) => {
        const shown = (quantity: string) => quantityText(intl, format, quantity, products[field.line.productId]?.unit ?? null)
        const product = products[field.line.productId]?.name ?? ''
        const name = series[field.line.lineNo]
        const named = name ? text('series.ofProduct', { product, series: name }) : product
        return (
          <li key={field.id}>
            <div className="transfer-card-head">
              <div>
                <p className="transfer-card-title">
                  <ProductName product={products[field.line.productId]} />
                </p>
                {name && <SeriesText name={name} />}
                <p className={field.goingBack ? 'transfer-back' : 'muted'}>{text(field.state, { q: shown(field.max) })}</p>
              </div>
              <div className="transfer-arrived">
                <label>
                  <span>{text(label)}</span>
                  <input
                    type="text"
                    inputMode="decimal"
                    value={typed[field.id]}
                    aria-label={`${text(label)}: ${named}${field.goingBack ? `, ${text('transit.mark.back')}` : ''}`}
                    aria-invalid={value === null || over || undefined}
                    disabled={busy}
                    onChange={(event) => onType(field.id, event.target.value)}
                    onFocus={(event) => event.target.select()}
                  />
                </label>
                {value === null && <small className="transfer-fault">{text('transit.fault.quantity')}</small>}
                {over && <small className="transfer-fault">{text(tooMany, { q: shown(field.max) })}</small>}
              </div>
            </div>
          </li>
        )
      })}
    </ul>
  )
}

/** Goods that never arrived, or never left, back into the sending warehouse. Filled in as all of it. */
export function TransferReturnQuestion({ document, products, series, keys, outcome, from, onCancel }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const fields: Field[] = document.lines
    .filter((line) => isPositive(expectedOf(line)))
    .map((line) => ({ id: String(line.lineNo), line, max: expectedOf(line), state: 'transit.onTheWayOf', goingBack: false }))
  const { typed, setTyped, values, entered, ready } = useFields(fields, (field) => trimZeros(field.max))
  const { busy, failure, clearFailure, run } = useTransferAction(document, keys, outcome, 'transit.actionUnknown')
  const goingBack = document.lines.some((line) => isPositive(line.goingBack ?? '0'))

  function submit() {
    if (!ready) return
    const lines = entered.map(({ field, value }) => ({ lineNo: field.line.lineNo, quantity: value as string }))
    const back = totalsByUnit(entered.map(({ field, value }) => ({ quantity: value as string, unit: products[field.line.productId]?.unit ?? '' })))
      .map(({ unit, total }) => quantityText(intl, format, total, unit || null))
      .join(' · ')
    void run(['returns', lines], (key) => returnUnarrived(document.id, lines, key), {
      said: (sender) => text('transit.done.returned', { q: back, from: sender }),
    })
  }

  return (
    <ConfirmDialog
      title={text('transit.return.title', { from })}
      list={
        <>
          <Fields
            rows={values}
            typed={typed}
            products={products}
            series={series}
            label="transit.return.quantity"
            tooMany="transit.fault.tooManyReturned"
            busy={busy}
            onType={(id, value) => {
              clearFailure()
              setTyped((now) => ({ ...now, [id]: value }))
            }}
          />
          {(document.receipts ?? []).length === 0 && <p>{text('transit.return.nothingReceived')}</p>}
          {goingBack && <p>{text('transit.return.backApart')}</p>}
          {failure && <Banner role="alert">{failure}</Banner>}
        </>
      }
      message={text('transit.return.warning', { from })}
      confirmLabel={text(busy ? 'transit.saving' : 'transit.return')}
      cancelLabel={text('journal.confirm.no')}
      confirmDisabled={busy || !ready}
      onConfirm={submit}
      onCancel={() => {
        if (!busy) onCancel()
      }}
    />
  )
}

/**
 * Goods on the way booked as lost. What never arrived is filled in; goods going back are filled with 0, so one press can
 * not write off goods that are still coming.
 */
export function TransferWriteOffQuestion({ document, products, series, keys, outcome, from, onCancel }: Props) {
  const intl = useIntl()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const fields: Field[] = document.lines.flatMap((line) => [
    ...(isPositive(expectedOf(line))
      ? [{ id: `${line.lineNo}`, line, max: expectedOf(line), state: 'transit.onTheWayOf' as const, goingBack: false }]
      : []),
    ...(isPositive(line.goingBack ?? '0')
      ? [{ id: `${line.lineNo}back`, line, max: line.goingBack ?? '0', state: 'transit.goingBackOf' as const, goingBack: true }]
      : []),
  ])
  const { typed, setTyped, values, entered, ready } = useFields(fields, (field) => (field.goingBack ? '0' : trimZeros(field.max)))
  const { busy, failure, clearFailure, run } = useTransferAction(document, keys, outcome, 'transit.actionUnknown')

  // The server's share of the sent cost by running totals: what this takes on top of what was closed before.
  const losses = document.lines.flatMap((line) => {
    const taken = sum(entered.filter(({ field }) => field.line.lineNo === line.lineNo).map((row) => row.value as string))
    if (!line.totalCost || !ready || !isPositive(taken)) return []
    const closed = minus(line.quantity, line.open ?? '0')
    const share = (quantity: string) => shareAndRound(line.totalCost!.amount, quantity, line.quantity, 2)
    const before = share(closed)
    const after = share(sum([closed, taken]))
    return before === null || after === null ? [] : [{ amount: minus(after, before), currency: line.totalCost.currency }]
  })

  function submit() {
    if (!ready) return
    const lines = document.lines.flatMap((line): WriteOffLineInput[] => {
      const own = entered.filter(({ field }) => field.line.lineNo === line.lineNo)
      const never = own.find((row) => !row.field.goingBack)?.value
      const back = own.find((row) => row.field.goingBack)?.value
      return own.length === 0 ? [] : [{ lineNo: line.lineNo, ...(never && { neverArrived: never }), ...(back && { goingBack: back }) }]
    })
    void run(['write-offs', lines], (key) => writeOffTransfer(document.id, lines, key), {
      said: () => text('transit.done.writtenOff'),
    })
  }

  return (
    <ConfirmDialog
      title={text('transit.writeOff.title')}
      list={
        <>
          <Fields
            rows={values}
            typed={typed}
            products={products}
            series={series}
            label="transit.column.writtenOff"
            tooMany="transit.fault.tooManyWrittenOff"
            busy={busy}
            onType={(id, value) => {
              clearFailure()
              setTyped((now) => ({ ...now, [id]: value }))
            }}
          />
          {failure && <Banner role="alert">{failure}</Banner>}
        </>
      }
      totals={totalsByCurrency(losses).map(({ currency, total }) => [
        text('transit.loss'),
        total === null ? null : <MoneyText key={currency} amount={total} currency={currency} />,
      ])}
      message={text('transit.writeOff.warning', { from })}
      confirmLabel={text(busy ? 'transit.saving' : 'transit.writeOff')}
      cancelLabel={text('journal.confirm.no')}
      confirmDisabled={busy || !ready}
      onConfirm={submit}
      onCancel={() => {
        if (!busy) onCancel()
      }}
    />
  )
}
