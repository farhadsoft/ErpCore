import { useContext, useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { DocumentsContext } from '../components/documentWindows'
import { message, type MessageKey } from '../i18n/locale'
import { StateIcon } from '../journal/StatusMark'
import type { NavItem } from '../navigation'
import {
  extrasFor,
  keep,
  readExtras,
  readKept,
  readSteps,
  stepsFor,
  type Answer,
  type ExtraLine,
  type Step,
  type StepId,
} from './firstDay'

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
  onStep = (open) => open(),
}: {
  userId?: string
  tenantId?: string
  today: string
  /** The member's visible menu. */
  items: readonly NavItem[]
  onOpen: (sectionId: string, itemId: string, recordId?: string) => void
  /** Runs the opening of a line, so that the shell knows where the screen was opened from. */
  onStep?: (open: () => void) => void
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

  // A read of their own: a failure leaves the optional lines out and the seven in place.
  const optional = extrasFor(user, items)
  const wantedExtras = wanted ? optional.map((extra) => extra.id).join() : ''
  const [extras, setExtras] = useState<ExtraLine[]>([])

  useEffect(() => {
    if (closed || !wantedExtras) return
    const abort = new AbortController()
    readExtras(user, optional, abort.signal).then(
      (read) => {
        if (!abort.signal.aborted) setExtras(read)
      },
      () => {},
    )
    return () => abort.abort()
    // `user` and `optional` are rebuilt on every render; `wantedExtras` names the lines.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [closed, wantedExtras, userId, tenantId])

  if (closed || !answers || steps.some((step) => !answers[step.id])) return null
  const done = steps.filter((step) => answers[step.id]?.done).length
  if (done === steps.length) return null

  function close() {
    keep({ closed: true }, userId, tenantId)
    setClosed(true)
  }

  // The first sale begins in a new invoice, not in the list of sales documents.
  function open(step: Step) {
    const record = answers?.[step.id]?.record
    onStep(() => {
      if (step.id === 'sale' && documents) documents.open({ type: 'invoice', id: null })
      else if (record) onOpen(step.section, step.item, record)
      else onOpen(step.section, step.item)
    })
  }

  function line(key: string, title: MessageKey, hint: MessageKey | undefined, isDone: boolean, onClick: () => void) {
    return (
      <li key={key} data-done={isDone || undefined}>
        <button type="button" className="home-link" onClick={onClick}>
          {isDone ? <StateIcon state="posted" /> : <span className="home-first-todo" aria-hidden="true" />}
          <span className="home-first-text">
            <span className="home-first-name">{t(title)}</span>
            {isDone && <span className="visually-hidden">{t('home.firstDay.done')}</span>}
            {!isDone && hint && <span className="home-first-hint">{t(hint)}</span>}
          </span>
        </button>
      </li>
    )
  }

  function openExtra({ section, item, record }: ExtraLine) {
    onStep(() => {
      if (record) onOpen(section, item, record)
      else onOpen(section, item)
    })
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
          return line(step.id, step.title, answer.hint ?? step.hint, answer.done, () => open(step))
        })}
      </ol>
      {extras.length > 0 && (
        <div className="home-first-more">
          <h4 id="home-first-more-title">{t('home.firstDay.more')}</h4>
          <ol aria-labelledby="home-first-more-title">
            {extras.map((extra) => line(extra.id, extra.title, extra.hint, extra.done, () => openExtra(extra)))}
          </ol>
        </div>
      )}
    </section>
  )
}
