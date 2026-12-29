import type { ReactNode, RefObject } from 'react'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'

/**
 * The first row of the pinned bar on a phone (ERPCO-810): what the document comes to, and how many lines it has. With `form`
 * a tap goes to the totals under the lines, or to the last line where a form has no totals.
 */
export function BarSum({
  label,
  amount,
  lines,
  form,
}: {
  label?: string
  amount?: ReactNode
  lines: number
  form?: RefObject<HTMLElement | null>
}) {
  const intl = useIntl()
  const count = intl.formatMessage(message('form.bar.lines'), { n: lines })
  const words = amount === undefined ? <span>{count}</span> : (
    <>
      <span>
        {label} <b>{amount}</b>
      </span>{' '}
      <span>{count}</span>
    </>
  )
  if (!form) return <div className="bar-sum">{words}</div>
  const toTotals = () => {
    const target = form.current?.querySelector('.document-totals') ?? form.current?.querySelector('.document-lines')
    target?.scrollIntoView?.({ block: 'end' })
  }
  // In a box of its own, so it is not one of the bar's buttons.
  return (
    <div className="bar-sum">
      <button type="button" onClick={toTotals}>
        {words}
      </button>
    </div>
  )
}
