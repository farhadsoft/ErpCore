import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'

const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')

// jsdom applies no media query, so the rule and the two buttons it names are read from the sources.
describe('an empty journal on a phone has one create button', () => {
  it('hides the one under the message while the bar at the foot has a live one', () => {
    const phone = read('../styles/phone.css')
    expect(phone).toMatch(
      /\.records:has\(\.list-toolbar \.journal-button\.primary:not\(\[aria-disabled='true'\]\)\) \.state-create\s*\{\s*display: none;/,
    )
  })

  it.each(['./JournalView.tsx', '../components/RecordList.tsx'])('%s marks its empty-state button', (path) => {
    expect(read(path)).toContain('className="journal-button primary state-create"')
  })
})

describe('a catalogue card on a phone', () => {
  it('keeps room under its last panel for the Save bar, which sits inside the form', () => {
    expect(read('../styles/phone.css')).toMatch(/\.records\.product-card:has\(\.card-form \.journal-button\.primary\),/)
  })
})
