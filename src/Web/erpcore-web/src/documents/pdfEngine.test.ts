// @vitest-environment node
import { expect, it, vi } from 'vitest'
import { drawPdf } from './pdfEngine'

/** The worker's end of the line when its file never arrived: it takes messages and answers none. */
const started = vi.hoisted(() => [] as { onerror: null | (() => void); terminated: boolean }[])

vi.mock('pdfjs-dist/legacy/build/pdf.worker.min.mjs?worker', () => ({
  default: class {
    onerror: null | (() => void) = null
    terminated = false
    constructor() {
      started.push(this)
    }
    postMessage() {}
    addEventListener() {}
    removeEventListener() {}
    terminate() {
      this.terminated = true
    }
  },
}))

it('gives up, and lets the worker go, when the worker does not start', async () => {
  const drawn = drawPdf(new Blob(['%PDF-1.7']), {} as HTMLElement, new AbortController().signal)
  const outcome = expect(drawn).rejects.toThrow('The PDF worker did not start.')
  await vi.waitFor(() => expect(started[0]?.onerror).toBeTruthy())

  started[0].onerror!()

  await outcome
  expect(started[0].terminated).toBe(true)
})
