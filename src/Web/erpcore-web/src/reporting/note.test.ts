import { describe, expect, it } from 'vitest'
import en from '../locales/en.json'
import type { MessageKey } from '../i18n/locale'
import { noteText } from './api'

const translate = (key: MessageKey) => en[key]

describe('noteText', () => {
  it('turns the unfiltered-reconciliation code into its sentence', () => {
    expect(noteText('reconciliation.unfiltered_only', translate)).toContain('unfiltered report only')
  })

  it('says nothing without a note, and shows an unknown code rather than hiding it', () => {
    expect(noteText(null, translate)).toBeNull()
    expect(noteText('reconciliation.future_code', translate)).toBe('reconciliation.future_code')
  })
})
