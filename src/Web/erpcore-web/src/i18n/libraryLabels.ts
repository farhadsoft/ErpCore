import { LocalizedStringDictionary } from '@internationalized/string'

/**
 * The labels the UI library (react-aria) writes itself in a language it does not ship (GH #1693). It takes the app's language from the
 * `I18nProvider` in `LocaleProvider` and has its own words for en, pl and uk, but none for Azerbaijani, where it falls back to English.
 * It offers no way to add a language, so its dictionary lookup is answered here first.
 *
 * Only what the app's components show is listed: the hidden button that closes a popover, a menu or a dismissable window. A new library
 * component with labels of its own (a combo box, a date picker) adds them here.
 */
const az: Record<string, string> = {
  dismiss: 'Bağla',
}

const prototype = LocalizedStringDictionary.prototype
const shipped = prototype.getStringForLocale

prototype.getStringForLocale = function (this: LocalizedStringDictionary, key: string, locale: string) {
  const [language] = locale.split('-')
  return language === 'az' && Object.hasOwn(az, key) ? az[key] : shipped.call(this, key, locale)
}
