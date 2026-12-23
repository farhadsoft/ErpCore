import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { StrictMode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { PdfScreen } from './PdfScreen'
import { wrap } from './testing'

const drawPdf = vi.hoisted(() => vi.fn())
vi.mock('./pdfEngine', () => ({ drawPdf }))

const file = () => ({ blob: new Blob(['%PDF'], { type: 'application/pdf' }), fileName: 'INV-2026-000001.pdf' })

/** A phone that can (or cannot) hand a file to another app. */
function sharing(can: boolean, share: (data: ShareData) => Promise<void> = async () => undefined) {
  const spy = vi.fn(share)
  Object.assign(navigator, { share: spy, canShare: () => can })
  return spy
}

function show({ load = async () => file(), sendable = true, onClose = () => undefined as void } = {}) {
  return wrap(
    <StrictMode>
      <PdfScreen title="Qaimə INV/2026/000001" sendable={sendable} load={load} failureText={() => 'PDF yüklənmədi'} onClose={onClose} />
    </StrictMode>,
  )
}

const button = (name: string) => screen.getByRole('button', { name }) as HTMLButtonElement
const drawn = () => waitFor(() => expect(button('Çap').disabled).toBe(false))

beforeEach(() => {
  drawPdf.mockReset()
  drawPdf.mockImplementation(async (_blob: Blob, into: HTMLElement) => {
    into.append(document.createElement('canvas'))
  })
  sharing(true)
})

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  Reflect.deleteProperty(navigator, 'share')
  Reflect.deleteProperty(navigator, 'canShare')
  window.history.replaceState(null, '')
})

describe('a PDF shown over the whole app (GH #895)', () => {
  it('keeps the three buttons off while the file is on its way', () => {
    show({ load: () => new Promise(() => undefined) })

    expect(screen.getByRole('status').textContent).toBe('Yüklənir…')
    expect([button('Paylaş').disabled, button('Çap').disabled, button('Yüklə').disabled]).toEqual([true, true, true])
    expect(button('Bağla').disabled).toBe(false)
  })

  it('draws the pages and hands the held file to the phone, under the server name, without fetching again', async () => {
    const share = sharing(true)
    const load = vi.fn(async () => file())
    show({ load })
    await drawn()
    const fetched = load.mock.calls.length

    fireEvent.click(button('Paylaş'))
    const [{ files }] = share.mock.calls[0]
    expect([files![0].name, files![0].type]).toEqual(['INV-2026-000001.pdf', 'application/pdf'])
    expect(load.mock.calls.length).toBe(fetched)
    expect(document.querySelectorAll('.pdf-pages canvas')).toHaveLength(1)
  })

  it('prints the drawn pages', async () => {
    const print = vi.fn()
    vi.stubGlobal('print', print)
    show()
    await drawn()

    fireEvent.click(button('Çap'))
    expect(print).toHaveBeenCalledOnce()
    vi.unstubAllGlobals()
  })

  it('offers no sharing where the browser cannot share a file', async () => {
    sharing(false)
    show()
    await drawn()

    expect(screen.queryByRole('button', { name: 'Paylaş' })).toBeNull()
    expect(button('Yüklə').disabled).toBe(false)
  })

  it('says nothing when the person closes the share sheet, and says so when sharing fails', async () => {
    let failure = 'AbortError'
    sharing(true, async () => {
      throw new DOMException('no', failure)
    })
    show()
    await drawn()

    // Flushed, so that an alert for the closed sheet would be on the screen by now.
    await act(async () => {
      fireEvent.click(button('Paylaş'))
    })
    expect(screen.queryByRole('alert')).toBeNull()

    failure = 'NotAllowedError'
    fireEvent.click(button('Paylaş'))
    expect((await screen.findByRole('alert')).textContent).toBe('Faylı paylaşmaq alınmadı. Onu yükləyib göndərin.')
  })

  it('has only the download for a draft preview, so a draft is not sent', async () => {
    show({ sendable: false })
    await waitFor(() => expect(button('Yüklə').disabled).toBe(false))

    expect(screen.queryByRole('button', { name: 'Paylaş' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Çap' })).toBeNull()
  })

  it('keeps sharing and downloading when the pages cannot be drawn', async () => {
    drawPdf.mockRejectedValue(new Error('worker'))
    show()

    expect((await screen.findByRole('alert')).textContent).toBe(
      'Səhifələri burada göstərmək alınmadı. Faylı yükləyib açın.',
    )
    expect([button('Paylaş').disabled, button('Yüklə').disabled, button('Çap').disabled]).toEqual([false, false, true])
  })

  it('says why the file did not come and fetches it again on request', async () => {
    let answers = false
    show({
      load: async () => {
        if (!answers) throw new TypeError('offline')
        return file()
      },
    })
    expect((await screen.findByRole('alert')).textContent).toBe('PDF yüklənmədi')
    expect(button('Yüklə').disabled).toBe(true)

    answers = true
    fireEvent.click(button('Yenidən yüklə'))
    await drawn()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('closes on the phone’s Back button instead of leaving the app', async () => {
    const onClose = vi.fn()
    const before = window.history.length
    show({ onClose })
    await drawn()
    expect(window.history.length).toBe(before + 1)

    window.history.back()
    await waitFor(() => expect(onClose).toHaveBeenCalledOnce())
  })

  it('takes its history entry away when closed by its own button, once however often it is tapped', async () => {
    const onClose = vi.fn()
    const back = vi.spyOn(window.history, 'back')
    show({ onClose })
    await drawn()

    fireEvent.click(button('Bağla'))
    fireEvent.click(button('Bağla'))
    await waitFor(() => expect(onClose).toHaveBeenCalledOnce())
    expect(back).toHaveBeenCalledOnce()
  })

  it('zooms in on a double tap and back out on the next', async () => {
    show()
    await drawn()
    const pages = document.querySelector('.pdf-body') as HTMLElement
    const tap = () => fireEvent.pointerUp(pages, { clientX: 100, clientY: 200, isPrimary: true })
    const zoom = () => pages.style.getPropertyValue('--pdf-zoom')

    tap()
    expect(zoom()).toBe('')
    tap()
    expect(zoom()).toBe('2.5')
    tap()
    tap()
    expect(zoom()).toBe('1')
  })
})
