import { Children, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { usePhone } from '../components/usePhone'
import { message } from '../i18n/locale'

/**
 * The standing paragraphs above a document's fields. A phone folds them into one line, closed each time the form is opened
 * (ERPCO-810); a refusal, a warning or a note under one field does not belong in here.
 */
export function FillingNotes({ children }: { children: ReactNode }) {
  const intl = useIntl()
  const phone = usePhone()
  // What a form leaves out (`false`) is not counted.
  const notes = Children.toArray(children)
  if (!phone || notes.length === 0) return <>{notes}</>
  return (
    <details className="filling-notes">
      <summary>{intl.formatMessage(message('form.howTo'), { n: notes.length })}</summary>
      {notes}
    </details>
  )
}
