import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { useUnsavedChanges } from '../unsaved'
import { getAiStatus, proposeChange, ProposalRefused, type AiProposal, type AiWarning } from './api'

/** What became of a proposal handed to the Studio's preview. */
export type Previewed = 'shown' | 'stale' | 'refused' | 'superseded'

/** The assistant's own words about the change that is waiting for Apply. */
export interface AiAnswer {
  rationale: string
  warnings: AiWarning[]
}

interface Props {
  entity: string
  /** The overlay version the Studio shows. */
  baseVersion: number
  /** The Studio is previewing or writing. */
  busy: boolean
  /** The answer whose preview is waiting; undefined once it is applied, discarded or replaced. */
  answer: AiAnswer | undefined
  /** How many previews, applies and rollbacks the Studio has started: a late answer must not replace a newer one. */
  changes: () => number
  onProposal: (proposal: AiProposal) => Promise<Previewed>
  onStale: (cause: unknown) => void
  /** Re-reads the entity and returns its current overlay version. */
  onReload: () => Promise<number>
  /** The panel was asked for from elsewhere: it takes the focus once its status is known, then says so. */
  focusRequested?: boolean
  onFocused?: () => void
}

/** The assistant's state for this page: `off` is not configured, `unknown` is a status that could not be read. */
type Status = 'loading' | 'ready' | 'off' | 'unknown'

interface Note {
  id: MessageKey
  values?: Record<string, string | number>
}

/** The instruction length the server takes unless its status says otherwise. */
const DEFAULT_MAX_LENGTH = 2000

/** Problem codes whose message needs no facts from the answer. */
const ERRORS: Record<string, MessageKey> = {
  'ai.provider_unavailable': 'studio.ai.error.provider',
  'ai.request_too_large': 'studio.ai.error.tooLarge',
  'ai.request_invalid': 'studio.ai.error.requestInvalid',
  'metadata.entity_not_found': 'studio.ai.error.notFound',
}

function refusal({ problem, retryAfterSeconds }: ProposalRefused, maxLength: number): Note {
  switch (problem.code) {
    case 'ai.instruction_invalid':
      return { id: 'studio.ai.error.instructionInvalid', values: { max: maxLength } }
    case 'ai.proposal_rejected':
      return { id: 'studio.ai.error.rejected', values: { reason: problem.message } }
    case 'ai.rate_limited':
      return retryAfterSeconds === undefined
        ? { id: 'studio.ai.error.rateLimited' }
        : { id: 'studio.ai.error.rateLimitedFor', values: { minutes: Math.ceil(retryAfterSeconds / 60) } }
    default: {
      const id = ERRORS[problem.code ?? '']
      return id ? { id } : { id: 'studio.ai.error.other', values: { reason: problem.message } }
    }
  }
}

/**
 * "Ask AI": the admin says what should change, the assistant answers with an overlay patch, and the Studio previews
 * it like a manual change. Nothing here applies anything; Apply stays the Studio's own button.
 */
export function AskAiPanel({
  entity,
  baseVersion,
  busy,
  answer,
  changes,
  onProposal,
  onStale,
  onReload,
  focusRequested,
  onFocused,
}: Props) {
  const intl = useIntl()
  const reasonOf = useReason()
  const [status, setStatus] = useState<Status>('loading')
  const [maxLength, setMaxLength] = useState(DEFAULT_MAX_LENGTH)
  const [instruction, setInstruction] = useState('')
  const [answered, setAnswered] = useState('')
  const [asking, setAsking] = useState(false)
  const [note, setNote] = useState<Note | null>(null)
  // The version a lost race was reported for; a reload by any route moves past it.
  const [staleVersion, setStaleVersion] = useState<number | null>(null)
  const controller = useRef<AbortController | null>(null)
  const heading = useRef<HTMLHeadingElement>(null)
  const field = useRef<HTMLTextAreaElement>(null)
  const hintId = useId()

  // Typed and not yet answered: leaving the page would lose it.
  useUnsavedChanges(instruction.trim() !== '' && instruction !== answered)

  useEffect(() => {
    const request = new AbortController()
    getAiStatus(request.signal)
      .then((result) => {
        if (request.signal.aborted) return
        setStatus(result.configured === true ? 'ready' : 'off')
        setMaxLength(result.limits?.maxInstructionLength ?? DEFAULT_MAX_LENGTH)
      })
      .catch(() => {
        if (!request.signal.aborted) setStatus('unknown')
      })
    return () => request.abort()
  }, [])

  // The page is keyed by entity: an answer that arrives after it is gone is dropped.
  useEffect(() => () => controller.current?.abort(), [])

  // A switched-off box cannot hold the focus; the heading does, and it is described by the reason.
  useEffect(() => {
    if (!focusRequested || status === 'loading') return
    const target = status === 'ready' && !asking ? field.current : heading.current
    target?.focus()
    onFocused?.()
  }, [focusRequested, status, asking, onFocused])

  async function ask(reload: boolean) {
    const request = new AbortController()
    controller.current = request
    setAsking(true)
    setNote(null)
    setStaleVersion(null)
    let version = baseVersion
    if (reload) {
      try {
        version = await onReload()
      } catch (cause) {
        // A TypeError is a request that got no answer; anything else is the server's own refusal of the read.
        setNote(
          cause instanceof Error && !(cause instanceof TypeError)
            ? { id: 'studio.ai.error.reload', values: { reason: reasonOf(cause) } }
            : { id: 'studio.ai.error.network' },
        )
        setStaleVersion(baseVersion)
        setAsking(false)
        return
      }
    }

    try {
      const before = changes()
      const proposal = await proposeChange(
        { entity, instruction: instruction.trim(), baseVersion: version, language: intl.locale },
        request.signal,
      )
      if (request.signal.aborted) return
      if (changes() !== before) {
        setNote({ id: 'studio.ai.superseded' })
        return
      }

      const previewed = await onProposal(proposal)
      if (previewed === 'shown') setAnswered(instruction)
      if (previewed === 'stale') setStaleVersion(version)
      if (previewed === 'superseded') setNote({ id: 'studio.ai.superseded' })
    } catch (cause) {
      if (request.signal.aborted) return
      if (cause instanceof ProposalRefused) {
        if (cause.problem.code === 'metadata.overlay_stale') {
          onStale(cause.problem)
          setStaleVersion(version)
        } else if (cause.problem.code === 'ai.not_configured') {
          setStatus('off')
        } else {
          setNote(refusal(cause, maxLength))
        }
      } else {
        setNote({ id: cause instanceof ForbiddenError ? 'studio.ai.error.forbidden' : 'studio.ai.error.network' })
      }
    } finally {
      setAsking(false)
    }
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    void ask(false)
  }

  const off = status !== 'ready'
  const alert = note !== null && note.id !== 'studio.ai.superseded'

  return (
    <form className="ask-ai" onSubmit={submit} aria-busy={asking}>
      <div className="ask-ai-head">
        <h3 ref={heading} tabIndex={-1} aria-describedby={status === 'off' || status === 'unknown' ? hintId : undefined}>
          {intl.formatMessage(message('studio.ai.title'))}
        </h3>
        {(status === 'ready' || status === 'off') && (
          <span className={status === 'ready' ? 'studio-badge on' : 'studio-badge'}>
            {intl.formatMessage(message(status === 'ready' ? 'studio.ai.on' : 'studio.ai.off'))}
          </span>
        )}
      </div>
      {status === 'off' && (
        <p id={hintId} className="hint">
          {intl.formatMessage(message('studio.ai.notConfigured'))}
        </p>
      )}
      {status === 'unknown' && (
        <p id={hintId} className="hint">
          {intl.formatMessage(message('studio.ai.statusUnknown'))}
        </p>
      )}
      <label>
        {intl.formatMessage(message('studio.ai.instruction'))}
        <textarea
          ref={field}
          rows={3}
          maxLength={maxLength}
          value={instruction}
          disabled={off || asking}
          onChange={(event) => setInstruction(event.target.value)}
        />
      </label>
      <p className="hint">{intl.formatMessage(message('studio.ai.privacy'))}</p>
      <button type="submit" className="journal-button" disabled={off || asking || busy || instruction.trim() === ''}>
        {intl.formatMessage(message('studio.ai.ask'))}
      </button>
      {asking && <p role="status">{intl.formatMessage(message('studio.ai.busy'))}</p>}
      {note && (
        <p role={alert ? 'alert' : 'status'} className={alert ? 'error' : undefined}>
          {intl.formatMessage(message(note.id), note.values)}
        </p>
      )}
      {staleVersion === baseVersion && !asking && (
        <button type="button" className="journal-button" onClick={() => void ask(true)}>
          {intl.formatMessage(message('studio.ai.askAgain'))}
        </button>
      )}
      {answer && (
        <div className="answer" role="status">
          <p>
            <strong>{intl.formatMessage(message('studio.ai.notApplied'))}</strong>
          </p>
          <p>{answer.rationale}</p>
          {answer.warnings.length > 0 && (
            <>
              <h4>{intl.formatMessage(message('studio.ai.warnings'))}</h4>
              <ul>
                {answer.warnings.map((warning) => (
                  <li key={`${warning.code}:${warning.field}`}>
                    {warning.code === 'ai.personal_marked'
                      ? intl.formatMessage(message('studio.ai.warning.personal'), { field: warning.field })
                      : warning.message}
                  </li>
                ))}
              </ul>
            </>
          )}
        </div>
      )}
    </form>
  )
}
