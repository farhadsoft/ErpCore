import { useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { formatDate } from '../../i18n/format'
import { message, type MessageKey } from '../../i18n/locale'
import type { PriceFault } from '../../metadata/api'
import { priceText } from '../priceText'
import type { PinnedFault } from './grid'

const FIX: Record<string, MessageKey> = {
  line: 'priceSetting.fault.fix',
  cell: 'priceSetting.fault.clearCell',
  document: 'priceSetting.fault.fixCard',
}

/**
 * What is wrong with one price and what to do (decision 174). `where` is the way to its row; on the product card there is none and
 * the product is named instead.
 */
export function FaultText({
  fault,
  where,
  onOpenDocument,
}: {
  fault: PriceFault
  where?: ReactNode
  /** Missing for a member who cannot open the price documents. */
  onOpenDocument?: (id: string) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const say = (key: MessageKey, values?: Record<string, ReactNode>) => intl.formatMessage(message(key), values)
  const list = fault.priceListName ?? ''
  const { documentId } = fault
  const number = fault.documentNumber ?? say('sales.missing')
  const start = where ?? (fault.productName ? say('fault.product', { product: fault.productName, code: fault.productCode }) : null)

  return (
    <>
      {start}
      {start && ' '}
      {fault.kind === 'already_set' && (
        <>
          {say('priceSetting.fault.set', {
            list,
            date: formatDate(fault.date ?? '', format),
            price: priceText(fault.setPrice ?? '', format),
            number:
              documentId && onOpenDocument ? (
                <button key="document" type="button" className="link-button" onClick={() => onOpenDocument(documentId)}>
                  {number}
                </button>
              ) : (
                number
              ),
          })}{' '}
          {say(FIX[fault.fix ?? ''] ?? 'priceSetting.fault.fixCard', { list })}
        </>
      )}
      {fault.kind === 'product_marked' && say('priceSetting.fault.marked')}
      {fault.kind === 'price_invalid' && say('priceSetting.fault.priceInvalid', { list })}
      {fault.kind === 'list_currency' && say('priceSetting.fault.listCurrency', { list })}
      {fault.kind === 'date_past' && say('priceSetting.fault.datePast', { date: formatDate(fault.date ?? '', format) })}
    </>
  )
}

/** Why a document was not posted: every fault at once, each leading to its row. */
export function PriceFaultList({
  faults,
  rowNumber,
  onGo,
  onOpenDocument,
}: {
  faults: PinnedFault[]
  rowNumber: (key: string) => number
  onGo: (fault: PinnedFault) => void
  onOpenDocument: (id: string) => void
}) {
  const intl = useIntl()
  // The fault last gone to stays marked, so the next one is found.
  const [current, setCurrent] = useState<PinnedFault['id']>()
  if (faults.length === 0) return null
  return (
    <div role="alert" className="error refusal-list price-faults">
      <p>
        <strong>{intl.formatMessage(message('priceSetting.post.faults'), { count: faults.length })}</strong>
      </p>
      <ul>
        {faults.map((fault) => (
          <li key={fault.id} aria-current={fault.id === current || undefined}>
            <FaultText
              fault={fault}
              where={
                fault.key && (
                  <button
                    type="button"
                    className="fault-where"
                    onClick={() => {
                      setCurrent(fault.id)
                      onGo(fault)
                    }}
                  >
                    {intl.formatMessage(message('fault.where'), {
                      n: rowNumber(fault.key),
                      product: fault.productName,
                      code: fault.productCode,
                    })}
                  </button>
                )
              }
              onOpenDocument={onOpenDocument}
            />
          </li>
        ))}
      </ul>
    </div>
  )
}
