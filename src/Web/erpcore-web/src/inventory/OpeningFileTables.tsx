import { memo, useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney, formatQuantity, formatTrimmedQuantity, formatUnitCost } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { OpeningDocumentSummary, OpeningRow, OpeningWarehouseTotals } from './openingFileApi'
import { useOpeningFileText } from './openingFileText'

/* The tables of a checked and of a loaded opening stock file. A server that hides costs sends none, and no cost column shows. */

function useTableText() {
  const intl = useIntl()
  return (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
}

/** What each warehouse gets, beside what it already holds from earlier loads: the figures to compare with the old records. */
export function WarehouseTotals({ warehouses, currency }: { warehouses: OpeningWarehouseTotals[]; currency: string }) {
  const text = useTableText()
  const format = useDisplayFormat()
  const costs = warehouses.some((warehouse) => warehouse.totalCost !== undefined)
  const loaded = warehouses.some((warehouse) => warehouse.existingLineCount > 0)
  const money = (amount: string | undefined) => (amount === undefined ? '' : formatMoney(amount, currency, format))
  const count = (value: number) => formatQuantity(String(value), format)

  return (
    <div className="journal">
      <h3>{text('openingFile.warehouses')}</h3>
      <table className="journal-table" data-cards aria-label={text('openingFile.warehouses')}>
        <thead>
          <tr>
            <th>{text('openingFile.column.warehouse')}</th>
            <th>{text('openingFile.column.name')}</th>
            <th className="amount">{text('openingFile.head.toLoad')}</th>
            {costs && <th className="amount">{text('journal.column.totalCost')}</th>}
            {loaded && <th className="amount">{text('openingFile.head.loadedLines')}</th>}
            {loaded && costs && <th className="amount">{text('openingFile.head.loadedTotal')}</th>}
          </tr>
        </thead>
        <tbody>
          {warehouses.map((warehouse) => (
            <tr key={warehouse.id}>
              <td data-card="title">{warehouse.code}</td>
              <td data-label={text('openingFile.column.name')}>{warehouse.name}</td>
              <td className="amount" data-label={text('openingFile.head.toLoad')}>
                {count(warehouse.lineCount)}
              </td>
              {costs && (
                <td className="amount" data-card="amount" data-label={text('journal.column.totalCost')}>
                  {money(warehouse.totalCost)}
                </td>
              )}
              {loaded && (
                <td className="amount" data-label={text('openingFile.head.loadedLines')}>
                  {count(warehouse.existingLineCount)}
                </td>
              )}
              {loaded && costs && (
                <td className="amount" data-label={text('openingFile.head.loadedTotal')}>
                  {money(warehouse.existingTotalCost)}
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/** Every row of the file and what will happen to it. A file holds 2,000 rows, so it is drawn again only when it changes. */
export const FileRows = memo(function FileRows({ rows, currency }: { rows: OpeningRow[]; currency: string }) {
  const text = useTableText()
  const format = useDisplayFormat()
  const { rowError } = useOpeningFileText()
  const invalid = rows.filter((row) => row.outcome === 'invalid').length
  const [onlyBad, setOnlyBad] = useState(invalid > 0)
  const shown = onlyBad && invalid > 0 ? rows.filter((row) => row.outcome === 'invalid') : rows
  const costs = rows.some((row) => row.unitCost !== undefined || row.totalCost !== undefined)

  const outcome = (row: OpeningRow) => {
    if (row.outcome === 'invalid') {
      return (
        <>
          <strong>{text('openingFile.outcome.invalid')}</strong>
          {row.errors.map((error, index) => (
            <div key={index}>{rowError(error)}</div>
          ))}
        </>
      )
    }
    if (row.outcome === 'existing') {
      return row.documentNumber
        ? text('openingFile.inDocument', { number: row.documentNumber })
        : text('openingFile.outcome.existing')
    }
    if (row.outcome === 'empty') return text('openingFile.outcome.empty')
    return (
      <>
        {text('openingFile.outcome.new')}
        {row.rounded && <div className="muted">{text('openingFile.row.rounded')}</div>}
      </>
    )
  }

  return (
    <div className="journal">
      <h3>{text('openingFile.rows')}</h3>
      {invalid > 0 && invalid < rows.length && (
        <label className="check">
          <input type="checkbox" checked={onlyBad} onChange={(event) => setOnlyBad(event.target.checked)} />
          {text('openingFile.onlyBad')}
        </label>
      )}
      <table className="journal-table" data-cards aria-label={text('openingFile.rows')}>
        <thead>
          <tr>
            <th className="amount">{text('openingFile.head.row')}</th>
            <th>{text('form.line.product')}</th>
            <th>{text('openingFile.head.result')}</th>
            <th>{text('form.field.warehouse')}</th>
            <th className="amount">{text('posting.quantity')}</th>
            {costs && <th className="amount">{text('posting.unitCost')}</th>}
            {costs && <th className="amount">{text('journal.column.totalCost')}</th>}
          </tr>
        </thead>
        <tbody>
          {shown.map((row) => (
            <tr key={row.row}>
              <td className="amount" data-card="aside">
                {row.row}
              </td>
              <td data-card="title">{[row.productCode, row.productName].filter(Boolean).join(' · ') || '—'}</td>
              <td data-label={text('openingFile.head.result')}>{outcome(row)}</td>
              <td data-label={text('form.field.warehouse')}>{row.warehouseCode || '—'}</td>
              <td className="amount" data-label={text('posting.quantity')}>
                {row.quantity ? formatTrimmedQuantity(row.quantity, format) : '—'}
              </td>
              {costs && (
                <td className="amount" data-label={text('posting.unitCost')}>
                  {row.unitCost ? formatUnitCost(row.unitCost, format) : '—'}
                </td>
              )}
              {costs && (
                <td className="amount" data-card="amount" data-label={text('journal.column.totalCost')}>
                  {row.totalCost ? formatMoney(row.totalCost, currency, format) : '—'}
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
})

/** The documents a load made, each opening its own page. */
export function LoadedDocuments({
  documents,
  currency,
  onOpen,
}: {
  documents: OpeningDocumentSummary[]
  currency: string
  onOpen: (id: string) => void
}) {
  const text = useTableText()
  const format = useDisplayFormat()
  const costs = documents.some((document) => document.totalCost !== undefined)

  return (
    <div className="journal">
      <table className="journal-table" data-cards aria-label={text('openingFile.documents')}>
        <thead>
          <tr>
            <th>{text('journal.column.number')}</th>
            <th>{text('form.field.warehouse')}</th>
            <th className="amount">{text('journal.column.lines')}</th>
            {costs && <th className="amount">{text('journal.column.totalCost')}</th>}
          </tr>
        </thead>
        <tbody>
          {documents.map((document) => (
            <tr key={document.id}>
              <td data-card="title">
                <button type="button" className="journal-number plain" onClick={() => onOpen(document.id)}>
                  {document.number}
                </button>
              </td>
              <td data-label={text('form.field.warehouse')}>{document.warehouseCode}</td>
              <td className="amount" data-label={text('journal.column.lines')}>
                {formatQuantity(String(document.lineCount), format)}
              </td>
              {costs && (
                <td className="amount" data-card="amount" data-label={text('journal.column.totalCost')}>
                  {document.totalCost === undefined ? '' : formatMoney(document.totalCost, currency, format)}
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
