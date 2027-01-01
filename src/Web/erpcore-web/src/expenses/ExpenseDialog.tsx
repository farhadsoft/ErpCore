import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { usePhone } from '../components/usePhone'
import { ProblemText } from '../components/ProblemText'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentDialog } from '../documents/DocumentDialog'
import { showTyped } from '../documents/draft'
import { TillField, useTill } from '../documents/TillField'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { amountWire } from '../components/amountMark'
import type { ActionKeys } from '../sales/actionKeys'
import { useCompanyToday, useOwnDayOnly } from '../today'
import {
  createExpense,
  createShopExpense,
  listArticles,
  listExpenses,
  listShopArticles,
  listShopExpenses,
  type ArticleChoice,
  type Expense,
  type ExpenseMethod,
} from './api'
import { articleName, PAID_FROM } from './expenseText'
import { LastExpenses } from './LastExpenses'
import { missingMoney } from '../documents/missingMoney'

const AMOUNT = /^\d+(\.\d+)?$/
/** The articles changed since the window was opened. */
const ARTICLE_REFUSALS = ['payments.article_retired', 'payments.category_invalid']

/** The articles an expense may be recorded on now. */
const readArticles = async (atShop: boolean, signal?: AbortSignal): Promise<ArticleChoice[]> =>
  atShop ? listShopArticles(signal) : (await listArticles(signal)).filter((article) => article.active)

/** How many expenses are shown after a lost answer: the newest of its date, so the lost one comes first if it was recorded. */
const LAST = 3

/** No answer came: what the window says, and the newest expenses once they are read. */
type Lost = { said: Said; date: string | null; rows: readonly Expense[] | null }

type Props = {
  /** The member's own shop spends: cash, today, on the articles opened for the shops. */
  atShop?: boolean
  /** The shop the list is filtered by: the window starts there. */
  warehouseId?: string
  /** The company's currency, once the list has said it. */
  currency?: string
  /** The list's keys: an expense repeated after a lost answer must reuse its key, also after the window was closed. */
  keys: ActionKeys
  /** The list may have changed: after a save, after a lost answer, and when the window closes after either. */
  onChanged: () => void
  onClose: () => void
}

/** Records one expense, shows what was recorded, and offers the next one. */
export function ExpenseDialog({ atShop = false, warehouseId, currency, keys, onChanged, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const phone = usePhone()
  const reason = useFailureText()
  const lostAnswer = useLostAnswer()
  const ids = useId()
  // Null until they are read: an empty list and an unread one say different things.
  const [articles, setArticles] = useState<readonly ArticleChoice[] | null>(null)
  const [category, setCategory] = useState('')
  const [method, setMethod] = useState<ExpenseMethod>('cash')
  const till = useTill(warehouseId, method)
  const [amount, setAmount] = useState('')
  const [date, setDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setDate((typed) => typed || today), !atShop))
  const [comment, setComment] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [lost, setLost] = useState<Lost | null>(null)
  const changed = useRef(false)
  const [busy, setBusy] = useState(false)
  const [recorded, setRecorded] = useState<Expense | null>(null)

  const label = (key: MessageKey) => intl.formatMessage(message(key))
  /** No article is open to the shops: the member cannot choose one, an administrator has to open it. */
  const noShopArticle = atShop && articles?.length === 0

  function offer(next: readonly ArticleChoice[]) {
    setArticles(next)
    // An article that is gone is not sent again unseen.
    setCategory((chosen) => (next.some((article) => article.code === chosen) ? chosen : ''))
  }

  useEffect(() => {
    const abort = new AbortController()
    readArticles(atShop, abort.signal).then(
      (next) => !abort.signal.aborted && offer(next),
      (cause: unknown) => !abort.signal.aborted && setError(reason(cause)),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [atShop])

  const wire = amountWire(amount)

  function change() {
    changed.current = true
    onChanged()
  }

  /** The entry of a new expense is made a moment after it: the list is read once more when the window goes. */
  function close() {
    if (changed.current) onChanged()
    onClose()
  }

  /** The expense may be recorded: says so, and shows the newest ones of its date, whatever the list behind is filtered by. */
  async function showLast(cause: unknown, unread: Said) {
    const day = atShop ? null : date
    setLost({ said: unread, date: day, rows: null })
    change()
    const read = new AbortController().signal
    const list = await (day
      ? listExpenses({ from: day, to: day }, { warehouseId: '', category: '', method: '' }, read)
      : listShopExpenses(read)
    ).catch(() => null)
    if (list) setLost({ said: lostAnswer(cause, 'lost.checkLast') ?? unread, date: day, rows: list.rows.slice(0, LAST) })
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not record it again.
    if (busy || noShopArticle) return
    till.clearRefusal()
    const lacking = !wire || (!atShop && !date)
    const missing: MessageKey | null = !category
      ? 'expense.incomplete.article'
      : lacking
        ? missingMoney(event.currentTarget as HTMLFormElement, !wire, !atShop && !date)
        : null
    if (missing) {
      setError({ text: label(missing) })
      return
    }
    const input = {
      category,
      amount: wire,
      ...(till.warehouseId && { warehouseId: till.warehouseId }),
      ...(comment.trim() && { comment: comment.trim() }),
    }
    setError(null)
    setLost(null)
    setBusy(true)
    try {
      const saved = atShop
        ? await keys.run(`shop-expense:${JSON.stringify(input)}`, (key) => createShopExpense(input, key))
        : await keys.run(`expense:${JSON.stringify({ ...input, date, method })}`, (key) =>
            createExpense({ ...input, date, method }, key),
          )
      setRecorded(saved)
      change()
    } catch (cause) {
      const unknown = lostAnswer(cause, 'lost.checkList')
      if (unknown) {
        await showLast(cause, unknown)
      } else if (!(await till.refused(cause))) {
        let said = reason(cause)
        const retired = cause instanceof ProblemError && cause.code === 'payments.article_retired'
        const chosen = retired ? articles?.find((article) => article.code === category) : undefined
        if (chosen) {
          const article = articleName(intl, chosen.code, chosen.name)
          said = { ...said, text: intl.formatMessage(message('moneyRefusal.article'), { article }) }
        }
        setError(inSentence(said, (text) => intl.formatMessage(message('expense.failed'), { reason: text })))
      }
      // If the articles cannot be read again, the ones on screen stay.
      if (cause instanceof ProblemError && ARTICLE_REFUSALS.includes(cause.code ?? '')) {
        await readArticles(atShop).then(offer, () => undefined)
      }
    } finally {
      setBusy(false)
    }
  }

  /** The next expense: the shop, the date and where the money comes from stay. */
  function another() {
    setRecorded(null)
    setCategory('')
    setAmount('')
    setComment('')
  }

  if (recorded) {
    const facts = [
      articleName(intl, recorded.category, recorded.categoryName),
      label(PAID_FROM[recorded.method]),
      recorded.warehouseName,
      formatDate(recorded.date, format),
    ]
    return (
      <DocumentDialog title={label('expense.title')} onClose={close}>
        <div className="expense-recorded">
          <p role="status">
            <span aria-hidden="true">✓ </span>
            {label('expense.recorded')}
          </p>
          <strong>
            <MoneyText amount={recorded.amount} currency={recorded.currency} />
          </strong>
          <p className="muted">{[recorded.number, ...facts].filter(Boolean).join(' · ')}</p>
        </div>
        <div className="modal-actions">
          <button type="button" className="journal-button primary" autoFocus onClick={another}>
            {label('expense.another')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={close}>
            {label('expense.close')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </DocumentDialog>
    )
  }

  return (
    <DocumentDialog title={label('expense.title')} onClose={close}>
      <form noValidate onSubmit={(event) => void save(event)}>
        <fieldset className="expense-articles">
          <legend>{label('expense.question')}</legend>
          {noShopArticle && (
            <p role="alert" className="error">
              {label('expense.atShop.noArticles')}
            </p>
          )}
          {articles?.map((article, index) => (
            // A pick by mouse goes on to the amount; arrows and Space stay among the articles. Not on a phone: its keyboard.
            <label
              key={article.code}
              onClick={(event) => {
                if (phone || event.detail === 0) return
                const amountBox = event.currentTarget.closest('form')?.querySelector<HTMLInputElement>('input[inputmode="decimal"]')
                // After the label has given its radio the cursor.
                requestAnimationFrame(() => amountBox?.focus())
              }}
            >
              <input
                type="radio"
                name={`${ids}article`}
                value={article.code}
                // The window opens on its first question.
                autoFocus={index === 0}
                checked={category === article.code}
                onChange={() => {
                  setCategory(article.code)
                  setError(null)
                }}
              />
              <span>{articleName(intl, article.code, article.name)}</span>
            </label>
          ))}
        </fieldset>
        <div className="dialog-fields">
          <TillField till={till} label="expense.shop" />
          <label>
            {label('payment.amount')}
            <DecimalInput
              money
              label={label('payment.amount')}
              value={amount}
              show={(typed) => showTyped(typed, format)}
              onChange={setAmount}
            />
          </label>
          {!atShop && (
            <>
              <label>
                {label('expense.from')}
                <select
                  value={method}
                  onChange={(event) => {
                    setMethod(event.target.value as ExpenseMethod)
                    till.clearRefusal()
                  }}
                >
                  <option value="cash">{label(PAID_FROM.cash)}</option>
                  <option value="bank">{label(PAID_FROM.bank)}</option>
                </select>
              </label>
              <label>
                {label('payment.date')}
                <input type="date" {...ownDay} value={date} onChange={(event) => setDate(event.target.value)} />
              </label>
            </>
          )}
          <label>
            {label('form.field.comment')}
            <input
              type="text"
              autoComplete="off"
              maxLength={500}
              value={comment}
              aria-describedby={`${ids}comment`}
              onChange={(event) => setComment(event.target.value)}
            />
          </label>
          <p id={`${ids}comment`} className="dialog-note">
            {label('form.field.comment.hint')}
          </p>
          {atShop && <p className="dialog-note">{label('expense.atShop.hint')}</p>}
        </div>
        {lost && (
          <>
            <p role="alert" className="error">
              <ProblemText said={lost.said} />
            </p>
            {lost.rows && <LastExpenses date={lost.date} rows={lost.rows} />}
          </>
        )}
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button primary" disabled={busy || noShopArticle}>
            {currency && AMOUNT.test(wire)
              ? intl.formatMessage(message('expense.save'), { amount: formatMoney(wire, currency, format) })
              : label('form.action.save')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={close}>
            {label('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
