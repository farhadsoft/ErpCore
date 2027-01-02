import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'

/** The names of the units the server offers (UN/ECE Recommendation 20 codes, a box, a pack and a roll from Recommendation 21). */
const UNIT_NAMES: Readonly<Record<string, MessageKey>> = {
  C62: 'unit.C62',
  KGM: 'unit.KGM',
  GRM: 'unit.GRM',
  LTR: 'unit.LTR',
  MTR: 'unit.MTR',
  MTK: 'unit.MTK',
  HUR: 'unit.HUR',
  DAY: 'unit.DAY',
  SET: 'unit.SET',
  KMT: 'unit.KMT',
  XBX: 'unit.XBX',
  XPK: 'unit.XPK',
  XRO: 'unit.XRO',
}

/** The message key of a unit's name, or null for a code with no name here. */
export function unitNameKey(code: string): MessageKey | null {
  return Object.hasOwn(UNIT_NAMES, code) ? UNIT_NAMES[code] : null
}

/** What a unit is called on screen: its name in the current language, or the code itself when it has no name. */
export function unitName(intl: IntlShape, code: string): string {
  const key = unitNameKey(code)
  return key ? intl.formatMessage(message(key)) : code
}

/** The same unit in the few letters a narrow column of a printed sheet has room for, as the invoice writes it. */
export function shortUnitName(intl: IntlShape, code: string): string {
  return unitNameKey(code) ? intl.formatMessage(message(`unit.short.${code}` as MessageKey)) : code
}
