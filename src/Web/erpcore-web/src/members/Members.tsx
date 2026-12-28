import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { moveRow } from '../components/arrowKeys'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { useShellKey } from '../components/shellKeys'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime, formatPercent, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { ActionKeys } from '../sales/actionKeys'
import { useUnsavedChanges } from '../unsaved'
import {
  disableMember,
  inviteMember,
  liftSellingLimit,
  listMembers,
  listRoles,
  resendInvitation,
  revokeInvitation,
  setMemberRoles,
  setMemberScope,
  setSellingLimit,
  type LimitInput,
  type Member,
  type Role,
  type Scope,
} from './api'
import { MemberStatusMark, STATUSES, STATUS_LABEL, statusOf, type Status } from './MemberStatus'
import { roleHint, roleName } from './roleName'
import { RolesDialog } from './RolesDialog'
import { ScopeDialog } from './ScopeDialog'
import { ScopeFields, sentScope } from './ScopeFields'
import { SellingLimitDialog, type LimitRefusal } from './SellingLimitDialog'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { useWindowState } from '../components/windowContext'
import { useFormValidation } from '../components/formValidation'

/** The refusals the screen says in the user's language; any other one shows the server's title. */
const REFUSALS: Partial<Record<string, MessageKey>> = {
  'identity.invalid_email': 'members.error.invalidEmail',
  'identity.member_exists': 'members.error.memberExists',
  'identity.invitation_pending': 'members.error.pending',
  'identity.invitation_not_pending': 'members.error.notPending',
  'identity.cannot_grant_unheld_permission': 'members.error.cannotGrant',
  'identity.cannot_manage_higher_member': 'members.error.higherMember',
  'identity.cannot_change_own_roles': 'members.error.ownRoles',
  'identity.cannot_disable_self': 'members.error.disableSelf',
  'identity.last_admin': 'members.error.lastAdmin',
  'identity.member_not_found': 'members.error.memberGone',
  'identity.role_not_found': 'members.error.roleGone',
  'identity.invitation_revoked': 'members.error.invitationRevoked',
  'identity.warehouse_not_found': 'members.scope.gone',
  'identity.member_has_full_access': 'members.scope.admin',
  'identity.cannot_change_own_scope': 'members.scope.own',
  'identity.cannot_change_own_selling_limit': 'members.limit.own',
}

const EVERYWHERE: Scope = { restrictLocations: false, warehouseIds: [] }

type Loaded = {
  members: Member[]
  /** Null when the user may not read roles: then there is no invite form and no role change. */
  roles: Role[] | null
  /** Null when the warehouses cannot be read: then they are neither named nor chosen here. */
  warehouses: WarehouseName[] | null
  /** The instant of the answer, against which an invitation is pending or expired. */
  at: number
}

type Failure = { text: string; pendingEmail?: string }

/** Nobody gives a role with a permission they do not hold; `*` holds everything. */
function ungrantable(roles: Role[], actor: Member | undefined): string[] {
  if (!actor) return []
  const held = new Set(roles.filter((role) => actor.roles.includes(role.name)).flatMap((role) => role.permissions))
  if (held.has('*')) return []
  return roles.filter((role) => !role.permissions.every((permission) => held.has(permission))).map((role) => role.name)
}

/** A role with `*` sees every warehouse; the server refuses to limit a member who holds one. */
const seesEverything = (roles: Role[] | null, held: string[]) =>
  roles?.some((role) => held.includes(role.name) && role.permissions.includes('*')) ?? false

/**
 * Users and roles: the company's members, filtered here by status and address; their warehouses; Change roles and Disable for another active member; for a pending invitation
 * its expiry, Resend and Revoke. The web session carries no permission list, so what the user may do is asked of the
 * server, which checks every command again.
 */
export function Members({ userId }: { userId?: string }) {
  const intl = useIntl()
  const validation = useFormValidation()
  const format = useDisplayFormat()
  const { visit } = useWindowState()
  // Hides the controls; the host checks every call and its refusal is still shown.
  const manage = can(useAuth().user, 'identity.members.manage')
  const [data, setData] = useState<Loaded | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [forbidden, setForbidden] = useState(false)
  const [version, setVersion] = useState(0)
  const [busy, setBusy] = useState(false)
  const [email, setEmail] = useState('')
  const [picked, setPicked] = useState<string[]>([])
  const [notice, setNotice] = useState<string | null>(null)
  const [failure, setFailure] = useState<Failure | null>(null)
  const [revoking, setRevoking] = useState<Member | null>(null)
  const [disabling, setDisabling] = useState<Member | null>(null)
  const [changing, setChanging] = useState<Member | null>(null)
  const [scoping, setScoping] = useState<Member | null>(null)
  const [limiting, setLimiting] = useState<Member | null>(null)
  // The warehouses of the invitation being written.
  const [scope, setScope] = useState<Scope>(EVERYWHERE)
  const [keys] = useState(() => new ActionKeys())
  const [statusFilter, setStatusFilter] = useState<Status | ''>('')
  const [search, setSearch] = useState('')
  // The row the arrow keys are on.
  const [current, setCurrent] = useState<string | null>(null)
  const inviteForm = useRef<HTMLFormElement>(null)

  useShellKey((event) => {
    if (event.key !== 'Enter' || !(event.ctrlKey || event.metaKey) || !inviteForm.current) return false
    if (!busy && !event.repeat) inviteForm.current.requestSubmit()
    return true
  })

  useUnsavedChanges(email.trim() !== '' || picked.length > 0 || scope.restrictLocations)

  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)

  useEffect(() => {
    const abort = new AbortController()
    const roles = listRoles(abort.signal).catch((cause: unknown) => {
      if (cause instanceof ForbiddenError) return null
      throw cause
    })
    const members = listMembers(abort.signal)
    // Without them the screen still works: it says who is limited and offers no choice.
    const warehouses = listWarehouses(abort.signal).catch(() => null)
    Promise.all([members, roles, warehouses]).then(
      ([members, list, warehouses]) => {
        if (abort.signal.aborted) return
        setData({ members, roles: list, warehouses, at: Date.now() })
        setLoadError(null)
      },
      (cause: unknown) => {
        if (abort.signal.aborted) return
        if (cause instanceof ForbiddenError) setForbidden(true)
        else setLoadError(cause instanceof Error ? cause.message : String(cause))
      },
    )
    return () => abort.abort()
  }, [version, visit])

  /**
   * Runs one command, says how it ended, and reads the list again: a refusal often means the list is out of date.
   * `own` words a code differently for this command than for the others.
   */
  async function run(
    command: () => Promise<void>,
    done: string,
    pendingEmail?: string,
    own: typeof REFUSALS = {},
  ): Promise<boolean> {
    setBusy(true)
    setNotice(null)
    setFailure(null)
    try {
      await command()
      setNotice(done)
      return true
    } catch (cause) {
      const code = cause instanceof ProblemError || cause instanceof ForbiddenError ? cause.code : undefined
      const known = code ? (own[code] ?? REFUSALS[code]) : undefined
      setFailure({
        text: known
          ? text(known)
          : cause instanceof ProblemError || cause instanceof ForbiddenError
            ? cause.message
            : text('members.error.failed'),
        pendingEmail: code === 'identity.invitation_pending' ? pendingEmail : undefined,
      })
      return false
    } finally {
      setBusy(false)
      setVersion((current) => current + 1)
    }
  }

  async function invite(event: FormEvent) {
    event.preventDefault()
    const address = email.trim()
    if (address === '') return
    // Only a limit is sent: an invitation for every warehouse is the request it always was.
    const limit =
      scope.restrictLocations && data?.warehouses && !seesEverything(data.roles, picked)
        ? sentScope(scope, data.warehouses)
        : undefined
    // Who sees no warehouse finds every warehouse list empty, with no reason given: such an invitation is not sent.
    if (limit && limit.warehouseIds.length === 0) {
      setNotice(null)
      setFailure({ text: text('members.invite.noWarehouse') })
      return
    }
    const sent = await run(() => inviteMember(address, picked, limit), text('members.invited', { email: address }), address)
    if (sent) {
      setEmail('')
      setPicked([])
      setScope(EVERYWHERE)
    }
  }

  const changeScope = (member: Member, chosen: Scope) =>
    run(
      () => setMemberScope(member.membershipId, chosen),
      text(member.status === 'Invited' ? 'members.scope.saved.invited' : 'members.scope.saved', { email: member.email }),
    )

  /**
   * Sets the limit, or lifts it for null. A refusal of a field is handed back to the dialog, which stays open; every other
   * answer closes it and is said on the page.
   */
  async function changeLimit(member: Member, limit: LimitInput | null): Promise<LimitRefusal | null> {
    let failed: { cause: unknown } | null = null
    try {
      await (limit ? setSellingLimit(member.membershipId, limit) : liftSellingLimit(member.membershipId))
    } catch (cause) {
      const code = cause instanceof ProblemError ? cause.code : undefined
      if (code === 'identity.max_discount_invalid' || code === 'identity.price_list_not_found') return code
      failed = { cause }
    }
    setLimiting(null)
    const done = limit
      ? member.status === 'Invited'
        ? 'members.limit.saved.invited'
        : 'members.limit.saved'
      : 'members.limit.removed'
    await run(
      () => (failed ? Promise.reject(failed.cause) : Promise.resolve()),
      text(done, { email: member.email }),
      undefined,
      { 'identity.member_has_full_access': 'members.limit.fullAccess' },
    )
    return null
  }

  /** What the column says of one member: every warehouse, their names, or that none is chosen. */
  function warehousesOf(member: Member): string {
    if (!member.restrictLocations) return text('members.scope.all')
    if (member.warehouseIds.length === 0) return text('members.scope.none')
    if (!data?.warehouses) return text('members.scope.some')
    return data.warehouses
      .filter((warehouse) => member.warehouseIds.includes(warehouse.id))
      .map((warehouse) => warehouse.name)
      .join(', ')
  }

  /** What the column says of one member's selling limit; the words for none are muted. */
  function limitOf(member: Member) {
    if (seesEverything(data?.roles ?? null, member.roles))
      return <span className="muted">{text('members.limit.notApplied')}</span>
    const limit = member.sellingLimit
    if (!limit) return <span className="muted">{text('members.limit.none')}</span>
    const list = limit.priceListName ?? text('members.limit.priceList.missing')
    const percent = trimZeros(limit.maxDiscountPercent)
    return percent === '0'
      ? text('members.limit.value.zero', { list })
      : text('members.limit.value', { list, percent: formatPercent(percent, format) })
  }

  // The server refuses both a warehouse choice and a selling limit on your own membership and on a role that sees everything.
  const mayScope = (member: Member) =>
    (member.status === 'Invited' || (member.status === 'Active' && member.userId !== userId)) &&
    !seesEverything(data?.roles ?? null, member.roles)

  /** A role that may sell below a limit: the limit is stored for such a member and never applied. */
  const overrides = (member: Member) =>
    data?.roles?.some((role) => member.roles.includes(role.name) && role.permissions.includes('sales.price.override')) ??
    false

  const resend = (member: Member) =>
    run(
      () => keys.run(`resend:${member.membershipId}`, (key) => resendInvitation(member.membershipId, key)),
      text('members.resent', { email: member.email }),
    )

  const revoke = (member: Member) =>
    run(
      () => keys.run(`revoke:${member.membershipId}`, (key) => revokeInvitation(member.membershipId, key)),
      text('members.revoked', { email: member.email }),
    )

  const changeRoles = (member: Member, roles: string[]) =>
    run(() => setMemberRoles(member.membershipId, roles), text('members.roles.saved', { email: member.email }))

  const disable = (member: Member) =>
    run(() => disableMember(member.membershipId), text('members.disabled', { email: member.email }))

  const rowButton = (label: MessageKey, named: MessageKey, email: string, press: () => void) => (
    <button type="button" className="journal-button" disabled={busy} aria-label={text(named, { email })} onClick={press}>
      {text(label)}
    </button>
  )

  const heading = (
    <div className="journal-heading">
      <h2>{text('nav.item.usersRoles')}</h2>
    </div>
  )

  if (forbidden) {
    return (
      <section className="records journal members">
        {heading}
        <p role="alert" className="error">
          {text('members.forbidden')}
        </p>
      </section>
    )
  }

  const actor = data?.members.find((member) => member.userId === userId)
  const blocked = data?.roles ? ungrantable(data.roles, actor) : []
  const members = data?.members ?? []
  const wanted = search.trim().toLowerCase()
  const shown = members.filter(
    (member) =>
      (statusFilter === '' || statusOf(member, data!.at) === statusFilter) && member.email.toLowerCase().includes(wanted),
  )
  const focusable = shown.some((member) => member.membershipId === current) ? current : shown[0]?.membershipId
  const active = members.filter((member) => member.status === 'Active').length
  // The server refuses both on your own membership.
  const mayChange = (member: Member) => member.status === 'Active' && member.userId !== userId

  function onRowKey(event: KeyboardEvent<HTMLTableRowElement>, member: Member) {
    if (moveRow(event)) return
    if (event.key === 'F2' && manage && data?.roles && mayChange(member) && !busy) {
      event.preventDefault()
      setChanging(member)
    }
  }

  const stillPending = failure?.pendingEmail?.toLowerCase()
  const pendingRow = stillPending
    ? data?.members.find((member) => member.status === 'Invited' && member.email.toLowerCase() === stillPending)
    : undefined

  return (
    <section className="records journal members" aria-busy={data === null && loadError === null}>
      {heading}

      {manage && data?.roles && (
        <form ref={inviteForm} className="admin-card member-invite" {...validation.form((event) => void invite(event))}>
          {validation.alert}
          <h3>{text('members.invite.title')}</h3>
          <div className="member-invite-fields">
            <label>
              {text('members.invite.email')}
              <input type="email" maxLength={254} required value={email} onChange={(event) => setEmail(event.target.value)} />
            </label>
            <fieldset>
              <legend>{text('members.invite.roles')}</legend>
              {data.roles.map((role) => {
                const hint = roleHint(intl, role.name)
                const hintId = hint ? `member-role-${role.id}` : undefined
                return (
                  <div key={role.id} className="member-role">
                    <label>
                      <input
                        type="checkbox"
                        aria-describedby={hintId}
                        checked={picked.includes(role.name)}
                        onChange={(event) =>
                          setPicked(
                            event.target.checked ? [...picked, role.name] : picked.filter((name) => name !== role.name),
                          )
                        }
                      />
                      {roleName(intl, role.name)}
                    </label>
                    {hint && (
                      <small id={hintId} className="muted">
                        {hint}
                      </small>
                    )}
                  </div>
                )
              })}
            </fieldset>
          </div>
          {data.warehouses &&
            (seesEverything(data.roles, picked) ? (
              <p className="muted">{text('members.scope.admin')}</p>
            ) : (
              <ScopeFields scope={scope} onChange={setScope} warehouses={data.warehouses} />
            ))}
          <div className="member-invite-actions">
            <button type="submit" className="journal-button primary" disabled={busy} aria-keyshortcuts="Control+Enter">
              {text('members.invite.send')}
              <kbd aria-hidden="true">Ctrl+Enter</kbd>
            </button>
            <p className="muted">{text('members.invite.hint')}</p>
          </div>
        </form>
      )}

      {notice && <p role="status">{notice}</p>}
      {failure && (
        <p role="alert" className="error">
          <span>{failure.text}</span>
          {pendingRow && (
            <button type="button" className="inline-action" disabled={busy} onClick={() => void resend(pendingRow)}>
              {text('members.resend.label', { email: pendingRow.email })}
            </button>
          )}
        </p>
      )}
      {loadError && (
        <p role="alert" className="error">
          <span>{loadError}</span>
          <button type="button" className="inline-action" onClick={() => setVersion(version + 1)}>
            {text('journal.retry')}
          </button>
        </p>
      )}

      {data === null && loadError === null && (
        <p className="muted" role="status">
          {text('sales.list.loading')}
        </p>
      )}

      {data && (
        <>
          <div className="journal-filters">
            <label>
              {text('members.column.status')}
              <select value={statusFilter} onChange={(event) => setStatusFilter(event.target.value as Status | '')}>
                <option value="">{text('members.filter.all')}</option>
                {STATUSES.map((status) => (
                  <option key={status} value={status}>
                    {text(STATUS_LABEL[status])}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {text('members.filter.search')}
              <input type="search" value={search} onChange={(event) => setSearch(event.target.value)} />
            </label>
            <span className="journal-count">{intl.formatMessage(message('members.count'), { count: shown.length, active })}</span>
          </div>

          <table className="journal-table" data-cards>
            <thead>
              <tr>
                <th>{text('members.column.email')}</th>
                <th>{text('members.column.roles')}</th>
                <th>{text('members.scope.title')}</th>
                <th>{text('members.limit.title')}</th>
                <th>{text('members.column.status')}</th>
                <th>{text('members.column.expires')}</th>
                {manage && <th>{text('members.column.actions')}</th>}
              </tr>
            </thead>
            <tbody>
              {shown.map((member) => (
                <tr
                  key={member.membershipId}
                  data-row
                  tabIndex={member.membershipId === focusable ? 0 : -1}
                  className={member.membershipId === current ? 'selected' : undefined}
                  onFocus={() => setCurrent(member.membershipId)}
                  onKeyDown={(event) => onRowKey(event, member)}
                >
                  <td data-card="title">{member.email}</td>
                  <td data-label={text('members.column.roles')}>{member.roles.map((role) => roleName(intl, role)).join(', ')}</td>
                  <td data-label={text('members.scope.title')}>{warehousesOf(member)}</td>
                  <td data-label={text('members.limit.title')}>{limitOf(member)}</td>
                  <td data-card="aside">
                    <MemberStatusMark status={statusOf(member, data.at)} />
                  </td>
                  <td className="date" data-label={text('members.column.expires')} data-empty={!member.expiresAt || undefined}>{member.expiresAt ? formatDateTime(member.expiresAt, format) : ''}</td>
                  {manage && (
                    <td className="member-actions">
                      {data.warehouses && mayScope(member) && (
                        <>
                          {rowButton('members.scope.title', 'members.scope.choose.label', member.email, () => setScoping(member))}{' '}
                        </>
                      )}
                      {mayScope(member) && (
                        <>
                          {rowButton('members.limit.title', 'members.limit.choose.label', member.email, () => setLimiting(member))}{' '}
                        </>
                      )}
                      {member.status === 'Invited' && (
                        <>
                          {rowButton('members.resend', 'members.resend.label', member.email, () => void resend(member))}{' '}
                          {rowButton('members.revoke', 'members.revoke.label', member.email, () => setRevoking(member))}
                        </>
                      )}
                      {member.status === 'Active' && member.userId === userId && (
                        <span className="muted">{text('members.self')}</span>
                      )}
                      {mayChange(member) && (
                        <>
                          {data.roles && (
                            <button
                              type="button"
                              className="journal-button"
                              disabled={busy}
                              aria-keyshortcuts="F2"
                              aria-label={text('members.roles.change.label', { email: member.email })}
                              onClick={() => setChanging(member)}
                            >
                              {text('members.roles.change')}
                            </button>
                          )}{' '}
                          {rowButton('members.disable', 'members.disable.label', member.email, () => setDisabling(member))}
                        </>
                      )}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>

          {shown.length === 0 && <p className="muted">{text('members.filter.empty')}</p>}

          <ul className="journal-legend">
            <li>
              <MemberStatusMark status="pending" />
              <span>— {text('members.legend.pending')}</span>
            </li>
            <li>
              <MemberStatusMark status="disabled" />
              <span>— {text('members.legend.disabled')}</span>
            </li>
          </ul>
        </>
      )}

      {changing && data?.roles && (
        <RolesDialog
          member={changing}
          // A role the member already has stays in the list, so that it can be removed.
          roles={data.roles.filter((role) => changing.roles.includes(role.name) || !blocked.includes(role.name))}
          blocked={blocked}
          onClose={() => setChanging(null)}
          onSave={(roles) => {
            setChanging(null)
            void changeRoles(changing, roles)
          }}
        />
      )}

      {scoping && data?.warehouses && (
        <ScopeDialog
          member={scoping}
          warehouses={data.warehouses}
          onClose={() => setScoping(null)}
          onSave={(chosen) => {
            setScoping(null)
            void changeScope(scoping, chosen)
          }}
        />
      )}

      {limiting && (
        <SellingLimitDialog
          member={limiting}
          overrides={overrides(limiting)}
          onClose={() => setLimiting(null)}
          onSave={(limit) => changeLimit(limiting, limit)}
        />
      )}

      {disabling && (
        <ConfirmDialog
          title={text('members.disable.title')}
          message={text('members.disable.body', { email: disabling.email })}
          confirmLabel={text('members.disable')}
          cancelLabel={text('members.cancel')}
          onCancel={() => setDisabling(null)}
          onConfirm={() => {
            setDisabling(null)
            void disable(disabling)
          }}
        />
      )}

      {revoking && (
        <ConfirmDialog
          title={text('members.revoke.title')}
          message={text('members.revoke.body', { email: revoking.email })}
          confirmLabel={text('members.revoke')}
          cancelLabel={text('members.cancel')}
          onCancel={() => setRevoking(null)}
          onConfirm={() => {
            setRevoking(null)
            void revoke(revoking)
          }}
        />
      )}
    </section>
  )
}
