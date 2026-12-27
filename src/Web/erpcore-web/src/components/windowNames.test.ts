import { createIntl } from 'react-intl'
import { describe, expect, it } from 'vitest'
import en from '../locales/en.json'
import { titledDocuments } from './windowNames'
import type { OpenWindow } from './windows'

const intl = createIntl({ locale: 'en', messages: en })

const draft = (key: string, party: string): OpenWindow => ({
  key,
  sectionId: 'sales',
  itemId: 'sales.invoices',
  document: { type: 'invoice', opening: { type: 'invoice', id: key }, id: key, opener: null, serial: 1, name: { party } },
})

describe('two windows that would read the same (decision 175)', () => {
  it('numbers the second and third draft of one customer, and no other', () => {
    const names = titledDocuments(intl, [draft('a', 'Acme'), draft('b', 'Beta'), draft('c', 'Acme'), draft('d', 'Acme')])
    expect([...names.values()].map(({ title }) => title)).toEqual([
      'Invoice: Acme',
      'Invoice: Beta',
      'Invoice: Acme 2',
      'Invoice: Acme 3',
    ])
    expect(names.get('c')?.tooltip).toBe('Invoice: Acme 2')
  })
})
