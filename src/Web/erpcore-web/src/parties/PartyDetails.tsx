import { useEffect, useId, useState, type KeyboardEvent } from 'react'
import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { CheckIcon } from '../components/icons'
import { OffLines, useOffLines } from '../components/OffToolbar'
import { SoonButton } from '../components/Soon'
import { useWindowState } from '../components/windowContext'
import { message, type MessageKey } from '../i18n/locale'
import { onRowKey } from '../journal/rowKeys'
import { useWindowUnsaved } from '../unsaved'
import { ADDRESS_KINDS, deleteChild, getParty, grantRole, saveChild, type Address, type AddressKind, type Contact, type PartyDetail, type PartyRole } from './api'
import { ChildDialog, TextField, formOptional, formText } from './ChildDialog'
import { useRefusalText } from './useRefusalText'

type Editing = { child: 'addresses'; row?: Address } | { child: 'contacts'; row?: Contact }
type Removing = { child: 'addresses' | 'contacts'; id: string; name: string }

const oneLine = (address: Address) =>
  [address.line1, address.line2, `${address.postalCode} ${address.city}`, address.country].filter(Boolean).join(', ')

/**
 * The missing role, the address book and the contact persons of a customer or a supplier. They are saved one by one, apart from the
 * record form above. A role counts a new version of the party, so `onRoleAdded` reads the record again. Each table's buttons act
 * on its chosen row. A card that has a toolbar passes `roleSlot`, and the role button goes there.
 * With `readOnly` (a member without the write right) no button or key changes anything.
 */
export function PartyDetails({
  partyId,
  country,
  onRoleAdded,
  roleSlot,
  readOnly = false,
}: {
  partyId: string
  country: string
  onRoleAdded?: () => void
  /** Where the role button goes; null while the card's toolbar is not on the page yet. */
  roleSlot?: HTMLElement | null
  readOnly?: boolean
}) {
  const intl = useIntl()
  const unsavedHere = useWindowUnsaved()
  const { visit } = useWindowState()
  const refusalText = useRefusalText()
  const addressTitle = useId()
  const contactTitle = useId()
  const [party, setParty] = useState<PartyDetail | null>(null)
  const [loadFailed, setLoadFailed] = useState<{ cause: unknown } | null>(null)
  const [editing, setEditing] = useState<Editing | null>(null)
  const [removing, setRemoving] = useState<Removing | null>(null)
  const [refused, setRefused] = useState<{ cause: unknown } | null>(null)
  const [busy, setBusy] = useState(false)
  const [granting, setGranting] = useState<{ role: PartyRole; unsaved: boolean } | null>(null)
  const [granted, setGranted] = useState<PartyRole | null>(null)
  const [chosenAddress, setChosenAddress] = useState<string | null>(null)
  const [chosenContact, setChosenContact] = useState<string | null>(null)
  const [watchAddressBar, addressLines] = useOffLines()
  const [watchContactBar, contactLines] = useOffLines()

  useEffect(() => {
    const controller = new AbortController()
    getParty(partyId, controller.signal).then(
      (loaded) => {
        if (controller.signal.aborted) return
        setLoadFailed(null)
        setParty(loaded)
      },
      (cause: unknown) => {
        if (!controller.signal.aborted) setLoadFailed({ cause })
      },
    )
    return () => controller.abort()
    // `visit`: the party read again when its card's window is shown again.
  }, [partyId, visit])

  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  /** Reads the party again. Nothing else can be changed meanwhile, so the older answer cannot cover a newer save. */
  async function reread() {
    setBusy(true)
    try {
      setParty(await getParty(partyId))
      setLoadFailed(null)
    } catch (cause) {
      setLoadFailed({ cause })
    } finally {
      setBusy(false)
    }
  }

  const readFailure = loadFailed && (
    <>
      <p role="alert" className="error">
        {refusalText(loadFailed.cause)}
      </p>
      <button type="button" className="journal-button" disabled={busy} onClick={() => void reread()}>
        {t('parties.retry')}
      </button>
    </>
  )

  if (!party) return readFailure || <p>{t('parties.loading')}</p>

  function open(next: Editing) {
    setRefused(null)
    setEditing(next)
  }

  /** A change answers with the party as it is now stored, so an earlier failed read is no longer news. */
  function show(next: PartyDetail) {
    setParty(next)
    setLoadFailed(null)
  }

  function saved(next: PartyDetail) {
    show(next)
    setEditing(null)
  }

  async function remove({ child, id }: Removing) {
    setRemoving(null)
    setRefused(null)
    setBusy(true)
    try {
      show(await deleteChild(partyId, child, id))
    } catch (cause) {
      setRefused({ cause })
      // Someone else may have removed it: show what is stored now.
      await reread()
    } finally {
      setBusy(false)
    }
  }

  async function grant(role: PartyRole) {
    setGranting(null)
    setRefused(null)
    setBusy(true)
    try {
      show(await grantRole(partyId, role))
      setGranted(role)
      onRoleAdded?.()
    } catch (cause) {
      setRefused({ cause })
    } finally {
      setBusy(false)
    }
  }

  const missing: PartyRole | null =
    party.isCustomer && party.isSupplier === false ? 'supplier' : party.isSupplier && party.isCustomer === false ? 'customer' : null

  const selectedAddress = party.addresses.find((row) => row.id === chosenAddress)
  const selectedContact = party.contacts.find((row) => row.id === chosenContact)
  const address = editing?.child === 'addresses' ? editing.row : undefined
  const contact = editing?.child === 'contacts' ? editing.row : undefined

  /** The buttons of one table, which also answer its keys: Ins adds, F2 edits and Del removes the chosen row. */
  function panel(add: () => void, addName: string, why: string, chosen: { name: string; edit: () => void; removal: Removing } | null) {
    const edit = chosen && !busy ? chosen.edit : null
    const remove = chosen && !busy ? () => setRemoving(chosen.removal) : null
    const run: Record<string, (() => void) | null> = { Insert: busy ? null : add, F2: edit, Delete: remove }
    // While busy the buttons are simply disabled: there is nothing for the member to do.
    const off = !chosen && !busy

    return {
      onKeyDown: (event: KeyboardEvent) => {
        if (readOnly) return
        if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return
        const action = run[event.key]
        if (action) {
          event.preventDefault()
          action()
          return
        }
        // An off button says why when its key is pressed (GH #820).
        const off = event.currentTarget.querySelector<HTMLElement>(`[data-off-reason][aria-keyshortcuts="${event.key}"]`)
        if (!off || event.repeat) return
        event.preventDefault()
        off.click()
      },
      buttons: (
        <>
          <button type="button" className="journal-button" disabled={busy} aria-label={addName} aria-keyshortcuts="Insert" onClick={add}>
            {t('parties.add')}
            <kbd aria-hidden="true" data-key="Ins" />
          </button>
          {off ? (
            <>
              <SoonButton className="journal-button" reason={why} shortcut="F2">
                {t('parties.edit')}
                <kbd aria-hidden="true">F2</kbd>
              </SoonButton>
              <SoonButton className="journal-button" reason={why} shortcut="Delete">
                {t('parties.delete')}
                <kbd aria-hidden="true">Del</kbd>
              </SoonButton>
            </>
          ) : (
            <>
              <button
                type="button"
                className="journal-button"
                disabled={!edit}
                aria-label={chosen ? t('parties.editNamed', { name: chosen.name }) : undefined}
                aria-keyshortcuts="F2"
                onClick={() => edit?.()}
              >
                {t('parties.edit')}
                <kbd aria-hidden="true" data-key="F2" />
              </button>
              <button
                type="button"
                className="journal-button"
                disabled={!remove}
                aria-label={chosen ? t('parties.deleteNamed', { name: chosen.name }) : undefined}
                aria-keyshortcuts="Delete"
                onClick={() => remove?.()}
              >
                {t('parties.delete')}
                <kbd aria-hidden="true" data-key="Del" />
              </button>
            </>
          )}
        </>
      ),
    }
  }

  /** What a row does: a click or the focus chooses it, a double click or Enter edits it. */
  const row = (selected: boolean, choose: () => void, edit: () => void) => ({
    tabIndex: 0,
    className: selected ? 'selected' : undefined,
    'aria-current': selected ? ('true' as const) : undefined,
    onClick: choose,
    onFocus: choose,
    onDoubleClick: () => !busy && !readOnly && edit(),
    onKeyDown: (event: KeyboardEvent<HTMLTableRowElement>) => onRowKey(event, () => !busy && !readOnly && edit(), choose),
  })

  const addresses = panel(
    () => open({ child: 'addresses' }),
    t('parties.address.add'),
    t(party.addresses.length ? 'journal.reason.select' : 'parties.address.addFirst'),
    selectedAddress
      ? {
          name: oneLine(selectedAddress),
          edit: () => open({ child: 'addresses', row: selectedAddress }),
          removal: { child: 'addresses', id: selectedAddress.id, name: oneLine(selectedAddress) },
        }
      : null,
  )
  const contacts = panel(
    () => open({ child: 'contacts' }),
    t('parties.contact.add'),
    t(party.contacts.length ? 'journal.reason.select' : 'parties.contact.addFirst'),
    selectedContact
      ? {
          name: selectedContact.name,
          edit: () => open({ child: 'contacts', row: selectedContact }),
          removal: { child: 'contacts', id: selectedContact.id, name: selectedContact.name },
        }
      : null,
  )

  const roleButton = missing && !readOnly && (
    <button type="button" className="journal-button" disabled={busy} onClick={() => setGranting({ role: missing, unsaved: unsavedHere() })}>
      {t(`parties.role.add.${missing}`)}
    </button>
  )

  return (
    <>
      {refused && (
        <p role="alert" className="error">
          {refusalText(refused.cause)}
        </p>
      )}
      {readFailure}
      {granted && <p role="status">{t(`parties.role.added.${granted}`)}</p>}
      {roleSlot === undefined ? roleButton && <div className="toolbar">{roleButton}</div> : roleSlot && createPortal(roleButton, roleSlot)}

      <div className="party-tables">
        <section className="party-panel" aria-labelledby={addressTitle} onKeyDown={addresses.onKeyDown}>
          <div className="party-panel-bar" ref={watchAddressBar}>
            <h3 id={addressTitle}>{t('parties.addresses')}</h3>
            <span className="muted">({party.addresses.length})</span>
            {!readOnly && addresses.buttons}
          </div>
          {party.addresses.length === 0 ? (
            <p className="muted">{t('parties.addresses.empty')}</p>
          ) : (
            <div className="records">
              <table className="journal-table" aria-labelledby={addressTitle}>
                <thead>
                  <tr>
                    <th>{t('parties.kind')}</th>
                    <th>{t('parties.address')}</th>
                    <th>{t('parties.city')}</th>
                    <th>{t('parties.countryShort')}</th>
                    <th>{t('parties.primary')}</th>
                  </tr>
                </thead>
                <tbody>
                  {party.addresses.map((item) => (
                    <tr
                      key={item.id}
                      {...row(item.id === chosenAddress, () => setChosenAddress(item.id), () => open({ child: 'addresses', row: item }))}
                    >
                      <td>{t(`parties.kind.${item.kind}`)}</td>
                      <td>{[item.line1, item.line2].filter(Boolean).join(', ')}</td>
                      <td>{`${item.postalCode} ${item.city}`.trim()}</td>
                      <td>{item.country}</td>
                      <td>
                        {item.isPrimary && (
                          <span className="primary-mark">
                            <CheckIcon />
                            {t('parties.primary.yes')}
                          </span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {addressLines.length > 0 && <OffLines lines={addressLines} />}
        </section>

        <section className="party-panel" aria-labelledby={contactTitle} onKeyDown={contacts.onKeyDown}>
          <div className="party-panel-bar" ref={watchContactBar}>
            <h3 id={contactTitle}>{t('parties.contacts')}</h3>
            <span className="muted">({party.contacts.length})</span>
            {!readOnly && contacts.buttons}
          </div>
          {party.contacts.length === 0 ? (
            <p className="muted">{t('parties.contacts.empty')}</p>
          ) : (
            <div className="records">
              <table className="journal-table" aria-labelledby={contactTitle}>
                <thead>
                  <tr>
                    <th>{t('parties.name')}</th>
                    <th>{t('parties.position')}</th>
                    <th>{t('parties.email')}</th>
                    <th>{t('parties.phone')}</th>
                  </tr>
                </thead>
                <tbody>
                  {party.contacts.map((item) => (
                    <tr
                      key={item.id}
                      {...row(item.id === chosenContact, () => setChosenContact(item.id), () => open({ child: 'contacts', row: item }))}
                    >
                      <td>{item.name}</td>
                      <td>{item.role}</td>
                      <td>{item.email}</td>
                      <td>{item.phone}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {contactLines.length > 0 && <OffLines lines={contactLines} />}
        </section>
      </div>

      {editing?.child === 'addresses' && (
        <ChildDialog
          title={t(address ? 'parties.address.edit' : 'parties.address.new')}
          onClose={() => setEditing(null)}
          onSaved={saved}
          save={(form) =>
            saveChild(partyId, 'addresses', address?.id, {
              kind: formText(form, 'kind') as AddressKind,
              line1: formText(form, 'line1'),
              line2: formOptional(form, 'line2'),
              city: formText(form, 'city'),
              postalCode: formText(form, 'postalCode'),
              country: formText(form, 'country'),
              isPrimary: form.get('isPrimary') !== null,
            })
          }
        >
          {(errors) => (
            <>
              <div className="field">
                <label htmlFor="address-kind">{t('parties.kind')}</label>
                <select id="address-kind" name="kind" defaultValue={address?.kind ?? 'registered'}>
                  {ADDRESS_KINDS.map((kind) => (
                    <option key={kind} value={kind}>
                      {t(`parties.kind.${kind}`)}
                    </option>
                  ))}
                </select>
              </div>
              <TextField name="line1" label={t('parties.line1')} errors={errors} required maxLength={200} defaultValue={address?.line1} />
              <TextField name="line2" label={t('parties.line2')} errors={errors} maxLength={200} defaultValue={address?.line2 ?? ''} />
              <TextField name="city" label={t('parties.city')} errors={errors} required maxLength={100} defaultValue={address?.city} />
              <TextField name="postalCode" label={t('parties.postalCode')} errors={errors} required maxLength={20} defaultValue={address?.postalCode} />
              <TextField name="country" label={t('parties.country')} errors={errors} required maxLength={2} autoCapitalize="characters" defaultValue={address?.country ?? country} />
              <div className="field field-inline">
                <input type="checkbox" id="address-primary" name="isPrimary" defaultChecked={address?.isPrimary} />
                <label htmlFor="address-primary">{t('parties.primary.field')}</label>
              </div>
            </>
          )}
        </ChildDialog>
      )}

      {editing?.child === 'contacts' && (
        <ChildDialog
          title={t(contact ? 'parties.contact.edit' : 'parties.contact.new')}
          onClose={() => setEditing(null)}
          onSaved={saved}
          save={(form) =>
            saveChild(partyId, 'contacts', contact?.id, {
              name: formText(form, 'name'),
              role: formOptional(form, 'role'),
              email: formOptional(form, 'email'),
              phone: formOptional(form, 'phone'),
            })
          }
        >
          {(errors) => (
            <>
              <TextField name="name" label={t('parties.name')} errors={errors} required maxLength={200} defaultValue={contact?.name} />
              <TextField name="role" label={t('parties.position')} errors={errors} maxLength={100} defaultValue={contact?.role ?? ''} />
              <TextField name="email" label={t('parties.email')} errors={errors} inputMode="email" maxLength={254} defaultValue={contact?.email ?? ''} />
              <TextField name="phone" label={t('parties.phone')} errors={errors} inputMode="tel" maxLength={32} defaultValue={contact?.phone ?? ''} />
            </>
          )}
        </ChildDialog>
      )}

      {granting && (
        <ConfirmDialog
          title={t(`parties.role.confirm.${granting.role}`)}
          message={[t('parties.role.permanent'), granting.unsaved && t('parties.role.unsaved')].filter(Boolean).join(' ')}
          confirmLabel={t(`parties.role.add.${granting.role}`)}
          cancelLabel={t('journal.confirm.cancel')}
          onConfirm={() => void grant(granting.role)}
          onCancel={() => setGranting(null)}
        />
      )}

      {removing && (
        <ConfirmDialog
          title={t('parties.delete.title', { name: removing.name })}
          confirmLabel={t('parties.delete')}
          cancelLabel={t('journal.confirm.cancel')}
          onConfirm={() => void remove(removing)}
          onCancel={() => setRemoving(null)}
        />
      )}
    </>
  )
}
