import { useState } from 'react'
import { useIntl } from 'react-intl'
import { usePhone } from '../components/usePhone'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import type { UnpostedSales } from './api'
import type { TransferCheck } from './CountTransfers'
import type { UnpostedCheck } from './useUnpostedCheck'

/** A counted product as its line on screen names it. */
type Counted = { id: string; name: string; unit: string | null }
type Kind = UnpostedSales['documents'][number]['kind']

type BoxProps = {
  check: UnpostedCheck
  counted: Counted[]
  /** Opens the document in its own window; left out for a member who may not read sales. */
  onOpen?: (kind: Kind, id: string) => void
}

/** How many documents show before the rest folds away. */
const SHOWN = 5
const SHOWN_PHONE = 3

function useSay() {
  const intl = useIntl()
  return (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
}

/** The warning on the count form (decision 148): which unposted documents hold a counted product. It refuses nothing. */
export function CountUnpostedBox({ check, counted, onOpen }: BoxProps) {
  const say = useSay()
  const intl = useIntl()
  const format = useDisplayFormat()
  const limit = usePhone() ? SHOWN_PHONE : SHOWN
  const [open, setOpen] = useState(false)
  const found = check.fresh !== undefined ? check.fresh : (check.last ?? undefined)
  const documents = found?.documents ?? []
  // A name that could not be read shows as missing; the next read asks for it again.
  const customers = useRecordSummaries('customer', documents.map((document) => document.customerId), check.read)

  if (!check.on) return null
  if (found === undefined) {
    return (
      <p className="muted" role="status">
        {say('count.unposted.checking')}
      </p>
    )
  }
  if (found === null) {
    return (
      <div className="count-warn" role="status">
        <p>{say('count.unposted.failed')}</p>
        <button type="button" className="journal-button" onClick={check.again}>
          {say('count.unposted.retry')}
        </button>
      </div>
    )
  }
  if (found.total === 0) return null

  const folded = documents.length > limit
  const shown = folded && !open ? documents.slice(0, limit) : documents
  const unlisted = found.total - documents.length
  return (
    <div className="count-warn" role="status">
      <p className="count-warn-title">{say('count.unposted.title')}</p>
      <p>{say('count.unposted.advice')}</p>
      {!onOpen && <p className="count-warn-ask">{say('count.unposted.noOpen')}</p>}
      <p className="count-warn-total">{say('count.unposted.total', { count: found.total })}</p>
      <ul>
        {shown.map((document) => {
          const kind = say(document.kind === 'credit_note' ? 'count.unposted.return' : 'count.unposted.invoice')
          const date = formatDate(document.issueDate, format)
          const customer = customers[document.customerId]?.name || say('sales.missing')
          const heading = `${kind} · ${date}`
          return (
            <li key={document.id}>
              <span className="count-warn-head">
                <span className="count-warn-document">
                  <b>{heading}</b>
                  <span>{customer}</span>
                </span>
                {onOpen && (
                  <button
                    type="button"
                    className="journal-button"
                    aria-label={say('count.unposted.open', { document: `${heading}, ${customer}` })}
                    onClick={() => onOpen(document.kind, document.id)}
                  >
                    {say('journal.action.open')}
                  </button>
                )}
              </span>
              {document.goods.map((row) => {
                const product = counted.find((candidate) => candidate.id === row.productId)
                return (
                  <span className="count-warn-goods" key={row.productId}>
                    <span>{product?.name || say('sales.missing')}</span>
                    <b>{quantityText(intl, format, row.quantity, product?.unit ?? null)}</b>
                  </span>
                )
              })}
            </li>
          )
        })}
      </ul>
      {unlisted > 0 && (open || !folded) && <p>{say('count.unposted.unlisted', { count: unlisted })}</p>}
      {folded && (
        <button type="button" className="journal-button count-warn-more" aria-expanded={open} onClick={() => setOpen(!open)}>
          {open ? say('count.unposted.less') : say('count.unposted.more', { count: documents.length - limit })}
        </button>
      )}
      <p>{say('count.unposted.recount')}</p>
    </div>
  )
}

/**
 * What the question before posting says of the same: how many invoices and which transfers, never the lists, and one
 * "post anyway?" for both.
 */
export function CountAsk({ unposted, transfers }: { unposted: UnpostedCheck; transfers: TransferCheck }) {
  const say = useSay()
  if (unposted.on && unposted.fresh === undefined) return <p className="muted">{say('count.unposted.checking')}</p>
  if (transfers.on && transfers.fresh === undefined) return <p className="muted">{say('count.transit.checking')}</p>

  const said: string[] = []
  if (unposted.on) {
    if (!unposted.fresh) said.push(say('count.unposted.notChecked'))
    else if (unposted.fresh.total > 0) said.push(say('count.unposted.sentence', { count: unposted.fresh.total }))
  }
  if (transfers.on) {
    if (!transfers.fresh) said.push(say('count.transit.notChecked'))
    else if (transfers.fresh.length > 0) {
      const numbers = new Set(transfers.fresh.map((row) => row.number ?? say('sales.missing')))
      said.push(say('count.transit.sentence', { list: [...numbers].join(', ') }))
    }
  }
  if (said.length === 0) return null
  return (
    <p role="alert" className="count-ask">
      {[...said, say('count.postAnyway')].join(' ')}
    </p>
  )
}
