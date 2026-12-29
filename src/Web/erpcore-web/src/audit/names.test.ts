import { createIntl } from 'react-intl'
import { describe, expect, it } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import uk from '../locales/uk.json'
import pl from '../locales/pl.json'
import { recordTypeLabels, recordTypeName, storedRecordType } from './names'

const TYPES = Object.keys(en)
  .filter((key) => key.startsWith('audit.type.'))
  .map((key) => key.slice('audit.type.'.length))

describe('audit record type names (GH #585)', () => {
  // Two types under one label could not be told apart in the list, and the filter would ask for only one of them.
  it.each([
    ['en', en],
    ['az', az],
    ['uk', uk],
    ['pl', pl],
  ])('gives every record type its own label in %s, and finds it back by that label', (locale, messages) => {
    const intl = createIntl({ locale, messages })

    expect(new Set(recordTypeLabels(intl)).size).toBe(TYPES.length)
    expect(TYPES.map((type) => storedRecordType(intl, recordTypeName(intl, type)))).toEqual(TYPES)
  })

  it('finds a label typed without the letters of Azerbaijani (decision 179)', () => {
    const intl = createIntl({ locale: 'az', messages: az })

    expect(storedRecordType(intl, 'istifadeci')).toBe('AppUser')
    expect(storedRecordType(intl, 'Hesabin teyinati')).toBe('AccountRole')
  })

  it('has no English word left for the status columns in Azerbaijani', () => {
    for (const key of ['accounts.status', 'sales.column.status', 'members.column.status'] as const) {
      expect(az[key]).toBe(az['journal.column.status'])
    }
  })
})
