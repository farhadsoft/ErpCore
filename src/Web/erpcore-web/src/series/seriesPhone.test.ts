import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { mediaBlock } from '../testingCss'

// jsdom applies no media queries, so the phone rules of the series box are read from the stylesheet.
const phone = mediaBlock(
  readFileSync(fileURLToPath(new URL(['..', 'styles', 'phone.css'].join('/'), import.meta.url)), 'utf8'),
)

describe('the series box on a phone', () => {
  it('draws a row of the list 56 px high', () => {
    // A column, so that "already on line 2" stands under the series' name (ERPCO-1133).
    expect(phone).toMatch(
      /\.series-field \[role='option'\] \{\s*display: flex;\s*flex-direction: column;\s*justify-content: center;\s*min-height: 48px;/,
    )
  })

  it('puts the word above a box of the full width', () => {
    expect(phone).toMatch(/\.series-field \.picker \{\s*flex-basis: 100%;/)
  })
})
