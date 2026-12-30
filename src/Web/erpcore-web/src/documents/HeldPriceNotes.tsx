import { useIntl } from 'react-intl'
import { Banner, LockedNotice } from '../components/states'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import type { PriceListState } from './usePriceList'

/** What a member held to the price list is told about the prices of the document, with the one button that helps (GH #841). */
export function HeldPriceNotes({ prices, date }: { prices: PriceListState; date: string }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { failed, old, day, repriced, gaps } = prices.notes

  return (
    <>
      {failed && (
        <Banner className="held-prices">
          {intl.formatMessage(message('priceList.held.failed'))}
          <button type="button" className="journal-button" onClick={failed.retry}>
            {intl.formatMessage(message('journal.retry'))}
          </button>
        </Banner>
      )}
      {old && (
        <Banner className="held-prices">
          {intl.formatMessage(message('priceList.held.old'))}
          {old.update && (
            <button type="button" className="journal-button" onClick={old.update}>
              {intl.formatMessage(message('priceList.update'))}
            </button>
          )}
        </Banner>
      )}
      {day && (
        <Banner className="held-prices">
          <span>
            {day.moved && `${intl.formatMessage(message('priceList.held.dateMoved'), { date: formatDate(date, format) })} `}
            {intl.formatMessage(message('priceList.held.needsToday'))}
          </span>
          <button type="button" className="journal-button" onClick={day.toToday}>
            {intl.formatMessage(message('priceList.held.toToday'))}
          </button>
        </Banner>
      )}
      {repriced && <LockedNotice>{repriced}</LockedNotice>}
      {gaps.map((gap) => (
        <LockedNotice key={gap}>{gap}</LockedNotice>
      ))}
    </>
  )
}
