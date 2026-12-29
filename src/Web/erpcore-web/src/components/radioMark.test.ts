import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'

/* GH #818: a radio button draws no border, so a refused choice needs its own red mark. jsdom draws nothing: the rule is read. */

// The path goes through a variable: Vite rewrites a literal `new URL(…, import.meta.url)` into an asset address.
const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')

describe('a refused radio choice', () => {
  it('has a red ring on its buttons, whether the form or the server refused it', () => {
    expect(read('../index.css')).toMatch(
      /\.field-radios:is\(\[aria-invalid='true'\], :has\(\[aria-invalid='true'\]\)\) input\[type='radio'\]\s*\{[^}]*box-shadow: 0 0 0 2px var\(--error\);/,
    )
  })
})
