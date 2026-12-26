import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { quantityText } from '../reporting/quantityText'
import { getOpenTransfers, isPositive, minus, type OpenTransfer } from './transit'
import { useCountRead, type CountRead } from './useCountRead'
import { useWarehouses } from './useWarehouses'

export type TransferCheck = CountRead<OpenTransfer[]>

/** The goods on the way to and from the counted warehouse (decision 57). */
export const useOpenTransfers = (warehouseId: string, productIds: string[], enabled: boolean): TransferCheck =>
  useCountRead(getOpenTransfers, warehouseId, productIds, enabled)

/** A counted product as its line on screen names it. */
type Counted = { id: string; name: string; unit: string | null }

/** The documents of the rows, each with its rows, in the order the server gave them. */
function byDocument(rows: OpenTransfer[]): [OpenTransfer, OpenTransfer[]][] {
  const found = new Map<string, OpenTransfer[]>()
  for (const row of rows) found.set(row.documentId, [...(found.get(row.documentId) ?? []), row])
  return [...found.values()].map((own) => [own[0], own])
}

const expected = (row: OpenTransfer) => minus(row.quantity, row.goingBack)

/** What is coming or going on a transfer, seen from the counted warehouse, and what to do about it. */
const SIDES: {
  direction: OpenTransfer['direction']
  quantity: (row: OpenTransfer) => string
  line: MessageKey
  advice: MessageKey
}[] = [
  { direction: 'to_warehouse', quantity: expected, line: 'count.transit.toYou', advice: 'count.transit.advice.receive' },
  { direction: 'to_warehouse', quantity: (row) => row.goingBack, line: 'count.transit.backFromYou', advice: 'count.transit.advice.goingBack' },
  { direction: 'from_warehouse', quantity: expected, line: 'count.transit.sentByYou', advice: 'count.transit.advice.sent' },
  { direction: 'from_warehouse', quantity: (row) => row.goingBack, line: 'count.transit.backToYou', advice: 'count.transit.advice.returned' },
]

/** The warning on the count form: the open transfers that hold a counted product. It refuses nothing. */
export function CountTransfersBox({ check, warehouseId, counted }: { check: TransferCheck; warehouseId: string; counted: Counted[] }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const warehouses = useWarehouses()
  const say = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const found = check.fresh !== undefined ? check.fresh : (check.last ?? undefined)

  if (!check.on) return null
  if (found === undefined) {
    return (
      <p className="muted" role="status">
        {say('count.transit.checking')}
      </p>
    )
  }
  if (found === null) {
    return (
      <div className="count-warn" role="status">
        <p>{say('count.transit.failed')}</p>
        <button type="button" className="journal-button" onClick={check.again}>
          {say('count.unposted.retry')}
        </button>
      </div>
    )
  }
  if (found.length === 0) return null

  const name = (id: string) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? say('sales.missing')
  const goods = (rows: OpenTransfer[], quantity: (row: OpenTransfer) => string) =>
    rows
      .filter((row) => isPositive(quantity(row)))
      .map((row) => {
        const product = counted.find((candidate) => candidate.id === row.productId)
        return `${product?.name || say('sales.missing')} — ${quantityText(intl, format, quantity(row), product?.unit ?? null)}`
      })
      .join(', ')
  const advice = SIDES.filter((side) => found.some((row) => row.direction === side.direction && isPositive(side.quantity(row))))

  return (
    <div className="count-warn" role="status">
      <p className="count-warn-title">{say('count.transit.title')}</p>
      {advice.map((side) => (
        <p key={side.advice}>{say(side.advice)}</p>
      ))}
      <ul>
        {byDocument(found).map(([document, rows]) => {
          const coming = document.direction === 'to_warehouse'
          return (
            <li key={document.documentId}>
              <span className="count-warn-document">
                <b>{document.number ?? say('sales.missing')}</b>
                <span>
                  {name(coming ? document.otherWarehouseId : warehouseId)} → {name(coming ? warehouseId : document.otherWarehouseId)}
                </span>
              </span>
              {SIDES.filter((side) => side.direction === document.direction).map((side) => {
                const list = goods(rows, side.quantity)
                return list ? (
                  <span className="count-warn-goods" key={side.line}>
                    <span>{say(side.line, { goods: list })}</span>
                  </span>
                ) : null
              })}
            </li>
          )
        })}
      </ul>
    </div>
  )
}
