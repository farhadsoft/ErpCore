import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { subscribeWrites } from '../auth/apiFetch'
import { message, type MessageKey } from '../i18n/locale'
import { StateIcon } from '../journal/StatusMark'
import type { NavItem } from '../navigation'
import { useCompanyToday } from '../today'
import { keep, readKept, readSteps, stepsFor, type Answer, type StepId } from './firstDay'

/** A POST that only reads, and one the list itself makes: it must not ask the list to read again. */
const READS_BY_POST = '/api/catalog/price-setting/fill'

/** A save is often several requests in a row; the list is read once they are through. */
const SETTLE_MS = 300

const BACK = '\u2039'

type Read = {
  answers: Partial<Record<StepId, Answer>>
  /** The lines done while the window `at` was on screen. */
  done: StepId[]
  at: string
}

/**
 * The way back to the start list, over a screen opened from one of its lines (ERPCO-935), and the line that a save there has
 * done. It goes when the list is over.
 */
export function StartListBar({
  userId,
  tenantId,
  items,
  windowKey,
  onBack,
}: {
  userId?: string
  tenantId?: string
  /** The member's visible menu. */
  items: readonly NavItem[]
  /** The window on screen. */
  windowKey: string
  onBack: () => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const { user } = useAuth()
  const steps = stepsFor(user, items)
  const wanted = steps.map((step) => step.id).join()
  const today = useCompanyToday()
  const closed = readKept(userId, tenantId).closed === true
  const [writes, setWrites] = useState(0)
  const [read, setRead] = useState<Read | null>(null)
  const last = useRef<Read['answers'] | null>(null)
  // A save may close its own window, so the line is said on the window that is on screen when the answer comes.
  const shown = useRef(windowKey)
  useLayoutEffect(() => {
    shown.current = windowKey
  })

  useEffect(
    () =>
      subscribeWrites((path) => {
        if (!path.startsWith(READS_BY_POST)) setWrites((count) => count + 1)
      }),
    [],
  )

  useEffect(() => {
    if (closed || !wanted || !today) return
    const abort = new AbortController()
    const timer = setTimeout(
      () => {
        readSteps(steps, today, readKept(userId, tenantId).priced === true, abort.signal).then(
          (answers) => {
            if (abort.signal.aborted) return
            const before = last.current
            last.current = answers
            const newly = before ? steps.filter((step) => !before[step.id]?.done && answers[step.id]?.done).map((step) => step.id) : []
            if (answers.prices?.done) keep({ priced: true }, userId, tenantId)
            if (steps.every((step) => answers[step.id]?.done)) keep({ closed: true }, userId, tenantId)
            const at = shown.current
            setRead((previous) => ({
              answers,
              at: newly.length > 0 ? at : (previous?.at ?? at),
              done: newly.length === 0 ? (previous?.done ?? []) : previous?.at === at ? [...previous.done, ...newly] : newly,
            }))
          },
          // What was last read stands; the next save or visit reads again.
          () => {},
        )
      },
      writes === 0 ? 0 : SETTLE_MS,
    )
    return () => {
      clearTimeout(timer)
      abort.abort()
    }
    // `steps` is rebuilt on every render; `wanted` names its lines.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [closed, wanted, today, userId, tenantId, writes])

  if (closed || !read || steps.some((step) => !read.answers[step.id])) return null
  const done = steps.filter((step) => read.answers[step.id]?.done).length
  if (done === steps.length) return null

  return (
    <div className="start-bar">
      <div className="start-bar-row">
        <button type="button" className="home-link start-bar-back" onClick={onBack}>
          <span aria-hidden="true">{BACK}</span> {t('home.firstDay.title')}
        </button>
        <span>{t('home.firstDay.count', { done, total: steps.length })}</span>
      </div>
      <div role="status">
        {read.at === windowKey &&
          steps
            .filter((step) => read.done.includes(step.id))
            .map((step) => (
              <p key={step.id} className="start-bar-saved">
                <StateIcon state="posted" />
                <span>{t('home.firstDay.saved', { step: t(step.title) })}</span>
              </p>
            ))}
      </div>
    </div>
  )
}
