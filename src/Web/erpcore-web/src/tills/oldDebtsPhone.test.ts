import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { mediaBlock } from '../testingCss'

// jsdom applies no media queries, so the phone rule is read from the stylesheet.
const sheet = (name: string) => readFileSync(fileURLToPath(new URL(['..', 'styles', name].join('/'), import.meta.url)), 'utf8')
const phone = mediaBlock(sheet('phone.css'))

describe('paying and undoing on a phone', () => {
  it('draws every window’s answers and the receipts list’s buttons a finger high', () => {
    expect(phone).toMatch(/\.modal-actions button,\s*\.payments-journal \.list-toolbar \.journal-button\s*\{\s*min-height: 44px;/)
  })
})

describe('choosing another header row of a file (ERPCO-1083)', () => {
  it('keeps the column with the buttons and row numbers in place while the table scrolls sideways', () => {
    expect(sheet('components.css')).toMatch(/\.header-pick td:first-child\s*\{\s*position: sticky;\s*inset-inline-start: 0;\s*background: var\(--surface\);/)
  })
})
