import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'

/**
 * GH #771: the browser's own "Please fill in this field." bubble speaks the browser's language, not the app's. A form with a
 * control the browser validates (`required`, `pattern`, `min`, `max`, `minLength`, a typed email) must be `noValidate` and use
 * `useFormValidation`, which says it in the app's language. This keeps a new form from bringing the bubble back.
 *
 * It checks per file, not per form: one `noValidate` or `useFormValidation` anywhere in a file passes every form in that file. It
 * guards against forgetting the whole thing, not against a second form added to a file that already has one. */
function sources(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name)
    if (statSync(path).isDirectory()) return sources(path)
    return /\.tsx$/.test(name) && !/\.test\.tsx$/.test(name) ? [path] : []
  })
}

const CHECKED = /\brequired\b(?!=\{(?:false|field\.required)\})|\bpattern=|\bminLength=|\btype="email"/

describe('forms with browser-validated controls', () => {
  it('all use the app-language validation', () => {
    const offenders = sources(join(process.cwd(), 'src'))
      .filter((path) => !path.endsWith('formValidation.tsx'))
      .map((path) => ({ path, text: readFileSync(path, 'utf8') }))
      .filter(({ text }) => /<form\b/.test(text) && CHECKED.test(text.replace(/\/\*[\s\S]*?\*\/|\/\/.*$/gm, '')))
      .filter(({ text }) => !text.includes('useFormValidation') && !/\bnoValidate\b/.test(text))
      .map(({ path }) => path.replace(`${process.cwd()}/`, ''))
    expect(offenders).toEqual([])
  })
})
