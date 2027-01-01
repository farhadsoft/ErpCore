import { useEffect, useState } from 'react'
import { Button, Menu, MenuItem, MenuTrigger, Popover, type Selection } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { LeaveDialog } from '../components/LeaveDialog'
import { ChevronUpDown } from '../components/icons'
import { useHoldMenu } from '../components/PhoneMenu'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { hasUnsavedChanges } from '../unsaved'
import { discardKept } from '../kept/keptForm'
import { ForbiddenError, apiFetch } from './apiFetch'
import type { SessionUser } from './session'
import { announceSession } from './sessionHold'
import { forgetEmployeeChoices } from '../employees/memory'
import { forgetWarehouses } from '../inventory/lastWarehouse'

interface Tenant {
  tenantId: string
  name: string
}

/** 409: the session ended or was replaced while the host was switching it. */
class SessionChanged extends Error {}

/**
 * The companies the user belongs to. Changing one asks the host to refresh the session for that company, then reloads.
 *
 * A menu button: it shows the current company and opens a single-choice menu; arrows move, Esc closes and
 * focus returns to the button. Choosing the company already in use changes nothing, as with the native select it replaces.
 *
 * Unsaved work is asked about before the session moves: once it has, the open form would save into the other company.
 */
export function TenantSwitcher({ user }: { user: SessionUser }) {
  const intl = useIntl()
  const reasonOf = useReason()
  const [tenants, setTenants] = useState<Tenant[]>([])
  const [error, setError] = useState<{ cause: unknown } | { said: MessageKey } | null>(null)
  const [switching, setSwitching] = useState(false)
  // The question on screen. `switched`: the session already works for the new company, so staying means switching back.
  const [asking, setAsking] = useState<{ to: string; switched: boolean } | null>(null)
  const [stuck, setStuck] = useState(false)

  // On a phone the switcher lives in a drawer: closing it now would lose the question about work typed while the switch runs.
  useHoldMenu(switching || asking !== null)

  // The open form must not be saved while the session is moving to another company.
  useEffect(() => {
    if (!switching) return
    const screen = document.querySelector('main')
    screen?.setAttribute('inert', '')
    return () => screen?.removeAttribute('inert')
  }, [switching])

  useEffect(() => {
    let cancelled = false
    apiFetch('/api/identity/me/tenants')
      .then((response) => response.json() as Promise<Tenant[]>)
      .then((list) => {
        if (!cancelled) setTenants(list)
      })
      .catch((cause: unknown) => {
        if (!cancelled) setError({ cause })
      })

    return () => {
      cancelled = true
    }
  }, [])

  async function setSessionCompany(tenantId: string) {
    const response = await apiFetch('/bff/tenant', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ tenantId }),
    })
    if (response.status === 409) throw new SessionChanged()
    // Anything else is a failure too: without this the control stays disabled and says nothing.
    if (response.status !== 204) throw new Error(`/bff/tenant answered ${response.status}`)
    forgetEmployeeChoices()
    forgetWarehouses()
    announceSession()
  }

  async function switchTo(tenantId: string, discard: boolean) {
    setSwitching(true)
    setError(null)
    try {
      await setSessionCompany(tenantId)
      // Work typed while the request was in flight has not been asked about.
      if (!discard && hasUnsavedChanges()) setAsking({ to: tenantId, switched: true })
      else location.reload()
    } catch (cause: unknown) {
      setError({
        said:
          cause instanceof ForbiddenError
            ? 'shell.company.switchForbidden'
            : cause instanceof SessionChanged
              ? 'shell.company.switchSessionChanged'
              : 'shell.company.switchFailed',
      })
      setSwitching(false)
    }
  }

  function leave({ to, switched }: { to: string; switched: boolean }) {
    setAsking(null)
    setStuck(false)
    if (switched) location.reload()
    else void switchTo(to, true)
  }

  async function stay(switched: boolean) {
    if (switched && user.tenantId) {
      setStuck(false)
      try {
        await setSessionCompany(user.tenantId)
      } catch {
        // The question stays up: closing it would leave this form over the other company's session.
        setStuck(true)
        return
      }
    }

    setAsking(null)
    setSwitching(false)
  }

  if (error) {
    return (
      <span role="alert" className="error">
        {'said' in error ? intl.formatMessage(message(error.said)) : reasonOf(error.cause)}
      </span>
    )
  }
  if (tenants.length <= 1) return null

  const current = tenants.find((tenant) => tenant.tenantId === user.tenantId)

  function choose(keys: Selection) {
    if (keys === 'all') return
    const [next] = keys
    if (typeof next !== 'string' || next === user.tenantId) return
    if (hasUnsavedChanges()) setAsking({ to: next, switched: false })
    else void switchTo(next, false)
  }

  return (
    <>
      {asking && (
        <LeaveDialog
          problem={stuck ? intl.formatMessage(message('shell.company.switchBackFailed')) : undefined}
          onLeave={() => {
            discardKept()
            leave(asking)
          }}
          onStay={() => void stay(asking.switched)}
        />
      )}
      <MenuTrigger>
        <Button
          className="company"
          isDisabled={switching}
          aria-label={intl.formatMessage(message('shell.company'), { name: current?.name ?? '' })}
        >
          <span className="company-name">{current?.name}</span>
          <ChevronUpDown />
        </Button>
        <Popover className="menu-popover" placement="bottom start">
          <Menu
            className="menu"
            items={tenants}
            selectionMode="single"
            disallowEmptySelection
            selectedKeys={user.tenantId ? [user.tenantId] : []}
            onSelectionChange={choose}
          >
            {(tenant) => (
              <MenuItem id={tenant.tenantId} className="menu-item" textValue={tenant.name}>
                {tenant.name}
              </MenuItem>
            )}
          </Menu>
        </Popover>
      </MenuTrigger>
    </>
  )
}
