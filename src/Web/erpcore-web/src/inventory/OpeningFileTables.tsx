import { memo, useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney, formatQuantity, formatTrimmedQuantity, formatUnitCost } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import {
  isSeriesWithoutName,
  type OpeningDocumentSummary,
  type OpeningLoad,
  type OpeningOutcome,
  type OpeningRow,
  type OpeningUnnamed,
  type OpeningWarehouseTotals,
} from './openingFileApi'
import { useOpeningFileText } from './openingFileText'
import { useVatWords } from '../sales/useVatWords'

/* The tables of a checked and of a loaded opening stock file. A server that hides costs sends none, and no cost column shows. */

function useTableText() {
  const intl = useIntl()
  return (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
}

/** The product of a row, with its series under it: two rows may differ in nothing else. */
function useProductCell() {
  const text = useTableText()
  return (row: OpeningRow | OpeningUnnamed, withoutSeries = false) => {
    const product = [row.productCode, row.productName].filter(Boolean).join(' · ')
    if (withoutSeries) {
      return (
        <>
          {product}
          <div>
            <strong>{text('series.none')}</strong>
          </div>
        </>
      )
    }
    if (!row.characteristic) return product || '—'
    return (
      <span className="opening-product">
        {product}
        <span className="opening-series">
          <strong>{text('series.value', { series: row.characteristic })}</strong>
          {'newCharacteristic' in row && row.newCharacteristic && (
            <>
              {' '}
              <span className="tag new-series">{text('openingFile.row.newSeries')}</span>
            </>
          )}
        </span>
      </span>
    )
  }
}

/** Why a row is not booked. Each outcome has its own words: none of them may read as "will be added". */
const NOT_BOOKED: Partial<Record<OpeningOutcome, MessageKey>> = {
  not_received: 'openingFile.outcome.notReceived',
  more: 'openingFile.outcome.more',
  below_zero: 'openingFile.outcome.belowZero',
  counted: 'openingFile.outcome.counted',
  later_opening: 'openingFile.outcome.laterOpening',
  no_cost: 'openingFile.outcome.noCost',
  no_value: 'openingFile.outcome.noValue',
}

/** A row the person has to act on or look at before the load. */
const needsLook = (row: OpeningRow) =>
  row.priorOpening !== undefined ||
  row.costDiffers === true ||
  row.newCharacteristic === true ||
  isSeriesWithoutName(row) ||
  !['new', 'existing', 'empty'].includes(row.outcome)

/** The refusals that say the series written on a row is not one the product has. */
const NO_SERIES_HERE = ['inventory.opening_row_characteristic_not_tracked', 'inventory.opening_row_characteristic_off']

/**
 * The products the checked file shows to be kept by series: a row or a line of the book names one. The server sends no series
 * both for the stock that has none and for a product kept without series; this tells them apart.
 */
function keptBySeries(rows: OpeningRow[], unnamed: OpeningUnnamed[]) {
  const taken = rows.filter((row) => !row.errors.some((error) => NO_SERIES_HERE.includes(error.code)))
  return new Set([...taken, ...unnamed].filter((line) => line.characteristic).map((line) => line.productCode))
}

/** What each warehouse gets, in pieces as the file and the book have them: the figures to compare with the old records. */
export function WarehouseTotals({ warehouses, currency }: { warehouses: OpeningWarehouseTotals[]; currency: string }) {
  const text = useTableText()
  const format = useDisplayFormat()
  const costs = warehouses.some((warehouse) => warehouse.totalCost !== undefined)
  const loaded = warehouses.some((warehouse) => warehouse.existingLineCount > 0)
  const money = (amount: string | undefined) => (amount === undefined ? '' : formatMoney(amount, currency, format))
  const count = (value: number) => formatQuantity(String(value), format)
  const pieces = [
    ['openingFile.head.file', 'fileQuantity'],
    ['openingFile.head.book', 'bookQuantity'],
    ['openingFile.head.add', 'addQuantity'],
    ['openingFile.head.moved', 'movedSinceQuantity'],
  ] as const

  return (
    <div className="journal">
      <h3>{text('openingFile.warehouses')}</h3>
      <table className="journal-table" data-cards aria-label={text('openingFile.warehouses')}>
        <thead>
          <tr>
            <th>{text('openingFile.column.warehouse')}</th>
            <th>{text('openingFile.column.name')}</th>
            {pieces.map(([head]) => (
              <th key={head} className="amount">
                {text(head)}
              </th>
            ))}
            <th className="amount">{text('openingFile.head.toLoad')}</th>
            {costs && <th className="amount">{text('openingFile.head.addCost')}</th>}
            {loaded && <th className="amount">{text('openingFile.head.loadedLines')}</th>}
          </tr>
        </thead>
        <tbody>
          {warehouses.map((warehouse) => (
            <tr key={warehouse.id}>
              <td data-card="title">{warehouse.code}</td>
              <td data-label={text('openingFile.column.name')}>{warehouse.name}</td>
              {pieces.map(([head, field]) => (
                <td key={head} className="amount" data-label={text(head)}>
                  {formatTrimmedQuantity(warehouse[field], format)}
                </td>
              ))}
              <td className="amount" data-label={text('openingFile.head.toLoad')}>
                {count(warehouse.lineCount)}
              </td>
              {costs && (
                <td className="amount" data-card="amount" data-label={text('openingFile.head.addCost')}>
                  {money(warehouse.totalCost)}
                </td>
              )}
              {loaded && (
                <td className="amount" data-label={text('openingFile.head.loadedLines')}>
                  {count(warehouse.existingLineCount)}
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
  const words = useVatWords()
  const format = useDisplayFormat()
  const { rowError } = useOpeningFileText()
  const productCell = useProductCell()
  const invalid = rows.filter((row) => row.outcome === 'invalid').length
  // Rows with errors are what to correct; without any, the ones to count or to look at.
  const wanted = invalid > 0 ? rows.filter((row) => row.outcome === 'invalid') : rows.filter(needsLook)
  const [only, setOnly] = useState(invalid > 0)
  // Up to 2,000 rows stand under the warehouse totals, so they are unfolded only when a row is wrong (ERPCO-1101).
  const [open, setOpen] = useState(() =>
    rows.some((row) => row.priorOpening !== undefined || row.costDiffers === true || !['new', 'existing', 'empty'].includes(row.outcome)),
  )
  const shown = only && wanted.length > 0 ? wanted : rows
  const quantity = (value: string | null | undefined) => (value ? formatTrimmedQuantity(value, format) : '—')
  const costs = rows.some((row) => row.unitCost !== undefined || row.totalCost !== undefined)

  const outcome = (row: OpeningRow) => {
    if (row.outcome === 'invalid') {
      return (
        <>
          <strong>{text('openingFile.outcome.invalid')}</strong>
          {row.errors.map((error, index) => (
            <div key={index}>{rowError(error, row.characteristic)}</div>
          ))}
        </>
      )
    }
    if (row.outcome === 'existing') {
      return (
        <>
          {row.documentNumber
            ? text('openingFile.inDocument', { number: row.documentNumber })
            : text('openingFile.outcome.existing')}
          {row.costDiffers && <div className="muted">{text('openingFile.row.costDiffers')}</div>}
        </>
      )
    }
    if (row.outcome === 'empty') return text('openingFile.outcome.empty')
    // Anything but `new`, a code this bundle does not know included, is not added.
    if (row.outcome !== 'new') return text(NOT_BOOKED[row.outcome] ?? 'openingFile.outcome.notBooked')
    return (
      <>
        {text('openingFile.outcome.new')}
        {row.priorOpening && (
          <div>
            <strong>
              {text('openingFile.row.priorOpening', {
                date: formatDate(row.priorOpening.date, format),
                number: row.priorOpening.documentNumber ?? '—',
              })}
            </strong>
          </div>
        )}
        {row.rounded && <div className="muted">{text('openingFile.row.rounded')}</div>}
      </>
    )
  }

  if (!open) {
    return (
      <p>
        <button type="button" className="journal-button" onClick={() => setOpen(true)}>
          {text('openingFile.rows.show', { count: formatQuantity(String(rows.length), format) })}
        </button>
      </p>
    )
  }

  return (
    <div className="journal">
      <h3>{text('openingFile.rows')}</h3>
      {wanted.length > 0 && wanted.length < rows.length && (
        <label className="check">
          <input type="checkbox" checked={only} onChange={(event) => setOnly(event.target.checked)} />
          {text(invalid > 0 ? 'openingFile.onlyBad' : 'openingFile.onlyLook')}
        </label>
      )}
      <table className="journal-table" data-cards aria-label={text('openingFile.rows')}>
        <thead>
          <tr>
            <th className="amount">{text('openingFile.head.row')}</th>
            <th>{text('form.line.product')}</th>
            <th>{text('openingFile.head.result')}</th>
            <th>{text('form.field.warehouse')}</th>
            <th className="amount">{text('openingFile.head.file')}</th>
            <th className="amount">{text('openingFile.head.book')}</th>
            <th className="amount">{text('openingFile.head.add')}</th>
            <th className="amount">{text('openingFile.head.moved')}</th>
            {costs && <th className="amount">{text(words('posting.unitCost'))}</th>}
            {costs && <th className="amount">{text('openingFile.head.fileCost')}</th>}
          </tr>
        </thead>
        <tbody>
          {shown.map((row) => (
            <tr key={row.row}>
              <td className="amount" data-card="aside">
                {row.row}
              </td>
              <td data-card="title">{productCell(row)}</td>
              <td data-label={text('openingFile.head.result')}>{outcome(row)}</td>
              <td data-label={text('form.field.warehouse')}>{row.warehouseCode || '—'}</td>
              <td className="amount" data-label={text('openingFile.head.file')}>
                {quantity(row.quantity)}
              </td>
              <td className="amount" data-label={text('openingFile.head.book')}>
                {quantity(row.book)}
              </td>
              <td className="amount" data-label={text('openingFile.head.add')}>
                {quantity(row.toAdd)}
              </td>
              <td className="amount" data-label={text('openingFile.head.moved')}>
                {quantity(row.movedSince)}
              </td>
              {costs && (
                <td className="amount" data-label={text(words('posting.unitCost'))}>
                  {row.unitCost ? formatUnitCost(row.unitCost, format) : '—'}
                </td>
              )}
              {costs && (
                <td className="amount" data-card="amount" data-label={text('openingFile.head.fileCost')}>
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

/** What the book holds in the file's warehouses and the file does not name: nothing is booked for it, so it is counted. */
export const NotInFile = memo(function NotInFile({
  products,
  count,
  rows,
}: {
  products: OpeningUnnamed[]
  count: number
  rows: OpeningRow[]
}) {
  const text = useTableText()
  const productCell = useProductCell()
  const format = useDisplayFormat()
  const total = (value: number) => formatQuantity(String(value), format)
  const bySeries = keptBySeries(rows, products)

  return (
    <div className="journal">
      <h3>{text('openingFile.notInFile')}</h3>
      {count > products.length && (
        <p className="muted">{text('openingFile.notInFile.first', { shown: total(products.length), count: total(count) })}</p>
      )}
      <table className="journal-table" data-cards aria-label={text('openingFile.notInFile')}>
        <thead>
          <tr>
            <th>{text('form.line.product')}</th>
            <th>{text('form.field.warehouse')}</th>
            <th className="amount">{text('openingFile.head.book')}</th>
          </tr>
        </thead>
        <tbody>
          {products.map((product, index) => (
            <tr key={index}>
              <td data-card="title">
                {productCell(product, !product.characteristic && bySeries.has(product.productCode))}
              </td>
              <td data-label={text('form.field.warehouse')}>{product.warehouseCode}</td>
              <td className="amount" data-card="amount" data-label={text('openingFile.head.book')}>
                {formatTrimmedQuantity(product.quantity, format)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
})

/** One file loaded while the screen has been open, as the server answered it. */
export type LoadedFile = { name: string; load: OpeningLoad }

/** What the files before this one put in stock (ERPCO-1101), so the next file does not start from a blank screen. */
export function EarlierFiles({ files, open }: { files: LoadedFile[]; open: boolean }) {
  const text = useTableText()
  const format = useDisplayFormat()
  const count = (value: number) => formatQuantity(String(value), format)
  const amounts = files.map((file) => file.load.totalCost)
  // A server that hides costs sends none.
  const costs = amounts.every((amount) => amount !== undefined)
  const total = costs ? addDecimals(amounts as string[]) : null
  // One company, so one currency.
  const money = (amount: string) => formatMoney(amount, files[0].load.currency, format)
  const documents = files.reduce((sum, file) => sum + file.load.documents.length, 0)

  return (
    <details className="opening-help opening-earlier" open={open}>
      <summary>
        {text('openingFile.earlier', { files: count(files.length), documents: count(documents) })}
        {total !== null && (
          <>
            {' '}
            {text('journal.column.totalCost')}: <strong>{money(total)}</strong>
          </>
        )}
      </summary>
      <div className="journal">
        <table className="journal-table" data-cards aria-label={text('openingFile.earlier.table')}>
          <thead>
            <tr>
              <th>{text('openingFile.confirm.file')}</th>
              <th>{text('journal.column.date')}</th>
              <th>{text('form.field.warehouse')}</th>
              <th className="amount">{text('openingFile.documents')}</th>
              {costs && <th className="amount">{text('journal.column.totalCost')}</th>}
            </tr>
          </thead>
          <tbody>
            {files.map((file, index) => (
              <tr key={index}>
                <td data-card="title">{file.name}</td>
                <td data-label={text('journal.column.date')}>{formatDate(file.load.asOf, format)}</td>
                <td data-label={text('form.field.warehouse')}>
                  {[...new Set(file.load.documents.map((document) => document.warehouseCode))].join(', ')}
                </td>
                <td className="amount" data-label={text('openingFile.documents')}>
                  {count(file.load.documents.length)}
                </td>
                {costs && (
                  <td className="amount" data-card="amount" data-label={text('journal.column.totalCost')}>
                    {money(file.load.totalCost!)}
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </details>
  )
}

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
