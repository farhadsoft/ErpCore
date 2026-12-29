import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { DocumentDialog } from '../documents/DocumentDialog'
import { foldSearch } from '../documents/foldSearch'
import { LookupField } from '../documents/LookupField'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { useUnsavedChanges } from '../unsaved'
import { ACCOUNT_TYPES, createAccount, listAccounts, updateAccount, type Account, type AccountType } from './api'
import { EmptyState, Skeleton } from '../components/states'
import { ReadFailure } from './ReadFailure'
import { useWindowState } from '../components/windowContext'
import { useFormValidation } from '../components/formValidation'

const TYPE_KEYS: Record<AccountType, MessageKey> = {
  asset: 'accounts.type.asset',
  liability: 'accounts.type.liability',
  equity: 'accounts.type.equity',
  revenue: 'accounts.type.revenue',
  expense: 'accounts.type.expense',
}

/** The field a refused account names, and what to say about it: the server sends one code for all of them. */
const FIELD_REFUSALS: Partial<Record<string, MessageKey>> = {
  '/code': 'accounts.refused.code',
  '/name': 'accounts.refused.name',
  '/type': 'accounts.refused.type',
  '/parentCode': 'accounts.refused.parent',
}

type Loaded = { attempt: number; accounts: Account[]; failure: unknown }

/**
 * The chart of accounts: list, add, rename and deactivate, on the three endpoints the ledger has. Nothing is checked here
 * that the server checks; its refusal is said in the app language, with what was typed. Which account each posting role uses is not set on this screen.
 */
export function ChartOfAccounts() {
  const intl = useIntl()
  // Without it the host refuses every save, so neither way into the dialog is offered.
  const canManage = can(useAuth().user, 'ledger.manage')
  const [attempt, setAttempt] = useState(0)
  const { visit } = useWindowState()
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  // `null`: no dialog. `'new'`: adding. An account: editing it.
  const [editing, setEditing] = useState<Account | 'new' | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    listAccounts(abort.signal).then(
      (accounts) => !abort.signal.aborted && setLoaded({ attempt, accounts, failure: null }),
      (failure: unknown) => !abort.signal.aborted && setLoaded({ attempt, accounts: [], failure }),
    )
    return () => abort.abort()
  }, [attempt, visit])

  // The rows stay while the chart is read again after a save; only the first answer and a retry show "loading".
  const loading = loaded === null || loaded.attempt !== attempt
  const failure = loading ? null : loaded.failure
  const accounts = loaded?.accounts ?? []
  const ready = loaded !== null && loaded.failure === null
  const missing = intl.formatMessage(message('sales.missing'))
  const createLabel = `+ ${intl.formatMessage(message('journal.action.create'))}`

  return (
    <section className="records journal accounts" aria-busy={loading}>
      <div className="journal-heading">
        <h2>{intl.formatMessage(message('nav.item.accounts'))}</h2>
      </div>
      {ready && canManage && (
        <div className="journal-toolbar">
          <button type="button" className="journal-button primary" onClick={() => setEditing('new')}>
            {createLabel}
          </button>
        </div>
      )}

      <ReadFailure failure={failure} failedKey="accounts.failed" onRetry={() => setAttempt(attempt + 1)} />
      {loading && <Skeleton />}

      {accounts.length > 0 && (
        <table>
          <thead>
            <tr>
              <th>{intl.formatMessage(message('accounts.code'))}</th>
              <th>{intl.formatMessage(message('accounts.name'))}</th>
              <th>{intl.formatMessage(message('accounts.type'))}</th>
              <th>{intl.formatMessage(message('accounts.parent'))}</th>
              <th>{intl.formatMessage(message('accounts.status'))}</th>
            </tr>
          </thead>
          <tbody>
            {accounts.map((account) => (
              <tr key={account.code}>
                <td>
                  {canManage ? (
                    <button type="button" className="journal-number" onClick={() => setEditing(account)}>
                      {account.code}
                    </button>
                  ) : (
                    account.code
                  )}
                </td>
                <td>{account.name}</td>
                <td>{intl.formatMessage(message(TYPE_KEYS[account.type]))}</td>
                <td>{account.parentCode ?? missing}</td>
                <td>{intl.formatMessage(message(account.isActive ? 'accounts.active' : 'accounts.inactive'))}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {ready && accounts.length === 0 && <EmptyState title={intl.formatMessage(message('accounts.empty'))} />}

      {editing !== null && (
        <AccountDialog
          account={editing === 'new' ? null : editing}
          accounts={accounts}
          onClose={() => setEditing(null)}
          onSaved={() => {
            setEditing(null)
            setAttempt((previous) => previous + 1)
          }}
        />
      )}
    </section>
  )
}

/** An account as the parent field shows it: code and name. */
function parentName(accounts: Account[], code: string): string {
  const found = accounts.find((option) => option.code === code)
  return found ? `${found.code} ${found.name}` : code
}

/** Adds an account, or renames and (de)activates one: the code, type and parent of an existing account never change. */
function AccountDialog({
  account,
  accounts,
  onClose,
  onSaved,
}: {
  account: Account | null
  accounts: Account[]
  onClose: () => void
  onSaved: () => void
}) {
  const intl = useIntl()
  const validation = useFormValidation()
  const reasonOf = useReason()
  const [code, setCode] = useState(account?.code ?? '')
  const [name, setName] = useState(account?.name ?? '')
  const [type, setType] = useState<AccountType>(account?.type ?? 'asset')
  const [parent, setParent] = useState(account?.parentCode ?? '')
  // What is typed in the parent box while no account is chosen.
  const [parentText, setParentText] = useState('')
  const [active, setActive] = useState(account?.isActive ?? true)
  const [busy, setBusy] = useState(false)
  const [refusal, setRefusal] = useState<{ text: string; fields: string[] } | null>(null)

  // The parent is picked from the chart already on screen, by code or name.
  const searchParents = useCallback(
    async (query: string) => {
      const wanted = foldSearch(query.trim())
      return accounts
        .filter((option) => foldSearch(`${option.code} ${option.name}`).includes(wanted))
        .map((option) => ({ id: option.code, label: parentName(accounts, option.code), cells: [option.code, option.name] }))
    },
    [accounts],
  )

  useUnsavedChanges(
    account
      ? name !== account.name || active !== account.isActive
      : code !== '' || name !== '' || parent !== '' || parentText !== '' || type !== 'asset',
  )

  async function save(event: FormEvent) {
    event.preventDefault()
    setRefusal(null)
    // The parent cannot be changed afterwards, so text that chose no account must not be saved as "no parent".
    if (!account && parent === '' && parentText.trim() !== '') {
      setRefusal({ text: intl.formatMessage(message('accounts.parentNotChosen')), fields: ['/parentCode'] })
      return
    }
    setBusy(true)
    try {
      if (account) await updateAccount(account.code, { name, isActive: active })
      else await createAccount({ code: code.trim(), name, type, parentCode: parent || null })
      onSaved()
    } catch (cause) {
      setRefusal(refused(cause))
      setBusy(false)
    }
  }

  function refused(cause: unknown): { text: string; fields: string[] } {
    if (cause instanceof ForbiddenError) return { text: intl.formatMessage(message('accounts.forbiddenChange')), fields: [] }
    if (!(cause instanceof ProblemError)) return { text: reasonOf(cause), fields: [] }
    if (cause.code === 'ledger.code_taken') {
      const typed = code.trim()
      // The chart on screen may be older than the account that took the code.
      const holder = accounts.find((option) => option.code === typed)
      const text = intl.formatMessage(message('accounts.refused.codeTaken'), {
        code: typed,
        hasName: holder ? 'yes' : 'no',
        name: holder?.name,
      })
      return { text, fields: ['/code'] }
    }
    const fields = Object.keys(cause.errors)
    const known = cause.code === 'ledger.account_invalid' ? fields.map((field) => FIELD_REFUSALS[field]).find(Boolean) : undefined
    return { text: known ? intl.formatMessage(message(known), { code: parent }) : reasonOf(cause), fields }
  }

  const invalid = (field: string) => (refusal?.fields.includes(field) ? true : undefined)
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <DocumentDialog title={label(account ? 'accounts.edit' : 'accounts.new')} onClose={onClose}>
      <form className="account-form" {...validation.form((event) => void save(event))}>
        {validation.alert}
        <label>
          {label('accounts.code')}
          <input
            type="text"
            required
            maxLength={20}
            autoFocus={!account}
            readOnly={account !== null}
            aria-invalid={invalid('/code')}
            value={code}
            onChange={(event) => setCode(event.target.value)}
          />
        </label>
        <label>
          {label('accounts.name')}
          <input
            type="text"
            required
            maxLength={200}
            autoFocus={account !== null}
            aria-invalid={invalid('/name')}
            value={name}
            onChange={(event) => setName(event.target.value)}
          />
        </label>
        <label>
          {label('accounts.type')}
          {account ? (
            <input type="text" readOnly value={label(TYPE_KEYS[account.type])} />
          ) : (
            <select aria-invalid={invalid('/type')} value={type} onChange={(event) => setType(event.target.value as AccountType)}>
              {ACCOUNT_TYPES.map((value) => (
                <option key={value} value={value}>
                  {label(TYPE_KEYS[value])}
                </option>
              ))}
            </select>
          )}
        </label>
        <label>
          {label('accounts.parent')}
          {account ? (
            <input type="text" readOnly value={account.parentCode ?? label('sales.missing')} />
          ) : (
            <LookupField
              ariaLabel={label('accounts.parent')}
              value={parent}
              label={parentName(accounts, parent)}
              columns={[label('accounts.code'), label('accounts.name')]}
              search={searchParents}
              inputProps={{ placeholder: label('accounts.noParent'), 'aria-invalid': invalid('/parentCode') }}
              onChange={setParent}
              onQueryChange={setParentText}
            />
          )}
        </label>
        {account && (
          <label className="account-active">
            <input type="checkbox" checked={active} onChange={(event) => setActive(event.target.checked)} />
            {label('accounts.active')}
          </label>
        )}
        {account?.isActive && !active && <p className="muted">{label('accounts.deactivateWarning')}</p>}
        {refusal && (
          <p role="alert" className="error">
            {refusal.text}
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button" disabled={busy}>
            {label('settings.save')}
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {label('journal.confirm.cancel')}
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
