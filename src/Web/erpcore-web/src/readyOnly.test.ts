import { describe, expect, it } from 'vitest'
import az from './locales/az.json'
import en from './locales/en.json'
import pl from './locales/pl.json'
import uk from './locales/uk.json'

/* GH #883 (owner's choice A): what has no screen or action yet is hidden, so the app has no words for "coming soon". */
describe('no control says "coming soon"', () => {
  it.each([
    ['az', az, /tezliklə/i],
    ['en', en, /coming soon/i],
    ['uk', uk, /незабаром/i],
    ['pl', pl, /wkrótce/i],
  ])('%s has no such message', (_name, catalog, soon) => {
    expect(Object.entries(catalog).filter(([, text]) => soon.test(text))).toEqual([])
  })
})
