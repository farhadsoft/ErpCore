import { describe, expect, it, vi } from 'vitest'
import { PRESETS, presetOf } from './presets'
import az from '../locales/az.json'
import en from '../locales/en.json'
import uk from '../locales/uk.json'
import pl from '../locales/pl.json'
import {
  LOCALE_NAMES,
  LOCALE_STORAGE_KEY,
  OFFERED_LOCALES,
  SUPPORTED_LOCALES,
  loadMessages,
  readStoredLocale,
  resolveLocale,
  storeLocale,
} from './locale'

describe('resolveLocale', () => {
  const cases: readonly [string | null, string | null, readonly string[], string][] = [
    ['az', 'en', [], 'az'],
    [null, 'az', [], 'az'],
    [null, null, ['az-AZ'], 'az'],
    [null, null, ['ru-RU', 'az-AZ'], 'az'],
    [null, null, [], 'en'],
    ['pl', 'az', ['ru'], 'az'],
    [null, 'pl', ['ru'], 'en'],
    ['AZ', null, [], 'az'],
    // Ukrainian has a catalog but is not offered yet (D5): neither a browser nor a stored value can land on it.
    [null, null, ['uk-UA'], 'en'],
    [null, null, ['uk-UA', 'az'], 'az'],
    ['uk', null, [], 'en'],
  ]

  for (const [user, company, browsers, expected] of cases) {
    it(`resolves user=${user}, company=${company}, browser=[${browsers}] to ${expected}`, () => {
      expect(resolveLocale(user, company, browsers)).toBe(expected)
    })
  }
})

describe('Azerbaijani invoice terms', () => {
  // The Tax Service's e-invoice guide calls the amount with VAT "Yekun məbləğ"; its "Cəmi" is the amount without VAT.
  it('names every total that includes VAT "yekun məbləğ"', () => {
    expect({
      'form.line.gross': az['form.line.gross'],
      'form.totals.gross': az['form.totals.gross'],
      'sales.column.total': az['sales.column.total'],
      'structure.gross': az['structure.gross'],
    }).toEqual({
      'form.line.gross': 'Yekun məbləğ',
      'form.totals.gross': 'Yekun məbləğ',
      'sales.column.total': 'Yekun məbləğ',
      'structure.gross': 'Qaimə üzrə yekun məbləğ',
    })
  })
})

describe('Azerbaijani posting word', () => {
  // The owner's decision of 24 Dec 2026: posting a document is "Təsdiqlə", a posted one "Təsdiqlənib". "Keçir" is still right
  // where something else is meant, such as moving goods to another warehouse: name that message's key here.
  const otherSense: readonly string[] = [
    // "inventarizasiya keçirilib": a stocktake was held, nothing was posted.
    'refusalFacts.inventory.cancel_counted_after',
    'refusal.inventory.cancel_counted_after',
  ]

  it('never says "keçir" for posting', () => {
    const stale = Object.entries(az).filter(([key, text]) => /keçir/i.test(text) && !otherSense.includes(key))
    expect(stale.map(([key]) => key)).toEqual([])
  })
})

describe('catalogs', () => {
  const catalogs: Record<string, Record<string, string>> = { az, uk, pl }

  for (const [name, catalog] of Object.entries(catalogs)) {
    it(`has exactly the English keys in ${name}, none of them empty`, () => {
      expect(Object.keys(catalog).sort()).toEqual(Object.keys(en).sort())
      for (const key of Object.keys(en)) {
        expect(catalog[key].trim(), `${name}: ${key}`).not.toBe('')
      }
    })

    it(`keeps every ICU placeholder of the English text in ${name}`, () => {
      const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort()
      for (const [key, text] of Object.entries(en)) {
        expect(placeholders(catalog[key]), `${name}: ${key}`).toEqual(placeholders(text))
      }
    })
  }

  it('ships a catalog for every supported locale, offers a subset, and names each language in itself', async () => {
    expect(SUPPORTED_LOCALES).toEqual(['en', 'az', 'uk', 'pl'])
    expect(OFFERED_LOCALES).toEqual(['en', 'az'])
    expect(LOCALE_NAMES).toEqual({ en: 'English', az: 'Azərbaycan dili', uk: 'Українська', pl: 'Polski' })
    for (const locale of SUPPORTED_LOCALES) {
      expect(Object.keys(await loadMessages(locale)).sort()).toEqual(Object.keys(en).sort())
    }
  })

  it('loads the Ukrainian catalog on demand', async () => {
    const messages = await loadMessages('uk')
    expect(messages['user.signOut']).toBe(uk['user.signOut'])
    expect(messages['user.signOut']).not.toBe(en['user.signOut'])
  })

  it('loads the Polish catalog on demand, and keeps it hidden', async () => {
    const messages = await loadMessages('pl')
    expect(messages['user.signOut']).toBe(pl['user.signOut'])
    expect(messages['user.signOut']).not.toBe(en['user.signOut'])
    // Offering Polish is a deliberate one-line change after a native review, never a side effect of shipping the catalog.
    expect(OFFERED_LOCALES).not.toContain('pl')
  })

  it('falls back to English for a message the locale does not translate', async () => {
    vi.resetModules()
    vi.doMock('../locales/az.json', () => ({ default: { 'update.reload': 'Yenilə' } }))

    try {
      // A static import cannot work here: the module graph must be re-evaluated after vi.doMock, so the mock is in place before
      // locale.ts binds its catalog loader.
      const { loadMessages: load } = await import('./locale')
      const messages = await load('az')
      expect(messages['update.reload']).toBe('Yenilə')
      expect(messages['update.available']).toBe(en['update.available'])
    } finally {
      vi.doUnmock('../locales/az.json')
      vi.resetModules()
    }
  })

  it('loads the Azerbaijani catalog on demand', async () => {
    const messages = await loadMessages('az')
    expect(messages['update.reload']).toBe(az['update.reload'])
  })
})

describe('stored language choice', () => {
  function storage(initial: Record<string, string> = {}): Storage {
    const items = new Map(Object.entries(initial))
    return {
      get length() {
        return items.size
      },
      clear: () => items.clear(),
      getItem: (key) => items.get(key) ?? null,
      key: (index) => [...items.keys()][index] ?? null,
      removeItem: (key) => void items.delete(key),
      setItem: (key, value) => void items.set(key, String(value)),
    }
  }

  it('round-trips an offered locale', () => {
    const store = storage()
    storeLocale('az', store)
    expect(store.getItem(LOCALE_STORAGE_KEY)).toBe('az')
    expect(readStoredLocale(store)).toBe('az')
  })

  it('ignores a stored value the app does not offer, and a storage that throws', () => {
    expect(readStoredLocale(storage({ [LOCALE_STORAGE_KEY]: 'uk' }))).toBeNull()
    expect(readStoredLocale(storage({ [LOCALE_STORAGE_KEY]: 'klingon' }))).toBeNull()
    expect(readStoredLocale(storage())).toBeNull()

    const broken = storage()
    broken.getItem = () => {
      throw new Error('denied')
    }
    broken.setItem = () => {
      throw new Error('quota')
    }
    expect(readStoredLocale(broken)).toBeNull()
    expect(() => storeLocale('az', broken)).not.toThrow()
  })
})

describe('presetOf', () => {
  it('gives az, uk and pl the comma-decimal preset and every other language the neutral one', () => {
    expect(presetOf('az')).toBe(PRESETS.az)
    expect(presetOf('az-AZ')).toBe(PRESETS.az)
    expect(presetOf('AZ')).toBe(PRESETS.az)
    expect(presetOf('uk-UA')).toBe(PRESETS.uk)
    expect(presetOf('en')).toBe(PRESETS.en)
    // A catalog never brings a layout of its own: a language without a preset prints the neutral one.
    expect(presetOf('pl-PL')).toBe(PRESETS.pl)
    expect(presetOf('de')).toBe(PRESETS.en)
  })
})

describe('presets cannot be changed by a screen', () => {
  it('freezes every preset to the last nested object, so editing a handed-out format throws', () => {
    for (const name of ['en', 'az', 'uk', 'pl'] as const) {
      const preset = PRESETS[name]
      expect(Object.isFrozen(preset)).toBe(true)
      for (const part of [preset.number, preset.money, preset.percent, preset.date]) expect(Object.isFrozen(part)).toBe(true)
      expect(() => {
        ;(presetOf(name).money as { decimals: unknown }).decimals = 0
      }).toThrow(TypeError)
    }
    expect(PRESETS.az.money.decimals).toBe('auto')
    expect(PRESETS.uk.money.decimals).toBe('auto')
    expect(PRESETS.pl.money.decimals).toBe('auto')
  })

  it('gives az and uk separate objects with the same layout, so one never aliases the other', () => {
    expect(PRESETS.az).not.toBe(PRESETS.uk)
    expect(PRESETS.az.money).not.toBe(PRESETS.uk.money)
    expect(PRESETS.az).toEqual(PRESETS.uk)
    expect(PRESETS.pl).not.toBe(PRESETS.uk)
    expect(PRESETS.pl).toEqual(PRESETS.uk)
  })
})
