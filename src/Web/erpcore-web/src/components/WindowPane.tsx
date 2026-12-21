import { useState, type ReactNode } from 'react'
import { WindowContext } from './windowContext'

/** One open window: mounted from the moment it opens until it closes, so what was typed stays, and hidden while another shows. */
export function WindowPane({ windowKey, shown, children }: { windowKey: string; shown: boolean; children: ReactNode }) {
  const [seen, setSeen] = useState({ shown, visit: 0 })
  // Counted during the render that shows the window, so the lists inside never render shown with the old count.
  if (seen.shown !== shown) setSeen({ shown, visit: shown ? seen.visit + 1 : seen.visit })

  return (
    <WindowContext.Provider value={{ key: windowKey, shown, visit: seen.visit }}>
      <div className="window-pane" hidden={!shown}>
        {children}
      </div>
    </WindowContext.Provider>
  )
}
