import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { LoadError } from '../components/states'
import { useShellKey } from '../components/shellKeys'
import { useWindowState } from '../components/windowContext'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { listArticles, type Article } from './api'
import { ArticleForm } from './ArticleForm'
import { articleName } from './expenseText'

/** What an expense can be for: the five every company has, and the company's own. An article is retired, never deleted. */
export function ExpenseArticles() {
  const intl = useIntl()
  const { visit } = useWindowState()
  const reason = useReason('journal.forbidden')
  const [articles, setArticles] = useState<Article[] | null>(null)
  const [loadError, setLoadError] = useState<unknown>(null)
  const [version, setVersion] = useState(0)
  const [open, setOpen] = useState<{ article: Article | null } | null>(null)
  const [saved, setSaved] = useState(false)
  const text = (id: MessageKey) => intl.formatMessage(message(id))

  useEffect(() => {
    const abort = new AbortController()
    listArticles(abort.signal).then(
      (list) => {
        if (abort.signal.aborted) return
        setArticles(list)
        setLoadError(null)
      },
      (cause: unknown) => !abort.signal.aborted && setLoadError(cause),
    )
    return () => abort.abort()
  }, [version, visit])

  const show = (article: Article | null) => {
    setSaved(false)
    setOpen({ article })
  }

  useShellKey((event) => {
    if (event.key !== 'Insert' || !articles) return false
    if (!event.repeat) show(null)
    return true
  })

  return (
    <section className="records journal" aria-busy={articles === null && loadError === null}>
      <div className="journal-heading">
        <h2>{text('nav.item.expenseArticles')}</h2>
      </div>
      {articles && (
        <div className="journal-toolbar">
          <button type="button" className="journal-button primary" aria-keyshortcuts="Insert" onClick={() => show(null)}>
            {text('expense.articles.add')}
            <kbd aria-hidden="true">Ins</kbd>
          </button>
        </div>
      )}
      {saved && <p role="status">{text('form.saved')}</p>}
      {loadError !== null && (
        <LoadError
          text={intl.formatMessage(message('journal.error'), { reason: reason(loadError) })}
          cause={loadError}
          onRetry={() => setVersion(version + 1)}
        />
      )}
      {articles === null && loadError === null && (
        <p className="muted" role="status">
          {text('sales.list.loading')}
        </p>
      )}
      {articles && (
        <>
          <table className="journal-table" data-cards>
            <thead>
              <tr>
                <th>{text('expense.articles.name')}</th>
                <th>{text('expense.articles.kind')}</th>
                <th>{text('expense.articles.forShops')}</th>
                <th>{text('expense.articles.active')}</th>
              </tr>
            </thead>
            <tbody>
              {articles.map((article) => (
                <tr key={article.id} className={article.active ? undefined : 'inactive'}>
                  <td data-card="title">
                    <button type="button" className="journal-number" onClick={() => show(article)}>
                      {articleName(intl, article.code, article.name)}
                    </button>
                  </td>
                  <td data-label={text('expense.articles.kind')}>
                    {text(article.builtIn ? 'expense.articles.builtIn' : 'expense.articles.own')}
                  </td>
                  <td data-label={text('expense.articles.forShops')}>
                    {text(article.forShops ? 'expense.articles.yes' : 'expense.articles.no')}
                  </td>
                  <td data-label={text('expense.articles.active')}>
                    {text(article.active ? 'expense.articles.yes' : 'expense.articles.retired')}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="muted">{text('expense.articles.hint')}</p>
        </>
      )}
      {open && (
        <ArticleForm
          article={open.article}
          onClose={() => setOpen(null)}
          onSaved={() => {
            setOpen(null)
            setSaved(true)
            setVersion((current) => current + 1)
          }}
        />
      )}
    </section>
  )
}
