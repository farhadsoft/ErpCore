import { getDocument, PDFWorker } from 'pdfjs-dist/legacy/build/pdf.mjs'
import PdfWorkerThread from 'pdfjs-dist/legacy/build/pdf.worker.min.mjs?worker'

/*
 * The only file that knows pdf.js. It is imported when a PDF is first shown, never at start (GH #895). The "legacy" build is the one
 * for older phones. The worker is our own bundle from our own server, and the server's PDFs carry their fonts, so nothing is
 * fetched from anywhere else.
 */

/** Pixels across a page: sharp when zoomed and on paper; a long document takes less, so that a phone's memory holds it. */
const pageWidth = (pages: number) => (pages > 6 ? 1240 : 1785)

/** Draws every page of `pdf` as a canvas at the end of `into`. */
export async function drawPdf(pdf: Blob, into: HTMLElement, signal: AbortSignal): Promise<void> {
  const data = new Uint8Array(await pdf.arrayBuffer())
  if (signal.aborted) return
  const port = new PdfWorkerThread()
  // A worker that cannot start answers nothing, and pdf.js would wait for it for good.
  const broken = new Promise<never>((_, reject) => {
    port.onerror = () => reject(new Error('The PDF worker did not start.'))
  })
  const worker = PDFWorker.create({ port })
  const task = getDocument({ data, worker })
  try {
    const document = await Promise.race([task.promise, broken])
    for (let number = 1; number <= document.numPages && !signal.aborted; number++) {
      const page = await document.getPage(number)
      const viewport = page.getViewport({ scale: pageWidth(document.numPages) / page.getViewport({ scale: 1 }).width })
      const canvas = window.document.createElement('canvas')
      canvas.width = Math.round(viewport.width)
      canvas.height = Math.round(viewport.height)
      await page.render({ canvas, viewport }).promise
      if (!signal.aborted) into.append(canvas)
    }
  } finally {
    // A dead worker never answers destroy() either.
    await Promise.race([task.destroy(), broken]).catch(() => {})
    worker.destroy()
    port.terminate()
  }
}
