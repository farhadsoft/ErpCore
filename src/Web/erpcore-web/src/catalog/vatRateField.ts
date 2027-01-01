import { useEffect, useState } from 'react'
import type { DisplayFormat } from '../i18n/format'
import { formatPercent } from '../i18n/format'
import type { VatRate } from '../journal/api'
import { listVatRates } from '../settings/api'
import type { EntityDefinition, FieldDefinition } from '../metadata/types'

const VAT_RATE = 'vatRate'

/** The company's VAT rates for a product form: `null` while they load, `'failed'` when they could not be read. */
export function useVatRates(enabled: boolean): VatRate[] | 'failed' | null {
  const [rates, setRates] = useState<VatRate[] | 'failed' | null>(null)

  useEffect(() => {
    if (!enabled) return
    const controller = new AbortController()
    listVatRates(controller.signal).then(
      (loaded) => !controller.signal.aborted && setRates(loaded),
      () => !controller.signal.aborted && setRates('failed'),
    )
    return () => controller.abort()
  }, [enabled])

  return rates
}

/** The codes a product may be given today, as a file writes them. */
export function offeredRateCodes(rates: VatRate[], today: string): string[] {
  return rates.filter((rate) => offeredOn(rate, today)).map((rate) => rate.code)
}

/** The code a new product starts with: the company's standard rate, when that one is on. */
export function defaultVatRate(rates: VatRate[], today: string): string | undefined {
  return rates.find((rate) => offeredOn(rate, today) && rate.isDefault)?.code
}

/** Turned on and in force on `today`: the server refuses any other rate on a product (`catalog.vat_rate_invalid`, `_disabled`). */
const offeredOn = (rate: VatRate, today: string) =>
  rate.isEnabled && rate.validFrom <= today && (rate.validTo === null || rate.validTo >= today)

function rateLabel(rate: VatRate, format: DisplayFormat): string {
  const name = rate.label || rate.code
  const percent = formatPercent(String(rate.percent), format)
  // A name that already carries its percent ("ƏDV 18%") is not followed by it again.
  return name.includes(percent) || name.includes(`${rate.percent}%`) ? name : `${name} · ${percent}`
}

/** The definition for the product list of a company that pays no VAT: no rate is shown there. */
export function withoutVatRate(definition: EntityDefinition): EntityDefinition {
  return { ...definition, fields: definition.fields.filter((field) => field.name !== VAT_RATE) }
}

/** The definition for the product list: the `vatRate` column reads each rate's name, in force or not, never its code (GH #914). */
export function withVatRateNames(definition: EntityDefinition, rates: VatRate[], format: DisplayFormat): EntityDefinition {
  const options = rates.map((rate) => ({ value: rate.code, label: { en: rateLabel(rate, format) } }))
  const fields = definition.fields.map((field): FieldDefinition =>
    field.name === VAT_RATE && !field.archived ? { ...field, type: 'enum', maxLength: undefined, options } : field,
  )
  return { ...definition, fields }
}

/**
 * The definition with its `vatRate` text box turned into a choice over the company's enabled VAT rates, each read as its name and
 * percent. A rate that is turned off or not in force today is not offered. A product that already holds one keeps it, marked "not in force", so the old product
 * opens and saves as it is; a code the list does not know at all is shown as its code. A definition without the field (or with it
 * archived) is left as it is.
 */
export function withVatRateField(
  definition: EntityDefinition,
  rates: VatRate[],
  held: string | undefined,
  format: DisplayFormat,
  notInForceMark: string,
  today: string,
): EntityDefinition {
  const field = definition.fields.find((candidate) => candidate.name === VAT_RATE && !candidate.archived)
  if (!field) return definition

  // The server refuses a rate that is not in force today (`catalog.vat_rate_invalid`), so one that is not is not offered either.
  const offered = rates.filter((rate) => offeredOn(rate, today))
  const options = offered.map((rate) => ({ value: rate.code, label: { en: rateLabel(rate, format) } }))
  if (held && !options.some((option) => option.value === held)) {
    const known = rates.find((rate) => rate.code === held)
    options.push({ value: held, label: { en: known ? `${rateLabel(known, format)} (${notInForceMark})` : held } })
  }

  const choice: FieldDefinition = { ...field, type: 'enum', maxLength: undefined, options }
  return { ...definition, fields: definition.fields.map((candidate) => (candidate === field ? choice : candidate)) }
}
