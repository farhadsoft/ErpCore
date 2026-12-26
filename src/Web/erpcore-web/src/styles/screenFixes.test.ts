import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

/*
 * UI Designer's looks of 26 Dec at the pilot screens and at goods on the way. jsdom applies no stylesheet, so the rules are read
 * from the files.
 */

const read = (name: string) => readFileSync(`${process.cwd()}/src/styles/${name}`, 'utf8')

/** Everything inside a stylesheet's `@media` blocks for a narrow screen: a rule outside them must not satisfy a phone test. */
function narrow(css: string): string {
  let inside = ''
  for (const at of css.matchAll(/@media[^{]*(?:max-width: 600px|width <= 40rem)[^{]*\{/g)) {
    const from = at.index + at[0].length
    let end = from
    for (let depth = 1; depth > 0; end++) {
      if (css[end] === '{') depth++
      else if (css[end] === '}') depth--
    }
    inside += css.slice(from, end - 1)
  }
  return inside
}

describe('the screens after the look of 26 Dec', () => {
  const components = read('components.css')

  it('gives a quantity box on a phone 44px: the selector outweighs the app-wide `input[type=…]` rule', () => {
    expect(narrow(components)).toMatch(/\.transfer-arrived input\[type='text'\][^{}]*\{[^}]*min-block-size: 44px;/)
  })

  it.each([
    ['writes a reason on a line of a transfer in amber, not in the error red', /\.field-note\.transfer-note\s*\{[^}]*color: var\(--amber\);/],
    ['writes what goes back in violet, not in the error red', /\.field-note\.transfer-back\s*\{[^}]*color: var\(--violet\);/],
    ['puts the word of a note over its box', /\.transfer-panel-note\s*\{[^}]*display: flex;[^}]*flex-direction: column;/],
  ])('%s', (_, rule) => {
    expect(components).toMatch(rule)
  })

  it.each([
    ['stacks each entry of the money on an order', /\.order-money-rows tbody tr\s*\{[^}]*display: grid;/],
    ['keeps its Reverse button on the card', /\.order-money-rows tbody td\.act\s*\{[^}]*grid-column: 2;/],
  ])('%s', (_, rule) => {
    expect(narrow(read('phone.css'))).toMatch(rule)
  })

  it('stacks each tax rate on a phone, two cells to a row, so the default is in sight', () => {
    const phone = narrow(read('admin.css'))

    expect(phone).toMatch(/\.vat-table\[data-cards\] tbody tr\s*\{[^}]*grid-template-columns: repeat\(2, minmax\(0, 1fr\)\);/)
    expect(phone).toMatch(/\.vat-table\[data-cards\] tbody td::before\s*\{[^}]*content: attr\(data-label\);/)
  })
})
