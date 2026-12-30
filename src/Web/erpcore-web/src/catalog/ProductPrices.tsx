import { useEffect, useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useShellKey } from '../components/shellKeys'
import { useWindowState } from '../components/windowContext'
import { DocumentDialog } from '../documents/DocumentDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { decimalPattern, normalizeDecimal } from '../metadata/fields'
import { ProblemError } from '../metadata/api'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { FaultText } from './priceSetting/PriceFaults'
import { priceText } from './priceText'
import { ProductPriceHistory } from './ProductPriceHistory'
import { readProductPrices, setPrice, type ProductPrices as Prices } from './prices'
import { useFormValidation } from '../components/formValidation'
import { useCompanyDate } from '../today'
import { useVatPayerToday } from '../sales/useVatPayerToday'

const PRICE = { name: 'unitPrice', type: 'number', label: { en: 'Price' }, precision: 4 } as const

/** The "Qiymətlər" part of the product card: the price in force today in each price list, and a new price from a date. */
export function ProductPrices({
  productId,
  openItem,
  onAdded,
}: {
  productId: string
  /** A price was added here: to which list, and from which date (yyyy-MM-dd). */
  onAdded?: (listId: string, validFrom: string) => void
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
}) {
  const intl = useIntl()
  const validation = useFormValidation()
  const titleId = useId()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const refusal = useRecordRefusal()
  const { visit } = useWindowState()
  const { user } = useAuth()
  const mayWrite = can(user, 'catalog.prices.post')
  // The price documents' screen needs this right; without it a number is only text.
  const openDocument =
    openItem && can(user, 'catalog.write') ? (id: string) => openItem('sales', 'sales.priceSetting', id) : undefined
  const payer = useVatPayerToday()
  const [data, setData] = useState<Prices | null>(null)
  const [loadError, setLoadError] = useState<{ cause: unknown } | null>(null)
  const [adding, setAdding] = useState(false)
  const [saveError, setSaveError] = useState<{ cause: unknown } | null>(null)
  const [busy, setBusy] = useState(false)
  const [attempt, setAttempt] = useState(0)

  const { today, error: calendarError, retry: readDateAgain } = useCompanyDate()
  // Prices are read for the company's date, so a date that could not be read is a failed load too.
  const failure = calendarError ? { cause: calendarError } : loadError

  useEffect(() => {
    if (!today) return
    const controller = new AbortController()
    readProductPrices(productId, today, controller.signal).then(
      (next) => {
        if (controller.signal.aborted) return
        setLoadError(null)
        setData(next)
      },
      (cause: unknown) => !controller.signal.aborted && setLoadError({ cause }),
    )
    return () => controller.abort()
    // `visit`: a price list or a price added in another window shows when this one is shown again.
  }, [productId, today, attempt, visit])

  const canAdd = mayWrite && Boolean(data?.lists.length)
  function add() {
    setSaveError(null)
    setAdding(true)
  }

  useShellKey((event) => {
    if (event.key !== 'Insert' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey || !canAdd) return false
    add()
    return true
  })

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const form = new FormData(event.currentTarget)
    const listId = String(form.get('priceList'))
    const validFrom = String(form.get('validFrom'))
    setBusy(true)
    setSaveError(null)
    try {
      await setPrice(
        listId,
        productId,
        normalizeDecimal(String(form.get('unitPrice'))),
        validFrom,
      )
      setAdding(false)
      setAttempt((previous) => previous + 1)
      onAdded?.(listId, validFrom)
    } catch (cause) {
      setSaveError({ cause })
    } finally {
      setBusy(false)
    }
  }

  const refusedPrice = saveError?.cause instanceof ProblemError ? saveError.cause.priceFaults?.[0] : undefined
  const columns: MessageKey[] = ['product.price.list', 'product.price.price', 'product.price.currency', 'product.price.from']

  return (
    <section className="product-prices" aria-labelledby={titleId}>
      <h3 id={titleId}>
        {t('product.prices')}
        {data && ` (${data.prices.length})`}
      </h3>
      <div className="product-prices-bar">
        {canAdd && (
          <button type="button" className="journal-button" aria-keyshortcuts="Insert" onClick={add}>
            {t('product.price.add')}
            <kbd aria-hidden="true">Ins</kbd>
          </button>
        )}
        <span className="muted">{t(payer === false ? 'product.price.note.noVat' : 'product.price.note')}</span>
      </div>
      {failure && (
        <p role="alert" className="error">
          {t('product.price.failed', { reason: refusal.text(failure.cause) })}{' '}
          <button
            type="button"
            onClick={() => {
              readDateAgain()
              setAttempt((previous) => previous + 1)
            }}
          >
            {t('record.reload')}
          </button>
        </p>
      )}
      {data && data.lists.length === 0 && <p className="muted">{t('product.price.noLists')}</p>}
      {data && data.lists.length > 0 && data.prices.length === 0 && <p className="muted">{t('product.price.none')}</p>}
      {data && data.prices.length > 0 && (
        <div className="journal">
          <table className="journal-table">
            <thead>
              <tr>
                {columns.map((column) => (
                  <th key={column} scope="col" className={column === 'product.price.price' ? 'amount' : undefined}>
                    {t(column)}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {data.prices.map((line) => (
                <tr key={line.list.id}>
                  <th scope="row">{line.list.name}</th>
                  <td className="amount">{priceText(line.unitPrice, format)}</td>
                  <td>{line.list.currency}</td>
                  <td>{formatDate(line.validFrom, format)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {data && <ProductPriceHistory key={attempt} productId={productId} lists={data.lists} onOpenDocument={openDocument} />}
      {adding && data && (
        <DocumentDialog title={t('product.price.add')} onClose={() => setAdding(false)}>
          <form className="price-form dialog-fields" {...validation.form((event) => void submit(event))}>
            {validation.alert}
            <label>
              {t('product.price.list')}
              <select name="priceList" autoFocus defaultValue={(data.lists.find((list) => list.isDefault) ?? data.lists[0]).id}>
                {data.lists.map((list) => (
                  <option key={list.id} value={list.id}>
                    {list.name} ({list.currency})
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t('product.price.price')}
              <input name="unitPrice" type="text" inputMode="decimal" required pattern={decimalPattern(PRICE)} title={t('record.decimal')} />
            </label>
            <label>
              {t('product.price.from')}
              <input name="validFrom" type="date" required defaultValue={today} />
            </label>
            {saveError && (
              <p role="alert" className="error">
                {refusedPrice ? (
                  <FaultText
                    fault={refusedPrice}
                    onOpenDocument={
                      openDocument &&
                      ((id) => {
                        setAdding(false)
                        openDocument(id)
                      })
                    }
                  />
                ) : (
                  refusal.text(saveError.cause)
                )}
              </p>
            )}
            <div className="modal-actions">
              <button type="submit" className="journal-button primary" disabled={busy}>
                {t('record.save')}
                <kbd aria-hidden="true">Enter</kbd>
              </button>
              <button type="button" className="journal-button" onClick={() => setAdding(false)}>
                {t('journal.confirm.cancel')}
                <kbd aria-hidden="true">Esc</kbd>
              </button>
            </div>
          </form>
        </DocumentDialog>
      )}
    </section>
  )
}
