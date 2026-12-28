import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { useScreenLink } from './screenLinks'

/**
 * A failure in a dialog or a red line: the sentence, the next step where there is one, and on their own small line the code and
 * trace id to quote to support (GH #814).
 */
export function ProblemText({ said, onItem }: { said: Said; onItem?: (index: number) => void }) {
  const intl = useIntl()
  const screenLink = useScreenLink()
  const fix = said.screen ? screenLink(said.screen) : null
  return (
    <>
      {said.text}
      {said.items && (
        <ul>
          {said.items.map((item, index) => (
            <li key={index}>
              {onItem ? (
                <button type="button" className="link-button" onClick={() => onItem(index)}>
                  {item}
                </button>
              ) : (
                item
              )}
            </li>
          ))}
        </ul>
      )}
      {said.next && <span className="problem-next">{said.next}</span>}
      {fix && (
        <>
          {' '}
          <button type="button" className="link-button" onClick={fix}>
            {intl.formatMessage(message('problem.openCompanySettings'))}
          </button>
        </>
      )}
      {said.reference && (
        <span className="problem-reference">{intl.formatMessage(message('problem.reference'), { reference: said.reference })}</span>
      )}
    </>
  )
}
