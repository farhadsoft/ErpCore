import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

/*
 * ERPCO-888: a new sale's line is on the first screen, at 1280x720 and on a phone. jsdom applies no stylesheet and has no
 * layout, so the rules that make the room are read from the files.
 */

const read = (name: string) => readFileSync(`${process.cwd()}/src/styles/${name}`, 'utf8')

describe('the first screen of a new sale', () => {
  it('puts three header boxes to a row on a desktop of 1280px', () => {
    expect(read('components.css')).toMatch(/\.document-fields\.invoice-header \{\s*grid-template-columns: repeat\(auto-fit, minmax\(min\(280px, 100%\), 1fr\)\);/)
  })

  it('keeps two to a row on a phone, whose sheet comes later', () => {
    expect(read('phone.css')).toMatch(/\.document-fields\.invoice-header \{[^}]*grid-template-columns: repeat\(2, minmax\(0, 1fr\)\);/)
    const order = read('../index.css')
    expect(order.indexOf('components.css')).toBeLessThan(order.indexOf('phone.css'))
  })

  it('puts the VAT note and the line buttons under the line on a phone', () => {
    const phone = read('phone.css')
    expect(phone).toMatch(/\.sale-lines,\s*\.sale-lines \.line-panel \{\s*display: flex;\s*flex-direction: column;/)
    expect(phone).toMatch(/\.sale-lines > \.state-locked,\s*\.sale-lines \.line-toolbar \{\s*order: 1;/)
  })

  it('folds the header of an open phone sale into one row and keeps the price lock only for a screen reader', () => {
    const phone = read('phone.css')
    expect(phone).toMatch(/\.invoice-header\[data-head-folded\] > :is\(\[data-field='date'\], \[data-field='warehouse'\], \[data-field='saleDate'\], \[data-field='priceList'\]\) \{\s*display: none;/)
    expect(phone).toMatch(/\.sale-lines \.price-lock \{\s*position: absolute;[^}]*clip-path: inset\(50%\);/)
  })
})
