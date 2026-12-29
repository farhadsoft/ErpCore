import type { ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { CompanyHead } from '../settings/useCompanyHead'

/* The parts every printed sheet is made of (ERPCO-773): the head, the lines with their end block, the signatures. */

/** Text as a CSS string: a document's number may hold any character. */
const cssString = (value: string) => `"${value.replace(/[^\p{L}\p{N} /.·№-]/gu, (sign) => `\\${sign.codePointAt(0)!.toString(16)} `)}"`

type SheetProps = {
  /** The sheet's own class, beside the common one. */
  className: string
  title: string
  /** The paper's number, or null for a document that has none. */
  number: string | null
  date: string
  /** The time of day, beside the date at the top and not in the footer. */
  time?: string
  company: CompanyHead
  children: ReactNode
}

/** An A4 sheet: the screen shows none of it, and print shows nothing else. Every page says which paper it is, and `n / m`. */
export function PrintSheet({ className, title, number, date, time, company, children }: SheetProps) {
  // The page's own rules are in the page only while the sheet is, so a report or a PDF prints as before.
  const page = `@page { size: A4; margin: 15mm 15mm 18mm; background: white; @bottom-right { content: ${cssString(`${number ?? `${title} · ${date}`} · `)} counter(page) " / " counter(pages); font: 8pt "Liberation Sans", Arial, sans-serif; vertical-align: top; padding-top: 4mm; } }`
  return createPortal(
    <div className={`print-sheet ${className}`}>
      <style>{page}</style>
      <PrintHead title={title} number={number} date={time ? `${date} ${time}` : date} company={company} />
      {children}
    </div>,
    window.document.body,
  )
}

/** The top of a sheet: what it is, and whose. */
export function PrintHead({ title, number, date, company }: Pick<SheetProps, 'title' | 'number' | 'date' | 'company'>) {
  const intl = useIntl()
  return (
    <header className="print-head">
      <div>
        <h1>{title}</h1>
        <p className="print-number">{number ? `№ ${number} · ${date}` : date}</p>
      </div>
      <div className="print-company">
        {company.name && <strong>{company.name}</strong>}
        {company.address && <p>{company.address}</p>}
        {company.phone && <p>{intl.formatMessage(message('print.phone'), { phone: company.phone })}</p>}
      </div>
    </header>
  )
}

export type PrintColumn = {
  label: string
  /** In millimetres of the sheet's 180; the one column without a width takes the rest. */
  width?: number
  amount?: boolean
  /** Left empty, to be written in by hand. */
  byHand?: boolean
}

/** How many last lines stay with what stands under them, so an end block is never alone on a page. */
const KEPT = 2

/** The lines of a sheet, their headings on every page; the last lines, the total and `end` are one block that does not break. */
export function PrintLines({ columns, rows, total, end }: { columns: PrintColumn[]; rows: ReactNode[][]; total: ReactNode; end?: ReactNode }) {
  const classOf = ({ amount, byHand }: PrintColumn) => [amount && 'amount', byHand && 'print-by-hand'].filter(Boolean).join(' ') || undefined
  const row = (cells: ReactNode[], index: number) => (
    <tr key={index}>
      {cells.map((cell, at) => (
        <td key={at} className={classOf(columns[at])}>
          {cell}
        </td>
      ))}
    </tr>
  )
  const kept = Math.max(0, rows.length - KEPT)
  return (
    <table className="print-lines">
      <colgroup>
        {columns.map(({ label, width }) => (
          <col key={label} style={width ? { width: `${width}mm` } : undefined} />
        ))}
      </colgroup>
      <thead>
        <tr>
          {columns.map((column) => (
            <th key={column.label} className={classOf(column)}>
              {column.label}
            </th>
          ))}
        </tr>
      </thead>
      {kept > 0 && <tbody>{rows.slice(0, kept).map(row)}</tbody>}
      <tbody className="print-end">
        {rows.slice(kept).map(row)}
        <tr className="print-total">
          <td colSpan={columns.length}>{total}</td>
        </tr>
        {end && (
          <tr>
            <td colSpan={columns.length} className="print-under">
              {end}
            </td>
          </tr>
        )}
      </tbody>
    </table>
  )
}

/** A line to sign on for each side, side by side. */
export function PrintSignatures({ labels }: { labels: MessageKey[] }) {
  const intl = useIntl()
  return (
    <div className="print-signatures">
      {labels.map((label) => (
        <div key={label}>
          <p>
            {intl.formatMessage(message(label))}:<span />
          </p>
          <small>{intl.formatMessage(message('print.signature'))}</small>
        </div>
      ))}
    </div>
  )
}

export function PrintedAt({ at }: { at: Date }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  return <p className="print-stamp">{intl.formatMessage(message('transit.print.printedAt'), { at: formatDateTime(at.toISOString(), format) })}</p>
}
