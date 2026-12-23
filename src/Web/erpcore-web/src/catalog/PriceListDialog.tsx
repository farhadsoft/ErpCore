import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useFormValidation } from '../components/formValidation'
import { DocumentDialog } from '../documents/DocumentDialog'
import { message, type MessageKey } from '../i18n/locale'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { createPriceList } from './prices'

/**
 * A new price list: its name and whether it is the default one. The first list of a company is its default; `onSaved` runs once the
 * server has taken it, and a refusal stays here with the typed values.
 */
export function PriceListDialog({
  first,
  hasDefault,
  onClose,
  onSaved,
}: {
  first: boolean
  hasDefault: boolean
  onClose: () => void
  onSaved: () => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const validation = useFormValidation()
  const refusal = useRecordRefusal()
  const [busy, setBusy] = useState(false)
  const [saveError, setSaveError] = useState<{ cause: unknown } | null>(null)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const form = new FormData(event.currentTarget)
    setBusy(true)
    setSaveError(null)
    try {
      // A locked box is left out of the form's data, so the first list is told apart here.
      await createPriceList(String(form.get('name')).trim(), first || form.get('isDefault') === 'on')
      onSaved()
    } catch (cause) {
      setSaveError({ cause })
      setBusy(false)
    }
  }

  return (
    <DocumentDialog title={t('priceList.new')} onClose={onClose}>
      <form className="dialog-fields" {...validation.form((event) => void submit(event))}>
        {validation.alert}
        <label>
          {t('journal.column.name')}
          <input name="name" type="text" required maxLength={100} autoFocus autoComplete="off" />
        </label>
        <label className="check">
          <input name="isDefault" type="checkbox" defaultChecked={first} disabled={first} />
          {t('priceList.form.default')}
        </label>
        {hasDefault && <p className="muted">{t('priceList.form.defaultNote')}</p>}
        {saveError && (
          <p role="alert" className="error">
            {refusal.text(saveError.cause)}
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button primary" disabled={busy}>
            {t('record.save')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {t('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
