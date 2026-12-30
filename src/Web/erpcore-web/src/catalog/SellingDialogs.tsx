import { useIntl } from 'react-intl'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney, formatUnitCost } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inlineRefusal } from '../i18n/useProblemTitle'
import { useInventoryFailure } from '../inventory/useInventoryFailure'
import { multiplyAndRound } from '../journal/decimal'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { quantityText } from '../reporting/quantityText'
import { answerLost } from '../sales/actionKeys'
import { priceMoney } from './priceText'
import type { SellingLeft, SellingPlan } from './sellingStart'

/** Asked before anything is saved: the stock goes into the books at once. */
export function SellingQuestion({
  product,
  unit,
  currency,
  plan,
  onYes,
  onNo,
}: {
  product: string
  unit: string | null
  currency: string
  plan: SellingPlan
  onYes: () => void
  onNo: () => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const format = useDisplayFormat()
  const { price, stock } = plan
  if (!stock) return null
  const cost = multiplyAndRound(stock.quantity, stock.unitCost, 2)
  return (
    <ConfirmDialog
      title={t('sell.confirm.title')}
      details={[
        [t('sell.confirm.product'), product],
        [t('sell.price'), price && priceMoney(price.amount, price.list.currency, format)],
        [t('form.field.warehouse'), stock.warehouse.name],
        [t('sell.confirm.stock'), `${quantityText(intl, format, stock.quantity, unit)} × ${formatUnitCost(stock.unitCost, format)}`],
      ]}
      totals={[[t('sell.confirm.cost'), cost && formatMoney(cost, currency, format)]]}
      message={t('sell.confirm.message')}
      confirmLabel={t('journal.confirm.yes')}
      cancelLabel={t('journal.confirm.no')}
      onConfirm={onYes}
      onCancel={onNo}
    />
  )
}

/** The product is saved and something after it is not: what is saved, what is missing and why, and where to enter it. */
export function SellingMissing({
  product,
  unit,
  left,
  busy,
  onAgain,
  onOpenStock,
}: {
  product: string
  unit: string | null
  left: SellingLeft
  busy: boolean
  onAgain: () => void
  onOpenStock?: () => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const refusal = useRecordRefusal()
  const inventory = useInventoryFailure()
  const { price, stock } = left.plan
  const lost = answerLost(left.cause)
  const values = {
    price: price ? priceMoney(price.amount, price.list.currency, format) : '',
    stock: stock ? quantityText(intl, format, stock.quantity, unit) : '',
    warehouse: stock?.warehouse.name ?? '',
  }
  const reason = left.at === 'price' ? refusal.text(left.cause) : inlineRefusal(inventory(left.cause))
  return (
    <div role="alert" className="error sell-missing">
      <p>
        <strong>{t(left.priceSaved ? 'sell.left.savedBoth' : 'sell.left.saved', { product })}</strong>
      </p>
      <ul>
        {price && <li>{t(lost ? 'sell.left.price.unknown' : 'sell.left.price', { ...values, reason })}</li>}
        {stock && left.at === 'stock' && <li>{t(lost ? 'sell.left.stock.unknown' : 'sell.left.stock', { ...values, reason })}</li>}
        {stock && left.at === 'price' && <li>{t('sell.left.stock.waits', values)}</li>}
      </ul>
      <p>
        {t('sell.left.again')} {price && t('sell.left.where.price')} {stock && t('sell.left.where.stock')}
      </p>
      <div className="sell-missing-actions">
        <button type="button" className="journal-button" disabled={busy} onClick={onAgain}>
          {t('sell.left.button')}
        </button>
        {stock && onOpenStock && (
          <button type="button" className="journal-button" onClick={onOpenStock}>
            {t('nav.item.openingStock')}
          </button>
        )}
      </div>
    </div>
  )
}
