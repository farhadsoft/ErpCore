import { useState, type ReactNode } from 'react'

export type RowFault = {
  id: string
  /** The row and whoever it is about, as the press that goes to it. */
  where: string
  reason: ReactNode
  /** The id of the reason, for the field it describes. */
  reasonId?: string
}

/** All that is wrong with the typed rows at once, each entry leading to its field (decision 174). */
export function RowFaults<T extends RowFault>({ heading, faults, onGo }: { heading: string; faults: readonly T[]; onGo: (fault: T) => void }) {
  // The fault last gone to stays marked, so the next one is found.
  const [current, setCurrent] = useState<string>()
  if (faults.length === 0) return null
  return (
    <div role="alert" className="error refusal-list price-faults">
      <p>
        <strong>{heading}</strong>
      </p>
      <ul>
        {faults.map((fault) => (
          <li key={fault.id} aria-current={fault.id === current || undefined}>
            <button
              type="button"
              className="fault-where"
              onClick={() => {
                setCurrent(fault.id)
                onGo(fault)
              }}
            >
              {fault.where}
            </button>{' '}
            <span id={fault.reasonId}>{fault.reason}</span>
          </li>
        ))}
      </ul>
    </div>
  )
}
