import { useEffect, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useFormValidation } from '../components/formValidation'
import { DocumentDialog } from '../documents/DocumentDialog'
import { message, type MessageKey } from '../i18n/locale'
import { listStockStates, saveStockState, type StockState } from '../inventory/api'
import { useInventoryFailure } from '../inventory/useInventoryFailure'
import { inlineRefusal } from '../i18n/useProblemTitle'

/**
 * The company's list of goods states (plan 58). Each change is saved at once by its dialog. The built-in "New" cannot be changed, and
 * a state is made inactive rather than deleted, because movements will point to it.
 */
export function StockStates() {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const reason = useInventoryFailure()
  const [states, setStates] = useState<StockState[] | null>(null)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)
  const [tick, setTick] = useState(0)
  // `null` is a new state.
  const [open, setOpen] = useState<{ state: StockState | null } | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    listStockStates(abort.signal).then(
      (loaded) => {
        if (abort.signal.aborted) return
        setFailure(null)
        setStates(loaded)
      },
      (cause: unknown) => {
        if (!abort.signal.aborted) setFailure({ cause })
      },
    )
    return () => abort.abort()
  }, [tick])

  // The company words nothing of "New", so the app says it in its own language.
  const nameOf = (state: StockState) => (state.isNew ? t('settings.inventory.states.new') : state.name)

  return (
    <section className="stock-states">
      <h3>{t('settings.inventory.states.title')}</h3>
      <p className="muted">{t('settings.inventory.states.hint')}</p>
      {failure && (
        <>
          <p role="alert" className="error">
            {intl.formatMessage(message('settings.inventory.states.loadError'), { reason: inlineRefusal(reason(failure.cause)) })}
          </p>
          <button type="button" className="journal-button" onClick={() => setTick((now) => now + 1)}>
            {t('journal.retry')}
          </button>
        </>
      )}
      {!failure && states === null && (
        <p role="status" className="muted">
          {t('settings.loading')}
        </p>
      )}
      {states !== null && (
        <>
          <div className="journal-toolbar list-toolbar">
            <button type="button" className="journal-button" onClick={() => setOpen({ state: null })}>
              {t('settings.inventory.states.add')}
            </button>
          </div>
          {states.length === 0 ? (
            <p className="muted">{t('settings.inventory.states.empty')}</p>
          ) : (
            <div className="records journal">
              <table className="journal-table stock-states-table" data-cards>
                <thead>
                  <tr>
                    <th>{t('journal.column.name')}</th>
                    <th>{t('settings.inventory.states.canBeSold')}</th>
                  </tr>
                </thead>
                <tbody>
                  {states.map((state) => (
                    <tr key={state.id} className={state.isActive ? undefined : 'inactive'}>
                      <td data-card="title">
                        {state.isNew ? (
                          <>
                            {nameOf(state)} <span className="tag">{t('settings.inventory.states.builtIn')}</span>
                          </>
                        ) : (
                          <button type="button" className="journal-number plain" onClick={() => setOpen({ state })}>
                            {state.name}
                          </button>
                        )}
                        {!state.isActive && <span className="tag">{t('journal.notActive')}</span>}
                      </td>
                      <td data-label={t('settings.inventory.states.canBeSold')}>{t(state.canBeSold ? 'journal.yes' : 'journal.no')}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {states.some((state) => !state.isNew) && <p className="muted">{t('settings.inventory.states.open')}</p>}
            </div>
          )}
        </>
      )}
      {open && (
        <StockStateDialog
          state={open.state}
          onClose={() => setOpen(null)}
          onSaved={() => {
            setOpen(null)
            setTick((now) => now + 1)
          }}
        />
      )}
    </section>
  )
}

function StockStateDialog({ state, onClose, onSaved }: { state: StockState | null; onClose: () => void; onSaved: () => void }) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const validation = useFormValidation()
  const reason = useInventoryFailure()
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const form = new FormData(event.currentTarget)
    setBusy(true)
    setFailure(null)
    try {
      await saveStockState(state?.id ?? null, {
        name: String(form.get('name')).trim(),
        canBeSold: form.get('canBeSold') === 'on',
        // A new state has no box for this: it starts active.
        isActive: state === null || form.get('inactive') !== 'on',
      })
      onSaved()
    } catch (cause) {
      setFailure({ cause })
      setBusy(false)
    }
  }

  return (
    <DocumentDialog title={t(state ? 'settings.inventory.states.dialog.edit' : 'settings.inventory.states.dialog.new')} onClose={onClose}>
      <form className="dialog-fields" {...validation.form((event) => void submit(event))}>
        {validation.alert}
        <label>
          {t('journal.column.name')}
          {/* The pattern is for a name of spaces only, which `required` lets through. */}
          <input
            name="name"
            type="text"
            required
            pattern=".*\S.*"
            title={t('validation.required')}
            maxLength={100}
            autoFocus
            autoComplete="off"
            defaultValue={state?.name}
          />
        </label>
        <label className="check">
          <input name="canBeSold" type="checkbox" defaultChecked={state?.canBeSold ?? true} />
          {t('settings.inventory.states.canBeSold')}
        </label>
        {state && (
          <label className="check">
            <input name="inactive" type="checkbox" defaultChecked={!state.isActive} />
            {t('journal.notActive')}
          </label>
        )}
        {failure && (
          <p role="alert" className="error">
            {intl.formatMessage(message('settings.inventory.states.error'), { reason: inlineRefusal(reason(failure.cause)) })}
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
