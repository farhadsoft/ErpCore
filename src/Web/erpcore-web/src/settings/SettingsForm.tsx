import { useRef, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { isSaveKey, useShellKey } from '../components/shellKeys'
import { message } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import type { SettingsFormState } from './useSettingsForm'
import { useFormValidation } from '../components/formValidation'

/** What every settings tab shares: loading and failures, the no-permission states, Save (Ctrl+S), Discard and the unsaved note. */
export function SettingsForm<T>({
  form,
  refused,
  refusedDetail,
  children,
}: {
  form: SettingsFormState<T>
  /** The tab's own words for a refused save it knows, by the draft that was sent; null leaves the sentence of the refusal's code. */
  refused?: (cause: unknown, sent: T) => string | null
  /** What a refused save names, shown directly under that sentence. */
  refusedDetail?: ReactNode
  children: (draft: T) => ReactNode
}) {
  const intl = useIntl()
  const reasonOf = useReason()
  const validation = useFormValidation()
  const t = (id: Parameters<typeof message>[0], values?: Record<string, string>) =>
    intl.formatMessage(message(id), values)
  const formElement = useRef<HTMLFormElement>(null)

  useShellKey((event) => {
    if (!isSaveKey(event) || form.draft === undefined) return false
    // Through the form, as the button goes, so the browser checks the required boxes first.
    if (!event.repeat) formElement.current?.requestSubmit()
    return true
  })

  if (form.draft === undefined) {
    if (form.loadFailure === null) {
      return (
        <p role="status" className="muted">
          {t('settings.loading')}
        </p>
      )
    }

    const { cause } = form.loadFailure
    if (cause instanceof ForbiddenError) {
      return (
        <p role="alert" className="error">
          {t('settings.forbidden.view')}
        </p>
      )
    }

    return (
      <>
        <p role="alert" className="error">
          {t('settings.loadError', { reason: reasonOf(cause) })}
        </p>
        <button type="button" className="journal-button" onClick={form.retry}>
          {t('journal.retry')}
        </button>
      </>
    )
  }

  return (
    <form
      ref={formElement}
      {...validation.form((event) => {
        event.preventDefault()
        form.save()
      })}
    >
      {validation.alert}
      <div className="journal-toolbar list-toolbar">
        <button
          type="submit"
          className="journal-button primary"
          disabled={!form.dirty || form.saving || form.denied}
          aria-keyshortcuts="Control+S"
        >
          {t('settings.save')}
          <kbd aria-hidden="true">Ctrl+S</kbd>
        </button>
        <button type="button" className="journal-button" disabled={!form.dirty || form.saving} onClick={form.discard}>
          {t('settings.discard')}
        </button>
        <span role="status" className={form.dirty ? 'settings-unsaved' : 'muted'}>
          {form.dirty ? t('settings.unsaved') : form.justSaved ? t('settings.saved') : ''}
        </span>
      </div>
      {form.denied && (
        <p role="alert" className="error">
          {t('settings.forbidden')}
        </p>
      )}
      {form.saveFailure && (
        <p role="alert" className="error">
          {refused?.(form.saveFailure.cause, form.saveFailure.sent) ?? t('settings.saveError', { reason: reasonOf(form.saveFailure.cause) })}
        </p>
      )}
      {form.saveFailure && refusedDetail}
      <fieldset className="settings-fields" disabled={form.denied || form.saving}>
        {children(form.draft)}
      </fieldset>
    </form>
  )
}
