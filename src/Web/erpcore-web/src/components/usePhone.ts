import { useSyncExternalStore } from 'react'

/** The width the phone layout starts at; styles/phone.css says the same. */
const PHONE = 'screen and (max-width: 600px)'

const phone = () => (typeof window.matchMedia === 'function' ? window.matchMedia(PHONE) : null)

function subscribe(changed: () => void) {
  const media = phone()
  media?.addEventListener?.('change', changed)
  return () => media?.removeEventListener?.('change', changed)
}

/**
 * True at phone width, and it follows a turned or resized window. For what a stylesheet cannot do: draw other controls, not
 * the same ones differently.
 */
export const usePhone = () => useSyncExternalStore(subscribe, () => phone()?.matches === true)
