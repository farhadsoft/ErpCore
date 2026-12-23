import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

/**
 * A refused field has a red border only if that rule comes after the plain input border: both weigh the same in the cascade, so
 * the later one wins. The imports of `index.css` come first in the built stylesheet, so the rule must stand in `index.css` itself.
 */
describe('the border of a refused field', () => {
  const css = readFileSync(`${process.cwd()}/src/index.css`, 'utf8')

  it('is written after the plain input border, so it wins', () => {
    const plain = css.indexOf('border: 1px solid var(--field)')
    const refused = css.search(/input\[aria-invalid='true'\],[^{]*\{\s*border-color: var\(--error\)/)

    expect(plain).toBeGreaterThan(-1)
    expect(refused).toBeGreaterThan(plain)
  })
})
