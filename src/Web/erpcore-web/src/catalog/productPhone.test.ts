import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { mediaBlock } from '../testingCss'

/*
 * GH #967: a product is named with its code in grey; on a phone the code of a document line takes its own line, and the stock
 * table of the "Entries and movements" window becomes blocks. jsdom applies no media query, so the rules are read from the stylesheets.
 */

// The path goes through a variable: Vite rewrites a literal `new URL(…, import.meta.url)` into an asset address.
const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')

describe('the product on screen', () => {
  const phone = mediaBlock(read('../styles/phone.css'))

  it('greys the code', () => {
    expect(read('../styles/components.css')).toMatch(/\.product-code\s*\{[^}]*color: var\(--ink-3\);/)
  })

  it.each([
    ['gives the code of a document line its own line', /\.document \.document-lines\[data-cards\] \.product-code\s*\{\s*display: block;/],
    ['stacks the cells of a stock movement', /\.movements\.stock-movements tbody td\s*\{[^}]*display: block;/],
    ['puts the product first', /\.movements\.stock-movements tbody td\[data-card='title'\]\s*\{[^}]*order: -1;/],
    ['puts its code under it', /\.movements\.stock-movements \.product-code\s*\{\s*display: block;/],
    ['names each figure', /\.movements\.stock-movements tbody td\[data-label\]::before\s*\{[^}]*content: attr\(data-label\) ': ';/],
  ])('%s', (_, rule) => {
    expect(phone).toMatch(rule)
  })
})
