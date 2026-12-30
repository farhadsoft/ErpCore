import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'

/* GH #818: a radio button draws no border, so a refused choice needs its own red mark (an outline since GH #822). jsdom draws nothing: the rule is read. */

// The path goes through a variable: Vite rewrites a literal `new URL(…, import.meta.url)` into an asset address.
const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')

describe('a refused radio choice', () => {
  it('has a red outline around its choices, whether the form or the server refused it', () => {
    expect(read('../index.css')).toMatch(/\.field-radios:has\(\[aria-invalid='true'\]\) \.field-choices\s*\{[^}]*outline: 2px solid var\(--error\);/)
  })
})
