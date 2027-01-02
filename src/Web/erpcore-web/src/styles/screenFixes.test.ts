import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

/*
 * UI Designer's looks of 26 Dec at the pilot screens and at goods on the way. jsdom applies no stylesheet, so the rules are read
 * from the files.
 */

const read = (name: string) => readFileSync(`${process.cwd()}/src/styles/${name}`, 'utf8')

/** Everything inside a stylesheet's `@media` blocks that the query names. */
function within(css: string, query: RegExp): string {
  let inside = ''
  for (const at of css.matchAll(query)) {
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

/** The blocks for a narrow screen: a rule outside them must not satisfy a phone test. */
const narrow = (css: string) => within(css, /@media[^{]*(?:max-width: 600px|width <= 40rem)[^{]*\{/g)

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

/* UI Designer's look of 28 Dec at "Xərc yaz" (GH #1646): `.dialog-body fieldset { margin: 0 }` outweighed the group's own margin. */
it('keeps a gap under the choice buttons of a dialog, against the zeroed margin of a fieldset there', () => {
  expect(read('dialog.css')).toMatch(/\.dialog-body \.expense-articles \{[^}]*margin-block-end: var\(--space-3\);/)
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

/* Review of #1893: the advances' button lay over the one that saves the debts. */
it('holds only the buttons of the old debts at the foot of a phone, not those of the old advances', () => {
  const phone = narrow(read('phone.css'))
  expect(phone).toMatch(/\.journal \.opening-debts:not\(\.opening-advances\) :is\([^)]*\)\s*\{[^}]*position: fixed;/)
  expect(phone).not.toMatch(/\.opening-debts :is\(\.opening-debt-add/)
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

  it('keeps a heading of the day total with its table, and the two lines for the count together', () => {
    expect(paper).toMatch(/\.day-print h2 \{[^}]*break-after: avoid;/)
    expect(paper).toMatch(/\.print-day-count \{[^}]*break-inside: avoid;/)
  })
})

/* UI Designer's look at "New worker" (ERPCO-782): the two boxes were the browser's own, 21px high. */
it('draws the boxes of the new worker as the boxes of the other windows', () => {
  expect(read('admin.css')).toMatch(
    /\.worker-form input:not\(\[type='checkbox'\], \[type='radio'\]\) \{[^}]*min-block-size: var\(--control\);[^}]*border: 1px solid var\(--field\);/,
  )
  expect(read('admin.css')).toMatch(/\.worker-form input\[aria-invalid='true'\] \{[^}]*border-color: var\(--error\);/)
})

/* UI Designer's look at the cashier's day total and the sales list (ERPCO-758). */
describe('the day total of one shop after the look of 28 Dec', () => {
  const components = read('components.css')

  it.each([
    ['keeps the mark of a payment and its word on one line', /\.journal \.journal-table td \.paid-line-mark \{[^}]*display: inline-flex;[^}]*flex-wrap: nowrap;[^}]*white-space: nowrap;/],
    ['gives the sentence about another date its own line', /\.day-shop-till:has\(> \.day-note\) \{[^}]*flex-basis: 100%;/],
    ['sets the next heading apart', /\.day-total \.day-shop \+ \.day-heading \{[^}]*margin-block-start: var\(--space-3\);/],
  ])('%s', (_, rule) => {
    expect(components).toMatch(rule)
  })

  it.each([
    ['names the big figure of an unpaid card', /\.day-unpaid\[data-cards\] tbody td\[data-card='amount'\]::before \{[^}]*content: attr\(data-label\) ' ';/],
    ['gives the payment button the whole card and 44px', /\.day-unpaid td > button\.journal-button \{[^}]*inline-size: 100%;[^}]*min-block-size: 44px;/],
  ])('%s', (_, rule) => {
    expect(narrow(components)).toMatch(rule)
  })
})

describe('the duplicated article after the look of 28 Dec (ERPCO-786)', () => {
  const components = read('components.css')

  it.each([
    ['puts each product that carries an article on its own line', /\.article-holders,\s*\.article-holders > span \{[^}]*display: block;/],
    ['starts a long link that wraps at the left', /\.article-holders \.link-button \{[^}]*text-align: start;/],
    ['keeps the warning triangle off the text', /:is\(\.import-warning, \.import-warned\) \.ico \{[^}]*margin-inline-end: var\(--space-2\);/],
  ])('%s', (_, rule) => {
    expect(components).toMatch(rule)
  })

  it('sets the products apart on a phone', () => {
    expect(narrow(components)).toMatch(/\.article-holders > span \{[^}]*padding-block: var\(--space-1\);/)
  })
})

/*
 * ERPCO-881: the list under a product field had only fixed columns for price and stock, so on a phone the name got no width
 * and stood one letter a line. jsdom lays nothing out: every column set the list has on a wide screen must have its phone rule.
 */
describe('the product list under a field on a phone', () => {
  const columns = /([^{}]*\[role='option'\][^{}]*)\{[^}]*grid-template-columns: ([^;]+);/g
  const selectors = (css: string) =>
    [...css.matchAll(columns)].flatMap(([, list, template]) =>
      list
        .split(',')
        .map((selector) => selector.replace(/\/\*[\s\S]*?\*\//g, '').trim())
        .filter((selector) => selector.includes('.picker-pop') && selector.includes("[role='option']"))
        .map((selector) => ({ selector, template })),
    )
  const phone = selectors(narrow(read('phone.css')))

  it.each(selectors(read('components.css').replace(/@media[^{]*\{/g, '')).filter(({ selector }) => selector.includes('.with-')))(
    'gives `$selector` no fixed column, so the name has the width of the list',
    ({ selector }) => {
      const rule = phone.find((other) => other.selector === selector)

      expect(rule?.template).toBeDefined()
      expect(rule?.template).not.toMatch(/\d(rem|px)/)
    },
  )

  it.each(['with-price', 'with-stock'])('gives the name a line of its own in the choice window that is `%s`', (table) => {
    expect(narrow(read('phone.css'))).toMatch(new RegExp(`table\\.${table} tbody td\\.selection-name\\s*\\{[^}]*flex: 1 1 100%;`))
  })

  it('puts the name first, on the whole width, and the price and the stock under it', () => {
    expect(narrow(read('phone.css'))).toMatch(/grid-template-areas:\s*'name name name name'\s*'code unit \. price'\s*'stock stock stock more';/)
    expect(narrow(read('phone.css'))).toMatch(/\[role='option'\] > :nth-child\(2\)\s*\{[^}]*grid-area: name;/)
    expect(narrow(read('phone.css'))).toMatch(/\.picker-pop\.with-price \.picker-head,[^{]*\{[^}]*display: none;/)
  })
})

/* ERPCO-1048: the company and print time of a report and of month end are for the paper, and the link to settings is not. */
it('prints the heading only on paper, and month end without its link to settings', () => {
  const components = read('components.css')
  const paper = within(components, /@media print\s*\{/g)

  expect(components).toMatch(/^\.page-print-head\s*\{\s*display: none;/m)
  expect(paper).toMatch(/\.page-print-head\s*\{\s*display: block;/)
  expect(paper).toMatch(/\.month-end-state \.link-button\s*\{\s*display: none;/)
})

/* ERPCO-1040: `.home-link` is full width and comes later in the file, so the way back in the checklist bar needs the stronger rule. */
it('keeps the way back in the checklist bar to the width of its words', () => {
  expect(read('components.css')).toMatch(/\.start-bar-row \.start-bar-back\s*\{[^}]*width: auto;/)
})

/* ERPCO-1068: the question about the balance column was inside a box that scrolled, out of sight at 1280x720. */
it('gives the table of which column is which no scroll of its own', () => {
  expect(read('components.css')).toMatch(/^\.import-rows\.column-match\s*\{\s*max-height: none;\s*\}/m)
})
