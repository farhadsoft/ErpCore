import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'

/** "Series: L-2409" under a product's name, where the series is read and not chosen. */
export function SeriesText({ name }: { name: string }) {
  const intl = useIntl()
  return <strong className="series-text">{intl.formatMessage(message('series.value'), { series: name })}</strong>
}
