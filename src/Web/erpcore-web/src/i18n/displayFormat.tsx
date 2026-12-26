import { createContext, useContext, useMemo, type CSSProperties, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { formatMoneyParts, type DisplayFormat, type ShownFormat } from './format'
import { message } from './locale'
import { presetOf } from './presets'

/**
 * The company's display format (ADR-0012). `null` means the company saved none, so each user sees the preset of their own
 * language. `companyFormat.tsx` loads it from `GET /company/display-format`.
 */
const CompanyFormatContext = createContext<DisplayFormat | null>(null)

/** The company's time zone; `undefined` until it is read, and screens then print the browser's clock. */
export const CompanyZoneContext = createContext<string | undefined>(undefined)

type DisplayFormatProviderProps = {
  companyFormat: DisplayFormat | null
  children: ReactNode
}

/** Gives every screen below it the company's saved format; changing the prop re-renders them all, with no reload. */
export function DisplayFormatProvider({ companyFormat, children }: DisplayFormatProviderProps) {
  return <CompanyFormatContext.Provider value={companyFormat}>{children}</CompanyFormatContext.Provider>
}

/**
 * The format a screen prints in: the company's saved setting, else the preset of the current UI language. A screen never picks a
 * layout itself; it passes this to the functions of `format.ts`. Without a provider (a test rendering one page) it is the preset.
 * The company's time zone comes with it, for the instants.
 */
export function useDisplayFormat(): ShownFormat {
  const company = useContext(CompanyFormatContext)
  const timeZone = useContext(CompanyZoneContext)
  const { locale } = useIntl()
  return useMemo(() => ({ ...(company ?? presetOf(locale)), timeZone }), [company, locale, timeZone])
}

/** Visually hidden, still read by a screen reader. */
const hidden: CSSProperties = {
  position: 'absolute',
  width: 1,
  height: 1,
  padding: 0,
  margin: -1,
  overflow: 'hidden',
  clip: 'rect(0, 0, 0, 0)',
  whiteSpace: 'nowrap',
  border: 0,
}

type MoneyTextProps = {
  amount: string
  currency: string
}

/**
 * A money amount in the current display format. A negative shown in parentheses carries a visually hidden "minus", because a
 * screen reader does not read `(…)` as negative.
 */
export function MoneyText({ amount, currency }: MoneyTextProps) {
  const format = useDisplayFormat()
  const intl = useIntl()
  const { parts, hiddenMinus } = formatMoneyParts(amount, currency, format)
  const text = parts.map((part) => part.value).join('')
  if (!hiddenMinus) return <>{text}</>
  return (
    <>
      <span style={hidden}>{intl.formatMessage(message('format.minus'))} </span>
      <span>{text}</span>
    </>
  )
}
