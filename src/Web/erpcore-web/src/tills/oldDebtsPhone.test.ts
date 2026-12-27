import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { mediaBlock } from '../testingCss'

// jsdom applies no media queries, so the phone rule is read from the stylesheet.
const phone = mediaBlock(
  readFileSync(fileURLToPath(new URL(['..', 'styles', 'phone.css'].join('/'), import.meta.url)), 'utf8'),
)

describe('paying and undoing on a phone', () => {
  it('draws every window’s answers and the receipts list’s buttons a finger high', () => {
    expect(phone).toMatch(/\.modal-actions button,\s*\.payments-journal \.list-toolbar \.journal-button\s*\{\s*min-height: 44px;/)
  })
})
