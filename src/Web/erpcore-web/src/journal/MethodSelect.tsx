import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { Payment } from './api'
import { PAYMENT_METHODS } from './paymentText'

/** The method filter of a money list: one of the methods the list can hold, or all of them. */
export function MethodSelect<T extends Payment['method']>({
  value,
  methods,
  onChange,
}: {
  value: T | ''
  methods: ReadonlyArray<T>
  onChange: (value: T | '') => void
}) {
  const intl = useIntl()
  return (
    <label>
      {intl.formatMessage(message('journal.column.method'))}
      <select value={value} onChange={(event) => onChange(event.target.value as T | '')}>
        <option value="">{intl.formatMessage(message('journal.filter.methodAll'))}</option>
        {methods.map((method) => (
          <option key={method} value={method}>
            {intl.formatMessage(message(PAYMENT_METHODS[method]))}
          </option>
        ))}
      </select>
    </label>
  )
}
