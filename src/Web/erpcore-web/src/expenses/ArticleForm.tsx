import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { LeaveDialog } from '../components/LeaveDialog'
import { ProblemText } from '../components/ProblemText'
import { useFormValidation } from '../components/formValidation'
import { DocumentDialog } from '../documents/DocumentDialog'
import { useFailureText } from '../documents/useFailureText'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { useUnsavedChanges } from '../unsaved'
import { listArticles, saveArticle, type Article } from './api'
import { articleName } from './expenseText'

/** Salaries are never recorded in a shop, so the choice is not offered for them. */
const SALARY = 'salary'

const draftOf = (article: Article | null) => ({
  name: article?.name ?? '',
  forShops: article?.forShops ?? false,
  active: article?.active ?? true,
})

type Draft = ReturnType<typeof draftOf>

/** A save replaces the whole article, so what this window did not change is taken as it is now, not as it was when the window opened. */
async function withCurrent(article: Article, draft: Draft): Promise<Draft> {
  const opened = draftOf(article)
  const current = draftOf((await listArticles()).find(({ id }) => id === article.id) ?? article)
  return {
    name: draft.name === opened.name ? current.name : draft.name,
    forShops: draft.forShops === opened.forShops ? current.forShops : draft.forShops,
    active: draft.active === opened.active ? current.active : draft.active,
  }
}

type Props = { article: Article | null; onSaved: () => void; onClose: () => void }

/** One expense article: its name, whether shops may use it, and whether it is still offered. */
export function ArticleForm({ article, onSaved, onClose }: Props) {
  const intl = useIntl()
  const validation = useFormValidation()
  const failure = useFailureText()
  const [draft, setDraft] = useState(() => draftOf(article))
  const [leaving, setLeaving] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<Said | null>(null)
  const changed = JSON.stringify(draft) !== JSON.stringify(draftOf(article))
  useUnsavedChanges(changed)
  const text = (id: MessageKey) => intl.formatMessage(message(id))
  const builtIn = article?.builtIn === true
  const close = () => (changed ? setLeaving(true) : onClose())

  async function save(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    setBusy(true)
    setError(null)
    try {
      const { name, ...rest } = article ? await withCurrent(article, draft) : draft
      await saveArticle(article?.id ?? null, builtIn ? rest : { ...rest, name: name.trim() })
      onSaved()
    } catch (cause) {
      setError(failure(cause))
      setBusy(false)
    }
  }

  return (
    <>
      <DocumentDialog title={text(article ? 'expense.articles.edit' : 'expense.articles.add')} onClose={close}>
        <form {...validation.form((event) => void save(event))}>
          {validation.alert}
          {error && (
            <p role="alert" className="error">
              <ProblemText said={error} />
            </p>
          )}
          <fieldset className="form-body dialog-fields" disabled={busy}>
            <label>
              {text('expense.articles.name')}
              <input
                type="text"
                autoComplete="off"
                autoFocus={!builtIn}
                required
                maxLength={100}
                readOnly={builtIn}
                value={article && builtIn ? articleName(intl, article.code, null) : draft.name}
                onChange={(event) => setDraft({ ...draft, name: event.target.value })}
              />
            </label>
            <p className="dialog-note">{text(builtIn ? 'expense.articles.builtInHint' : 'expense.articles.ownHint')}</p>
            {article?.code !== SALARY && (
              <label className="journal-toggle check">
                <input
                  type="checkbox"
                  checked={draft.forShops}
                  onChange={(event) => setDraft({ ...draft, forShops: event.target.checked })}
                />
                {text('expense.articles.forShops')}
              </label>
            )}
            {article && (
              <label className="journal-toggle check">
                <input
                  type="checkbox"
                  checked={draft.active}
                  onChange={(event) => setDraft({ ...draft, active: event.target.checked })}
                />
                {text('expense.articles.active')}
              </label>
            )}
          </fieldset>
          <div className="modal-actions">
            <button type="submit" className="journal-button primary" disabled={busy}>
              {text('form.action.save')}
              <kbd aria-hidden="true">Enter</kbd>
            </button>
            <button type="button" className="journal-button" onClick={close}>
              {text('journal.confirm.cancel')}
              <kbd aria-hidden="true">Esc</kbd>
            </button>
          </div>
        </form>
      </DocumentDialog>
      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
    </>
  )
}
