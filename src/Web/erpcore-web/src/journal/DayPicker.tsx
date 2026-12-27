import { useState } from 'react'
import { useIntl } from 'react-intl'
import { ChevronLeft, ChevronRight } from '../components/icons'
import { message } from '../i18n/locale'

/** The dates the server answers (`payments.date_invalid` outside them). */
const FIRST = '2000-01-01'
const LAST = '2100-12-31'

/** The day after or before a wire date; no time zone is involved. */
function shift(date: string, days: number): string {
  const [year, month, day] = date.split('-').map(Number)
  return new Date(Date.UTC(year, month - 1, day + days)).toISOString().slice(0, 10)
}

/** One date, a step to the days beside it and back to today. An empty answer is the company's today. */
export function DayPicker({ date, onChoose }: { date: string; onChoose: (date: string) => void }) {
  const intl = useIntl()
  // What is being typed into the date box while it is not yet a date the server answers: a year arrives digit by digit.
  const [typed, setTyped] = useState<string | null>(null)

  const go = (next: string) => {
    setTyped(null)
    onChoose(next)
  }

  const arrow = (days: -1 | 1) => {
    const label = intl.formatMessage(message(days < 0 ? 'dayTotal.previous' : 'dayTotal.next'))
    return (
      <button
        type="button"
        className="journal-button"
        aria-label={label}
        title={label}
        disabled={!date || date === (days < 0 ? FIRST : LAST)}
        onClick={() => go(shift(date, days))}
      >
        {days < 0 ? <ChevronLeft /> : <ChevronRight />}
      </button>
    )
  }

  return (
    <div className="day-date">
      {arrow(-1)}
      <input
        type="date"
        aria-label={intl.formatMessage(message('journal.column.date'))}
        min={FIRST}
        max={LAST}
        value={typed ?? date}
        onChange={(event) => {
          const next = event.target.value
          if (next >= FIRST && next <= LAST) go(next)
          else setTyped(next)
        }}
        onBlur={() => setTyped(null)}
      />
      {arrow(1)}
      <button type="button" className="journal-button" onClick={() => go('')}>
        {intl.formatMessage(message('dayTotal.today'))}
      </button>
    </div>
  )
}
