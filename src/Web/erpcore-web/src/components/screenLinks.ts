/**
 * How a refusal leads to the screen that fixes it (decision 181, rule 174). The shell says whether the member has the screen:
 * null where they do not, and then the sentence alone says who can.
 */
import { createContext, useContext } from 'react'

/** The menu items a refusal can lead to. */
export type FixScreen = 'settings.company' | 'cash.openingMoney'

export const ScreenLinkContext = createContext<(screen: FixScreen) => (() => void) | null>(() => null)

export const useScreenLink = () => useContext(ScreenLinkContext)
