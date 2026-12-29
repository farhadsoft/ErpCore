import { useContext, useId } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ArticleHolders } from '../catalog/ArticleHolders'
import { getArticleSettings, saveArticleSettings, type ArticleSettings } from '../catalog/articles'
import { DocumentsContext } from '../components/documentWindows'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { SettingsForm } from './SettingsForm'
import { useSettingsForm } from './useSettingsForm'

/** Whether two products may carry one article (decision 188). Switching it on is refused while some do, and names them. */
export function ProductsTab() {
  const intl = useIntl()
  const hint = useId()
  const t = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(id), values)
  const mayChange = can(useAuth().user, 'catalog.settings.manage')
  const windows = useContext(DocumentsContext)
  // A refused switch goes back to what the server holds: it stays off.
  const form = useSettingsForm<ArticleSettings>({ load: getArticleSettings, persist: saveArticleSettings, reloadAfterFailure: true })
  const cause = form.saveFailure?.cause
  const doubles = cause instanceof ProblemError ? cause.doubleArticles : undefined
  const open = windows ? (id: string) => windows.open({ type: 'product', id }) : undefined

  return (
    <SettingsForm
      form={form}
      refused={() => (doubles ? t('settings.products.doubles', { count: doubles.total }) : null)}
      refusedDetail={
        doubles && (
          <>
            <ul className="article-doubles" aria-label={t('settings.products.doubles.list')} tabIndex={0}>
              {doubles.doubles.map((double) => (
                <li key={double.article}>
                  <b>{double.article}: </b>
                  <ArticleHolders products={double.products} total={double.total} onOpen={open} />
                </li>
              ))}
            </ul>
            {doubles.total > doubles.doubles.length && (
              <p className="muted">{t('settings.products.doubles.more', { count: doubles.total - doubles.doubles.length })}</p>
            )}
          </>
        )
      }
    >
      {(settings) => (
        <>
          <h3>{t('settings.products.title')}</h3>
          <label className="journal-toggle">
            <input
              type="checkbox"
              aria-describedby={hint}
              checked={settings.uniqueArticle}
              disabled={!mayChange}
              onChange={(event) => {
                const uniqueArticle = event.target.checked
                form.edit((now) => ({ ...now, uniqueArticle }))
              }}
            />
            {t('settings.products.uniqueArticle')}
          </label>
          <p id={hint} className="muted">
            {t('settings.products.hint')}
          </p>
        </>
      )}
    </SettingsForm>
  )
}
