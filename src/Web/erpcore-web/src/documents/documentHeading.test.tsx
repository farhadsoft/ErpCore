import { readFileSync } from 'node:fs'
import { render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it } from 'vitest'
import { DocumentHeading } from './DocumentChrome'

/**
 * A document's title and date are one run of text (GH #924, #988): side by side as two boxes, a long title wrapped inside its
 * own box and left ", 23.12.2026" standing alone, its comma detached.
 */
describe('the title line of a document', () => {
  const style = document.createElement('style')
  afterEach(() => style.remove())

  it('flows the date after the last word of the title', () => {
    style.textContent = readFileSync(`${process.cwd()}/src/styles/components.css`, 'utf8')
    document.head.append(style)
    render(
      <IntlProvider locale="en" messages={{}}>
        <DocumentHeading title="Stock count IV/2026/0001" date="23.12.2026" unsaved={false} />
      </IntlProvider>,
    )

    const title = screen.getByRole('heading', { level: 2 })
    const line = title.parentElement as HTMLElement

    expect(getComputedStyle(line).display).toBe('block')
    expect(getComputedStyle(title).display).toBe('inline')
    // no space before the comma, so the line can never break between the last word and it
    expect(line.textContent).toBe('Stock count IV/2026/0001, 23.12.2026')
  })
})
