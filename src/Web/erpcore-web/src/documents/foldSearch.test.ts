import { describe, expect, it } from 'vitest'
import { foldCase, foldSearch } from './foldSearch'

describe('the text as a search compares it (decision 179)', () => {
  it.each([
    ['Şəfəq', 'sefeq'],
    ['MUĞAN', 'mugan'],
    ['ıİIƏəŞşÇçÖöÜüĞğ', 'iiieessccoouugg'],
    // A letter and a separate accent compose to one letter first.
    ['S\u0327o\u0308g\u0306u\u0308l', 'sogul'],
    ['Łódź', 'łódź'],
  ])('reads %s as %s', (typed, folded) => {
    expect(foldSearch(typed)).toBe(folded)
  })

  it('keeps the letters of Azerbaijani where only the case is folded', () => {
    expect(foldCase('ŞƏKİ Qızıl')).toBe('şəki qizil')
  })
})
