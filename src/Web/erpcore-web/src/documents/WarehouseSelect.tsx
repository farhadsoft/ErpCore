import { useCallback, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited, ownWarehouses } from '../auth/session'
import type { SelectionRow } from '../components/SelectionDialog'
import { message } from '../i18n/locale'
import { createWarehouse, listWarehouses, type WarehouseName } from '../sales/api'
import { foldSearch } from './foldSearch'
import { LookupField, type LookupInputProps } from './LookupField'
import { useFormValidation } from '../components/formValidation'

const rowOf = (warehouse: WarehouseName): SelectionRow => ({
  id: warehouse.id,
  label: warehouse.name,
  cells: [warehouse.code ?? '', warehouse.name],
})

/** The warehouse of a document. Warehouses are not a metadata entity: they come from the inventory's own list. */
export function WarehouseSelect({
  ariaLabel,
  value,
  label,
  disabled,
  activeOnly,
  anyWarehouse,
  onChange,
  inputProps,
}: {
  ariaLabel: string
  value: string
  label: string
  disabled?: boolean
  /** Offers only warehouses that stock can move in: the server refuses an inactive one. */
  activeOnly?: boolean
  /** A transfer's destination: a member limited to some shops may send goods to any of them (GH #620). */
  anyWarehouse?: boolean
  onChange: (id: string, label: string) => void
  inputProps?: LookupInputProps
}) {
  const intl = useIntl()
  const { user } = useAuth()
  // Without the right, or for a member limited to some shops, the server refuses a new warehouse (GH #919, GH #620).
  const mayCreate = can(user, 'inventory.write') && !isLimited(user)
  const search = useCallback(async (query: string) => {
    const wanted = foldSearch(query.trim())
    const list = await listWarehouses()
    return (anyWarehouse ? list : ownWarehouses(user, list))
      .filter((warehouse) => !activeOnly || warehouse.isActive !== false)
      .filter((warehouse) => foldSearch(`${warehouse.code ?? ''} ${warehouse.name}`).includes(wanted))
      .map(rowOf)
  }, [activeOnly, anyWarehouse, user])

  return (
    <LookupField
      ariaLabel={ariaLabel}
      value={value}
      label={label}
      disabled={disabled}
      onChange={onChange}
      inputProps={inputProps}
      columns={[intl.formatMessage(message('select.code')), intl.formatMessage(message('select.name'))]}
      search={search}
      createForm={
        mayCreate ? (onCreated) => <CreateWarehouse onCreated={(warehouse) => onCreated(rowOf(warehouse))} /> : undefined
      }
    />
  )
}

function CreateWarehouse({ onCreated }: { onCreated: (warehouse: WarehouseName) => void }) {
  const intl = useIntl()
  const validation = useFormValidation()
  const [code, setCode] = useState('')
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<string | null>(null)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setFailure(null)
    try {
      onCreated(await createWarehouse({ code, name, isActive: true }))
    } catch (cause) {
      setFailure(cause instanceof Error ? cause.message : String(cause))
      setBusy(false)
    }
  }

  return (
    <form {...validation.form((event) => void submit(event))}>
      {validation.alert}
      {failure && (
        <p role="alert" className="error">
          {failure}
        </p>
      )}
      <div className="field">
        <label>
          {intl.formatMessage(message('select.code'))} *
          <input type="text" required value={code} onChange={(event) => setCode(event.target.value)} />
        </label>
      </div>
      <div className="field">
        <label>
          {intl.formatMessage(message('select.name'))} *
          <input type="text" required value={name} onChange={(event) => setName(event.target.value)} />
        </label>
      </div>
      <button type="submit" className="journal-button" disabled={busy}>
        {intl.formatMessage(message('form.action.save'))}
      </button>
    </form>
  )
}
