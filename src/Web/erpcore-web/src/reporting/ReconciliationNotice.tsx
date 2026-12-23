import { useIntl } from 'react-intl'
import { Banner } from '../components/states'
import { message } from '../i18n/locale'
import { StateIcon } from '../journal/StatusMark'
import type { Banner as Sentence, ReconciliationLine } from './api'

/** The reconciliation line above a report: agreement is quiet, an explained difference is calm, anything else is a warning. */
export function ReconciliationNotice({ line }: { line: ReconciliationLine }) {
  const intl = useIntl()
  const words = (sentence: Sentence) => intl.formatMessage(message(sentence.key), sentence.values)
  const body = (
    <>
      {line.heading && <strong>{words(line.heading)}</strong>}
      <span>{words(line.text)}</span>
    </>
  )

  if (line.tone === 'match') {
    return (
      <p role="status" className="ledger-match">
        <span className="state" data-state="posted">
          <StateIcon state="posted" />
          {words(line.text)}
        </span>
      </p>
    )
  }

  if (line.tone === 'calm') {
    return (
      <div role="status" className="note ledger-note">
        {body}
      </div>
    )
  }

  return <Banner>{body}</Banner>
}
