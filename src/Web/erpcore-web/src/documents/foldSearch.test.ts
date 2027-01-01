import { describe, expect, it } from 'vitest'
import { foldCase, foldSearch, matchesSearch } from './foldSearch'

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

describe('a list filtered on the screen (ERPCO-1020)', () => {
  it.each([
    ['Sement M400 50 kq', 'sement 50', true],
    ['Boya ağ 10 l', '10 AG', true],
    ['PPR boru 20 mm', '  boru   ppr ', true],
    ['Boya ağ 10 l', 'boya 20', false],
    ['Boya ağ 10 l', '', true],
  ])('takes %s for %s: %s', (text, typed, found) => {
    expect(matchesSearch(text, typed)).toBe(found)
  })
})
