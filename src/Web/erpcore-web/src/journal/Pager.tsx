import { useIntl } from 'react-intl'
import { ChevronLeft, ChevronRight } from '../components/icons'
import { message } from '../i18n/locale'

export type PagerProps = {
  /** The rows on screen, as "51–100"; the lists return no total, so none is shown. */
  range?: string
  hasPrev: boolean
  hasNext: boolean
  onPrev: () => void
  onNext: () => void
}

export function Pager({ range, hasPrev, hasNext, onPrev, onNext }: PagerProps) {
  const intl = useIntl()
  const previous = intl.formatMessage(message('records.pager.previous'))
  const next = intl.formatMessage(message('records.pager.next'))
  return (
    <div className="journal-pager">
      {range && <span>{range}</span>}
      <button type="button" className="journal-button" aria-label={previous} title={previous} disabled={!hasPrev} onClick={onPrev}>
        <ChevronLeft />
      </button>
      <button type="button" className="journal-button" aria-label={next} title={next} disabled={!hasNext} onClick={onNext}>
        <ChevronRight />
      </button>
    </div>
  )
}
