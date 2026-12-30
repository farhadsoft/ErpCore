import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { TillDay } from './api'
import { LINES } from './dayFigures'
import { opposite as minus } from './TillAfter'

const isZero = (amount: string) => /^-?[0.]+$/.test(amount)

/**
 * Today in a till, line by line: what it started with, what moved it and what is in it now. `short` leaves out the lines that are
 * zero, all but the start and now; `lead` puts what is in the till now above the lines as well.
 */
type Props = { day: TillDay; heading: string; short?: boolean; lead?: boolean }

export function DayLines({ day, heading, short = false, lead = false }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  return (
    <>
      <h3>{heading}</h3>
      {lead && (
        <p className="day-till-lead">
          <MoneyText amount={day.now} currency={day.currency} />
        </p>
      )}
      <dl className="till-lines">
        {LINES.filter(({ figure }) => !short || figure === 'start' || !isZero(day[figure])).map(({ figure, label: name, out }) => (
          <div key={figure}>
            <dt>{label(name)}</dt>
            <dd>
              <MoneyText amount={out ? minus(day[figure]) : day[figure]} currency={day.currency} />
            </dd>
          </div>
        ))}
        <div className="till-lines-now">
          <dt>{label('till.day.now')}</dt>
          <dd>
            <MoneyText amount={day.now} currency={day.currency} />
          </dd>
        </div>
      </dl>
      {day.waiting.count > 0 && (
        <p className="muted">
          {intl.formatMessage(message('till.waiting'), {
            n: day.waiting.count,
            amount: formatMoney(day.waiting.amount, day.currency, format),
          })}
        </p>
      )}
    </>
  )
}
