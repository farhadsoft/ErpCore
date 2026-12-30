import { useEffect, useId, useState, type FormEvent, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, ownWarehouses } from '../auth/session'
import type { Problem } from '../components/formValidation'
import { useWindowState } from '../components/windowContext'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoneyParts } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getJson, type PriceList } from '../journal/api'
import { normalizeDecimal } from '../metadata/fields'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { OPENING_BALANCE_COUNTRIES } from './openingBalanceCountries'
import type { SellingPlan } from './sellingStart'
import { unitName } from './unitName'

/** What the server takes for a price, a quantity and a unit cost. */
const DECIMAL = /^\d{1,14}(\.\d{1,4})?$/
const TOO_FINE = /^\d+\.\d{5,}$/

type Company = { countryCode?: string; baseCurrency?: string }
type Loaded = { list: PriceList | null; warehouses: WarehouseName[]; currency: string }

/**
 * The block "For selling" of a new product's card (ERPCO-936): its selling price, how many there are and what one cost. Every
 * field may stay empty. The block only asks; the card writes the plan after the product (`writeSelling`).
 */
export function useSellingStart(on: boolean, initial: Record<string, unknown>) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const base = useId()
  const format = useDisplayFormat()
  const refusal = useRecordRefusal()
  const { user } = useAuth()
  const { visit } = useWindowState()
  const mayPrice = on && can(user, 'catalog.prices.post') && can(user, 'catalog.read')
  const mayStock = on && can(user, 'inventory.opening') && can(user, 'inventory.read')
  const offered = mayPrice || mayStock
  const payer = useVatPayerToday(offered)
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  const [failed, setFailed] = useState<{ cause: unknown } | null>(null)
  const [price, setPrice] = useState('')
  const [quantity, setQuantity] = useState('')
  const [unitCost, setUnitCost] = useState('')
  const [chosen, setChosen] = useState({ id: '', name: '' })
  // The form keeps its own fields: the block follows the two it depends on, from what the form started with.
  const [picked, setPicked] = useState<{ kind?: string; unit?: string }>({})
  const kind = picked.kind ?? initial.kind
  const unit = picked.unit ?? initial.unit

  useEffect(() => {
    if (!offered) return
    const abort = new AbortController()
    Promise.all([
      mayPrice ? getJson<PriceList[]>('/api/catalog/price-lists', abort.signal) : [],
      mayStock ? listWarehouses(abort.signal) : [],
      mayStock ? getJson<Company>('/api/identity/company', abort.signal) : ({} as Company),
    ]).then(
      ([lists, warehouses, company]) => {
        if (abort.signal.aborted) return
        // What the goods cost is kept in a list too; it is never what a buyer pays.
        const selling = lists.filter((list) => list.standardKind !== 'cost')
        const open = OPENING_BALANCE_COUNTRIES.includes(company.countryCode ?? '')
        setFailed(null)
        setLoaded({
          list: selling.find((list) => list.isDefault) ?? selling[0] ?? null,
          warehouses: open ? ownWarehouses(user, warehouses).filter((warehouse) => warehouse.isActive !== false) : [],
          currency: company.baseCurrency ?? '',
        })
      },
      (cause: unknown) => !abort.signal.aborted && setFailed({ cause }),
    )
    return () => abort.abort()
    // `visit`: a warehouse or a price list added in another window is here when this one is shown again.
  }, [offered, mayPrice, mayStock, user, visit])

  const list = loaded?.list ?? null
  const warehouses = loaded?.warehouses ?? []
  const stocked = kind === 'goods' && warehouses.length > 0
  const only = warehouses.length === 1 ? warehouses[0] : null
  const warehouse = only ? { id: only.id, name: only.name } : chosen
  const ids = { price: `${base}price`, quantity: `${base}quantity`, cost: `${base}cost`, warehouse: `${base}warehouse` }

  const sign = (currency: string) => formatMoneyParts('0', currency, format).parts.find((part) => part.type === 'currency')?.value ?? ''
  const withSign = (label: string, currency: string) => (currency ? `${label}, ${sign(currency)}` : label)
  const priceLabel = withSign(t('sell.price'), list?.currency ?? '')
  const perUnit = typeof unit === 'string' && unit !== '' ? unitName(intl, unit).toLocaleLowerCase(intl.locale) : ''
  const costLabel = withSign(perUnit ? t('sell.cost', { unit: perUnit }) : t('sell.cost.noUnit'), loaded?.currency ?? '')

  /** What is wrong with the figures, for the box over the form. */
  function checks(): Problem[] {
    const at = (id: string, label: string, problem: string): Problem[] => {
      const element = document.getElementById(id)
      return element ? [{ element, label, problem }] : []
    }
    const figure = (id: string, label: string, typed: string) => {
      const wire = normalizeDecimal(typed.trim())
      if (wire === '') return []
      if (TOO_FINE.test(wire)) return at(id, label, t('openingStock.note.decimals'))
      if (!DECIMAL.test(wire)) return at(id, label, t('record.decimal'))
      return /[1-9]/.test(wire) ? [] : at(id, label, t('openingStock.note.positive'))
    }
    const found = list ? figure(ids.price, priceLabel, price) : []
    if (!stocked) return found
    found.push(...figure(ids.quantity, t('sell.quantity'), quantity), ...figure(ids.cost, costLabel, unitCost))
    const counted = quantity.trim() !== ''
    const paid = unitCost.trim() !== ''
    if (counted && !paid) found.push(...at(ids.cost, costLabel, t('sell.together.cost')))
    if (paid && !counted) found.push(...at(ids.quantity, t('sell.quantity'), t('sell.together.quantity')))
    if ((counted || paid) && !warehouse.id) {
      found.push(...at(ids.warehouse, t('form.field.warehouse'), t('validation.required')).map((one) => ({ ...one, field: 'warehouse' })))
    }
    return found
  }

  /** What the checked form asks to write beside the product. */
  function plan(today: string): SellingPlan {
    const amount = normalizeDecimal(price.trim())
    return {
      today,
      ...(list && amount ? { price: { list, amount } } : {}),
      ...(stocked && quantity.trim()
        ? {
            stock: {
              warehouse,
              quantity: normalizeDecimal(quantity.trim()),
              unitCost: normalizeDecimal(unitCost.trim()),
              sourceKey: crypto.randomUUID(),
            },
          }
        : {}),
    }
  }

  const box = (id: string, label: string, value: string, set: (value: string) => void) => (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <input id={id} type="text" inputMode="decimal" autoComplete="off" value={value} onChange={(event) => set(event.target.value)} />
    </div>
  )

  let node: ReactNode = null
  if (failed && !loaded) {
    node = <p className="muted">{t('sell.failed', { reason: refusal.text(failed.cause) })}</p>
  } else if (list || stocked) {
    node = (
      <section className="sell-start" aria-labelledby={`${base}title`}>
        <h3 id={`${base}title`}>{t('sell.title')}</h3>
        {list && box(ids.price, priceLabel, price, setPrice)}
        {stocked && (
          <>
            <div className="sell-start-pair">
              {box(ids.quantity, t('sell.quantity'), quantity, setQuantity)}
              {box(ids.cost, costLabel, unitCost, setUnitCost)}
            </div>
            {only ? (
              <p>{t('sell.warehouse', { warehouse: only.name })}</p>
            ) : (
              <div className="field">
                <label htmlFor={ids.warehouse}>{t('form.field.warehouse')}</label>
                <WarehouseSelect
                  ariaLabel={t('form.field.warehouse')}
                  value={chosen.id}
                  label={chosen.name}
                  activeOnly
                  onChange={(id, name) => setChosen({ id, name })}
                  inputProps={{ id: ids.warehouse }}
                />
              </div>
            )}
          </>
        )}
        {payer !== false && <p>{t('sell.vat')}</p>}
      </section>
    )
  }

  return {
    offered,
    /** The price can be given here, so nothing has to be saved first. */
    pricedHere: list !== null,
    node,
    checks,
    plan,
    currency: loaded?.currency ?? '',
    /** Follows the form's own kind and unit. */
    follow(event: FormEvent<HTMLFormElement>) {
      const { target } = event
      if (!(target instanceof HTMLInputElement || target instanceof HTMLSelectElement)) return
      const { name, value } = target
      if (name === 'kind' || name === 'unit') setPicked((now) => ({ ...now, [name]: value }))
    },
  }
}
