import { readdirSync, readFileSync } from 'node:fs'
import { join, relative } from 'node:path'
import { expect, test } from 'vitest'

// GH #53: the date a form or a report starts with is the company's today, which the server answers, not the device's or
// UTC's (`today.ts`).
const known: Record<string, number> = {}

// A helper or constant named for today; other ways of cutting a date out of the current instant are not caught.
const deviceToday = /function (?:todayIso|todayUtc|today)\b|const (?:todayIso|todayUtc|today) = (?:\(|new Date)/g

const root = join(process.cwd(), 'src')

function sources(folder: string): string[] {
  return readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name)
    if (entry.isDirectory()) return sources(path)
    return /\.tsx?$/.test(entry.name) && !/\.test\.tsx?$/.test(entry.name) ? [path] : []
  })
}

test('no new code makes a date of today in the browser', () => {
  const found: Record<string, number> = {}
  for (const path of sources(root)) {
    const count = readFileSync(path, 'utf8').match(deviceToday)?.length ?? 0
    if (count > 0) found[relative(root, path).replaceAll('\\', '/')] = count
  }
  expect(found).toEqual(known)
})
