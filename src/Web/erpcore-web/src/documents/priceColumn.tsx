/*
 * The price column of a product choice (ERPCO-808): what the customer pays for one, from one price list on one date, with VAT
 * where the company is a VAT payer. A page of products is read in one request; a seller's read never offers cost prices.
 */
import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import type { SelectionRow } from '../components/SelectionDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney, type DisplayFormat } from '../i18n/format'
import { message } from '../i18n/locale'
import { readPagePrices, type PagePrices } from '../sales/api'

/** Which price a product is chosen at. */
export type PriceAt = {
  /** The price list, '' while there is none: then there is no price to show. */
  listId: string
  on: string
}

export type RowPrice =
  | { state: 'loading' }
  | { state: 'failed' }
  | { state: 'none' }
  /** There is a price, but no price with VAT to show for it. */
  | { state: 'noVatPrice' }
  | { state: 'read'; amount: string; currency: string }

export type PriceColumn = ReturnType<typeof usePriceColumn>

/**
 * The prices of the products on screen. `showing` says the list or window is open: they are read afresh each time it opens.
 * Null when there is no column to draw.
 */
export function usePriceColumn(choice: PriceAt | undefined, rows: readonly Pick<SelectionRow, 'id'>[], showing: boolean) {
  const intl = useIntl()
  const listId = choice?.listId ?? ''
  const on = choice?.on ?? ''
  const wanted = showing && listId !== '' && on !== '' ? rows.map((row) => row.id).join(',') : ''
  const key = `${listId} ${on} ${wanted}`
  const [read, setRead] = useState<{ key: string; prices: PagePrices | null }>()
  // The heading keeps what the last answer said while the next page is on its way.
  const [vatPayer, setVatPayer] = useState(false)

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    const asked = `${listId} ${on} ${wanted}`
    readPagePrices(listId, on, wanted.split(','), abort.signal).then(
      (prices) => {
        if (abort.signal.aborted) return
        setVatPayer(prices.vatPayer)
        setRead({ key: asked, prices })
      },
      () => !abort.signal.aborted && setRead({ key: asked, prices: null }),
    )
    return () => {
      abort.abort()
      setRead(undefined)
    }
  }, [listId, on, wanted])

  if (listId === '' || on === '') return null

  return {
    heading: intl.formatMessage(message(vatPayer ? 'pickPrice.withVat' : 'pickPrice.price')),
    priceOf(row: Pick<SelectionRow, 'id'>): RowPrice {
      if (read?.key !== key) return { state: 'loading' }
      if (read.prices === null) return { state: 'failed' }
      const amount = read.prices.amounts.get(row.id)
      if (amount === undefined) return { state: 'none' }
      return amount === null ? { state: 'noVatPrice' } : { state: 'read', amount, currency: read.prices.currency }
    },
  }
}

/** A price keeps the decimals it was set with where they are more than the money format's two. */
function shownPrice(amount: string, currency: string, format: DisplayFormat): string {
  const long = (amount.split('.')[1]?.length ?? 0) > 2
  return formatMoney(amount, currency, long ? { ...format, money: { ...format.money, decimals: 'auto' } } : format)
}

/** The price of one row, or why there is none to show. */
export function PriceCell({ column, row }: { column: NonNullable<PriceColumn>; row: Pick<SelectionRow, 'id'> }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const price = column.priceOf(row)

  if (price.state === 'loading') {
    return <span className="stock-bar" role="img" aria-label={intl.formatMessage(message('pickPrice.loading'))} />
  }
  if (price.state === 'failed' || price.state === 'noVatPrice') return <span className="muted">—</span>
  if (price.state === 'none') return <span className="muted">{intl.formatMessage(message('pickPrice.none'))}</span>
  return <strong className="stock-figure">{shownPrice(price.amount, price.currency, format)}</strong>
}
