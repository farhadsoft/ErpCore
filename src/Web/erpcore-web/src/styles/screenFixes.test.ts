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

/* UI Designer's look at the owner's money window on a phone (#1336): the phone's 40px minimum left the word at the top. */
it('keeps the word of a choice button in its middle when the button is taller than the word', () => {
  expect(read('dialog.css')).toMatch(/\.expense-articles label \{[^}]*box-sizing: border-box;[^}]*display: flex;[^}]*align-items: center;/)
})

/* UI Designer's look of 26 Dec at the screens on a computer (look-0111). */
describe('the order windows and tables after the look on a computer', () => {
  const components = read('components.css')

  it('gives the send and sell windows more room than other dialogs with a table', () => {
    expect(read('dialog.css')).toMatch(/\.modal\.modal-frame\.order-lines-window \{\s*width: min\(62rem, 100%\);\s*max-width: 100%;/)
  })

  it('greys a locked field: disabled or read-only, not one that only waits for a save', () => {
    const app = readFileSync(`${process.cwd()}/src/index.css`, 'utf8')

    expect(app).toMatch(/:is\(input, select, textarea\)\[disabled\],\s*:is\(input, textarea\)\[readonly\] \{\s*background: var\(--sunken\);/)
  })

  it.each([
    ['caps who entered an order', /\.order-list-member \{[^}]*max-inline-size: 7rem;[^}]*overflow-wrap: anywhere;/],
    ['caps the two email addresses of sales at an old price', /\.old-price-member \{[^}]*max-inline-size: 6rem;[^}]*overflow-wrap: anywhere;/],
    ['keeps room for the product of a file row', /\.opening-product \{[^}]*min-inline-size: 12rem;/],
    ['keeps room for the customer of an order', /\.order-list-customer \{[^}]*min-inline-size: 10rem;/],
    ['keeps room for a product sold at an old price', /\.old-price-product \{[^}]*min-inline-size: 8rem;/],
    ['keeps a number on one line there', /:has\(\.old-price-product\) \.journal-number \{[^}]*white-space: nowrap;/],
    ['keeps a series name and its mark whole', /\.opening-series :is\(strong, \.tag\) \{[^}]*display: inline-block;/],
  ])('%s', (_, rule) => {
    expect(components).toMatch(rule)
  })

  it('makes the order link under "Money on orders" 40px high on a phone', () => {
    expect(narrow(read('phone.css'))).toMatch(/\.order-amounts \[data-card='title'\] \.link-button \{[^}]*min-block-size: 40px;/)
  })
})

/* UI Designer's look of 27 Dec at the unpaid retail line on a phone: numbers 18px high, a thumb opened the neighbour. */
it('gives each unpaid retail invoice number a 40px target on a phone', () => {
  expect(narrow(read('states.css'))).toMatch(/\.unpaid-retail-links \.link-button \{[^}]*min-block-size: 40px;/)
})

describe("the screens after UI Designer's look through 0.1.12", () => {
  const phone = narrow(read('phone.css'))

  it.each([
    ['gives the warehouse of an invoice a row of its own', /\.invoice-header > :is\(\.field-wide, \.field-warehouse\)\s*\{[^}]*grid-column: 1 \/ -1;/],
    ['keeps the two dates side by side above it', /\.document-fields\.invoice-header\s*\{[^}]*grid-auto-flow: row dense;/],
    ['says what the date on a price history card is', /td:is\(\.payables-count, \.price-history-from\)::before\s*\{[^}]*content: attr\(data-label\)/],
  ])('%s on a phone', (_, rule) => {
    expect(phone).toMatch(rule)
  })

  it('keeps the two buttons of the payment window side by side: the Tab hint takes its own line', () => {
    expect(read('dialog.css')).toMatch(/\.retail-pay \.modal-actions \.dialog-hint\s*\{[^}]*flex-basis: 100%;/)
  })
})

/** Everything inside a stylesheet's `@media print` blocks. */
function onPaper(css: string): string {
  return css
    .split('@media print {')
    .slice(1)
    .map((rest) => rest.slice(0, rest.search(/^\}/m)))
    .join('')
}

describe('paper (ERPCO-772)', () => {
  const paper = onPaper(read('components.css'))

  it('has the grand total of a report once, at its end: a table foot is repeated on every page', () => {
    expect(paper).toMatch(/\.report-page \.report-paper tfoot \{[^}]*display: table-row-group;/)
  })

  it('has no filled band behind a total, and its figures are black', () => {
    const rule = paper.match(/\.report-page \.report-paper :is\(tr\.total, tfoot tr\) :is\(th, td\) \{([^}]*)\}/)?.[1]
    expect(rule).toContain('background: none !important;')
    expect(rule).toContain('color: black !important;')
    expect(paper).not.toContain('print-color-adjust: exact')
  })

  it("starts a product's code that wraps where the name starts", () => {
    expect(paper).toMatch(/\.print-sheet \.product-code \{[^}]*margin-inline-start: 0;/)
  })
})
