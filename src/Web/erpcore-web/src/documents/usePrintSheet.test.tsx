import { render, screen } from '@testing-library/react'
import { useLayoutEffect } from 'react'
import { expect, it } from 'vitest'
import { usePrintSheet } from './usePrintSheet'

function Paper() {
  return usePrintSheet().printedAt && <output />
}

/** Prints as soon as the page has drawn the document: before any effect that waits for a quiet moment. */
function PrintedAtOnce() {
  useLayoutEffect(() => {
    window.dispatchEvent(new Event('beforeprint'))
  }, [])
  return <Paper />
}

it('gives the sheet to a print that comes the moment the document is on the screen', () => {
  render(<PrintedAtOnce />)

  expect(screen.queryByRole('status')).not.toBeNull()
})
