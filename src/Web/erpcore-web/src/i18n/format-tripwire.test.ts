import { readFileSync, readdirSync, statSync } from 'node:fs'
import { join, relative } from 'node:path'
import { describe, expect, it } from 'vitest'

/**
 * The tripwire (ADR-0012): number, money and date display come from the display format through `format.ts`, never from
 * the browser. Raw `Intl` number or date formatting, `toLocaleString`, `toLocaleDateString`, `toLocaleTimeString` and `.toFixed(`
 * are refused in UI code; tests may name them (this file does). Comments are scanned like code: a mention in shipped code would
 * read as permission.
 */
const root = `${process.cwd()}/src`
const forbidden = [/Intl\.NumberFormat/, /Intl\.DateTimeFormat/, /\.toLocaleString\(/, /\.toLocaleDateString\(/, /\.toLocaleTimeString\(/, /\.toFixed\(/]
const isTest = /\.(test|spec)\.tsx?$/

function walk(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name)
    return statSync(path).isDirectory() ? walk(path) : [path]
  })
}

describe('display formatting tripwire', () => {
  const files = walk(root).filter((path) => /\.tsx?$/.test(path) && !isTest.test(path))

  it('scans the UI code', () => {
    expect(files.length).toBeGreaterThan(20)
  })

  it('finds no raw Intl, toLocale* or toFixed in UI code', () => {
    const hits = files.flatMap((path) =>
      readFileSync(path, 'utf8')
        .split('\n')
        .flatMap((line, index) =>
          forbidden.some((pattern) => pattern.test(line)) ? [`${relative(root, path)}:${index + 1}: ${line.trim()}`] : [],
        ),
    )
    expect(hits).toEqual([])
  })
})
