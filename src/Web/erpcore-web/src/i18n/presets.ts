import type { DisplayFormat } from './format'

/**
 * The display-format presets (ADR-0012): starting values only. They fill the Admin's Formats form and are the format of a
 * company that has saved none, by the user's language. A saved setting is a full snapshot, so changing a preset here never alters a
 * company that saved one. This file is the one source of the presets.
 *
 * For 12480.00 AZN: en prints `AZN 12,480.00`, az and uk print `12 480,00 ₼` (the spaces are U+00A0, so an amount never wraps); pl prints
 * 12480.00 PLN as `12 480,00 zł`.
 */
export type PresetName = 'en' | 'az' | 'uk' | 'pl'

/** Freezes a preset and every object inside it, so a screen that edits the format it was handed cannot change a preset. */
function deepFreeze<T>(value: T): T {
  for (const child of Object.values(value as object)) if (child && typeof child === 'object') deepFreeze(child)
  return Object.freeze(value)
}

/** az, uk and pl share this layout; each gets its own copy, so the presets never alias. */
const commaDecimal = (): DisplayFormat => ({
  version: 1,
  number: { decimal: ',', group: '\u00a0' },
  money: { decimals: 'auto', currency: 'symbol', position: 'after', gap: 'space', negative: 'minus' },
  percent: { gap: 'none' },
  date: { pattern: 'dd.MM.yyyy', hours: 24 },
})

export const PRESETS: Readonly<Record<PresetName, DisplayFormat>> = deepFreeze({
  en: {
    version: 1,
    number: { decimal: '.', group: ',' },
    money: { decimals: 'auto', currency: 'code', position: 'before', gap: 'space', negative: 'minus' },
    percent: { gap: 'none' },
    date: { pattern: 'yyyy-MM-dd', hours: 24 },
  },
  az: commaDecimal(),
  uk: commaDecimal(),
  pl: commaDecimal(),
})

/**
 * The preset for a UI language tag (`az`, `az-AZ`, `uk-UA`, `pl-PL`). A language without a preset gets the neutral `en` one (ISO dates, the
 * ISO currency code before the amount): adding a catalog never brings a layout of its own by accident.
 */
export function presetOf(tag: string): DisplayFormat {
  const language = tag.toLowerCase().split('-')[0]
  return language === 'az' || language === 'uk' || language === 'pl' ? PRESETS[language] : PRESETS.en
}
