import { useContext, useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { DocumentsContext } from '../components/documentWindows'
import { message, type MessageKey } from '../i18n/locale'
import { StateIcon } from '../journal/StatusMark'
import type { NavItem } from '../navigation'
import { keep, readKept, readSteps, stepsFor, type Answer, type Step, type StepId } from './firstDay'

/**
 * "Getting ready to sell" above Home's section cards (ERPCO-761). It goes when closed or when every line is done, and then stays
 * away. It shows only once every line is answered, and not at all when a read fails.
 */
export function FirstDayCard({
  userId,
  tenantId,
  today,
  items,
  onOpen,
}: {
  userId?: string
  tenantId?: string
  today: string
  /** The member's visible menu. */
  items: readonly NavItem[]
  onOpen: (sectionId: string, itemId: string) => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const { user } = useAuth()
  const documents = useContext(DocumentsContext)
  const steps = stepsFor(user, items)
  const wanted = steps.map((step) => step.id).join()
  const [closed, setClosed] = useState(() => readKept(userId, tenantId).closed === true)
  const [answers, setAnswers] = useState<Partial<Record<StepId, Answer>> | null>(null)

  useEffect(() => {
    if (closed || !wanted || !today) return
    const abort = new AbortController()
    readSteps(steps, today, readKept(userId, tenantId).priced === true, abort.signal).then(
      (read) => {
        if (abort.signal.aborted) return
        if (read.prices?.done) keep({ priced: true }, userId, tenantId)
        if (steps.every((step) => read[step.id]?.done)) keep({ closed: true }, userId, tenantId)
        setAnswers(read)
      },
      // A list with a guessed line is worse than none; the next visit reads again.
      () => {},
    )
    return () => abort.abort()
    // `steps` is rebuilt on every render; `wanted` names its lines.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [closed, wanted, today, userId, tenantId])

  if (closed || !answers || steps.some((step) => !answers[step.id])) return null
  const done = steps.filter((step) => answers[step.id]?.done).length
  if (done === steps.length) return null

  function close() {
    keep({ closed: true }, userId, tenantId)
    setClosed(true)
  }

  // The first sale begins in a new invoice, not in the list of sales documents.
  function open(step: Step) {
    if (step.id === 'sale' && documents) documents.open({ type: 'invoice', id: null })
    else onOpen(step.section, step.item)
  }

  return (
    <section className="home-first" aria-labelledby="home-first-title">
      <header className="home-first-heading">
        <h3 id="home-first-title">{t('home.firstDay.title')}</h3>
        <span className="muted">{t('home.firstDay.count', { done, total: steps.length })}</span>
        <button type="button" className="journal-button" onClick={close}>
          {t('home.firstDay.close')}
        </button>
      </header>
      <ol>
        {steps.map((step) => {
          const answer = answers[step.id]!
          const hint = answer.hint ?? step.hint
          return (
            <li key={step.id} data-done={answer.done || undefined}>
              <button type="button" className="home-link" onClick={() => open(step)}>
                {answer.done ? <StateIcon state="posted" /> : <span className="home-first-todo" aria-hidden="true" />}
                <span className="home-first-text">
                  <span className="home-first-name">{t(step.title)}</span>
                  {answer.done && <span className="visually-hidden">{t('home.firstDay.done')}</span>}
                  {!answer.done && hint && <span className="home-first-hint">{t(hint)}</span>}
                </span>
              </button>
            </li>
          )
        })}
      </ol>
    </section>
  )
}
