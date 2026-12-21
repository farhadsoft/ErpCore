import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { StateIcon } from '../journal/StatusMark'
import type { Member } from './api'

export const STATUSES = ['active', 'pending', 'expired', 'disabled', 'revoked'] as const

export type Status = (typeof STATUSES)[number]

export const STATUS_LABEL: Record<Status, MessageKey> = {
  pending: 'members.status.pending',
  expired: 'members.status.expired',
  active: 'members.status.active',
  disabled: 'members.status.disabled',
  revoked: 'members.status.revoked',
}

export function statusOf(member: Member, now: number): Status {
  if (member.status !== 'Invited') return member.status.toLowerCase() as Status
  return member.expiresAt && Date.parse(member.expiresAt) <= now ? 'expired' : 'pending'
}

/** A shape for each status, so a status is never told by colour alone. */
function Icon({ status }: { status: Status }) {
  if (status === 'active') return <StateIcon state="posted" />
  if (status === 'revoked') return <StateIcon state="marked" />
  return (
    <svg className="state-icon" viewBox="0 0 14 14" aria-hidden="true" focusable="false">
      {status === 'pending' && (
        <>
          <circle className="member-clock" cx="7" cy="7" r="5.75" />
          <path className="member-clock" d="M7 4v3.2l2.2 1.4" />
        </>
      )}
      {status === 'expired' && (
        <>
          <path d="M7 0.8l6.6 11.9H0.4z" />
          <path className="state-sign" d="M7 5.2v3.2M7 10.6v0.2" />
        </>
      )}
      {status === 'disabled' && (
        <>
          <circle cx="7" cy="7" r="6.5" />
          <path className="state-sign" d="M3.8 7h6.4" />
        </>
      )}
    </svg>
  )
}

export function MemberStatusMark({ status }: { status: Status }) {
  const intl = useIntl()
  return (
    <span className="state member-state" data-status={status}>
      <Icon status={status} />
      <span>{intl.formatMessage(message(STATUS_LABEL[status]))}</span>
    </span>
  )
}
