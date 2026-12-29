import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { GivenPassword } from './api'

/** The page's own rules are in the page only while the slip is. */
const PAGE = '@page { size: A4; margin: 15mm; background: white; }'

/** The sheet a worker is handed (ERPCO-782, decision 185): one slip at the top of A4, a line to cut at, nothing from the screen. */
export function SignInSlip({ given, company }: { given: GivenPassword; company: string }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  return createPortal(
    <div className="print-sheet signin-slip">
      <style>{PAGE}</style>
      {company && <strong>{company}</strong>}
      <h1>{text('members.slip.title')}</h1>
      <table>
        <tbody>
          <tr>
            <th>{text('members.password.worker')}</th>
            <td>{given.personName}</td>
          </tr>
          <tr>
            <th>{text('members.password.address')}</th>
            <td className="slip-address">{window.location.origin}</td>
          </tr>
          <tr>
            <th>{text('members.worker.userName')}</th>
            <td className="slip-secret">{given.signInName}</td>
          </tr>
          <tr>
            <th>{text('members.password.first')}</th>
            <td className="slip-secret">{given.firstPassword}</td>
          </tr>
        </tbody>
      </table>
      <ol>
        <li>{text('members.slip.step.open')}</li>
        <li>{text('members.slip.step.type')}</li>
        <li>{text('members.slip.step.own')}</li>
      </ol>
      <p className="slip-note">{text('members.slip.valid', { date: formatDate(given.validUntil, format) })}</p>
      <p className="slip-cut" aria-hidden="true">
        ✂ {'- '.repeat(60)}
      </p>
    </div>,
    window.document.body,
  )
}
