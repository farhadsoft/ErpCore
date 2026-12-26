import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useFormValidation } from '../components/formValidation'
import { DocumentDialog } from '../documents/DocumentDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useProblemTitle } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { ActionKeys, answerLost } from '../sales/actionKeys'
import { FROM_THE_BEGINNING, recordVatStatus, type VatStatus } from './vatApi'

/** What the change means for documents, in the words of the date and the direction chosen. */
function warnings(payer: boolean, date: string | null, today: string): MessageKey[] {
  // From the company's first day nothing is before it, so only the posted documents are worth a word.
  if (date === null) return ['settings.vat.status.warn.posted']
  const said: MessageKey[] = ['settings.vat.status.warn.posted', 'settings.vat.status.warn.drafts']
  if (payer) said.push('settings.vat.status.warn.price', 'settings.vat.status.warn.creditNotes')
  if (date < today) said.push(payer ? 'settings.vat.status.warn.pastPayer' : 'settings.vat.status.warn.pastNotPayer')
  if (date > today) said.push('settings.vat.status.warn.future')
  return said
}

/** Records a new status: it is never edited or deleted afterwards, so a wrong one is corrected by another record. */
export function VatStatusDialog({
  status,
  aznCompany,
  onClose,
  onRecorded,
  onUnknown,
}: {
  status: VatStatus
  /** The "18% more" sentence is Azerbaijan's rate, so it is said to its companies only. */
  aznCompany: boolean
  onClose: () => void
  onRecorded: () => void
  /** No answer came: what the page behind shows may be stale. */
  onUnknown: () => void
}) {
  const intl = useIntl()
  const t = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const format = useDisplayFormat()
  const problemTitle = useProblemTitle()
  const validation = useFormValidation()
  const [keys] = useState(() => new ActionKeys())
  // The opposite of today's status, taken once: a reload behind the dialog must not change what is chosen.
  const [payer, setPayer] = useState(!status.isVatPayer)
  const [date, setDate] = useState(status.today)
  const [fromStart, setFromStart] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<string | null>(null)
  const [today] = useState(status.today)

  async function save(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    const input = { effectiveFrom: fromStart ? FROM_THE_BEGINNING : date, isVatPayer: payer }
    setBusy(true)
    setFailure(null)
    try {
      await keys.run(`${input.effectiveFrom}:${String(input.isVatPayer)}`, (key) => recordVatStatus(input, key))
      onRecorded()
    } catch (cause) {
      setBusy(false)
      if (answerLost(cause)) {
        setFailure(`${t('lost.unknown')} ${t('settings.vat.status.lost')}`)
        onUnknown()
      } else {
        setFailure(cause instanceof ProblemError ? problemTitle(cause) : cause instanceof Error ? cause.message : String(cause))
      }
    }
  }

  return (
    <DocumentDialog title={t('settings.vat.status.dialog')} onClose={onClose} className="vat-status-dialog">
      <form {...validation.form((event) => void save(event))}>
        {validation.alert}
        <div role="radiogroup" aria-label={t('settings.vat.status.title')} className="vat-status-choice">
          {[true, false].map((choice) => (
            <label key={String(choice)} className="journal-toggle">
              <input type="radio" name="vat-payer" checked={payer === choice} onChange={() => setPayer(choice)} />
              {t(choice ? 'settings.vat.status.payer' : 'settings.vat.status.notPayer')}
            </label>
          ))}
        </div>
        <label className="vat-status-date">
          <span className="vat-status-required">{t('settings.vat.status.date')}</span>
          <input
            type="date"
            required={!fromStart}
            disabled={fromStart}
            min={FROM_THE_BEGINNING}
            value={date}
            onChange={(event) => setDate(event.target.value)}
          />
        </label>
        <label className="journal-toggle">
          <input type="checkbox" checked={fromStart} onChange={(event) => setFromStart(event.target.checked)} />
          {t('settings.vat.status.fromStart')}
        </label>
        {(fromStart || date !== '') && (
          <ul className="state-banner vat-status-warnings">
            {warnings(payer, fromStart ? null : date, today)
              .filter((id) => aznCompany || id !== 'settings.vat.status.warn.price')
              .map((id) => (
                <li key={id}>{t(id, { date: formatDate(date || today, format) })}</li>
              ))}
          </ul>
        )}
        <p className="muted">{t('settings.vat.status.correct')}</p>
        {failure !== null && (
          <p role="alert" className="error">
            {failure}
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button primary" disabled={busy}>
            {t('record.save')}
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {t('form.close')}
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
