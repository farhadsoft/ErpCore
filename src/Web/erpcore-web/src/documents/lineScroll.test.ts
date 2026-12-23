import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'

/*
 * GH #1003: a box that scrolls sideways also cuts downwards. The list under a product field ends below a short document, so the
 * document's own box must not scroll: the line table's box does, and only while no list is open in it. jsdom has no layout, so the
 * rules are read from the stylesheets; the pictures are in the pull request.
 */

// The path goes through a variable: Vite rewrites a literal `new URL(…, import.meta.url)` into an asset address.
const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')

describe('the list under a product field', () => {
  it('is not cut by the box of the document', () => {
    expect(read('../index.css')).toMatch(/\n\.records\.document \{\s*overflow-x: visible;\s*\}/)
  })

  it('leaves the sideways scroll to the box of the line table', () => {
    expect(read('../styles/components.css')).toMatch(/\n\.line-panel \{\s*overflow-x: auto;\s*\}/)
  })

  it('is not cut by that box while it is open', () => {
    expect(read('../styles/components.css')).toMatch(/\n\.line-panel:has\(\[role='listbox'\]\) \{\s*overflow-x: visible;\s*\}/)
  })
})
