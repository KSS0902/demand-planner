const LOOK = {
  Done: ['ok', '✓'], Skipped: ['', '–'], Failed: ['bad', '✕'],
  Approved: ['ok', '✓'], Rejected: ['bad', '✕'], Pending: ['', '…'], Draft: ['', '✎'],
}

export default function Badge({ value, children }) {
  const [tone, icon] = LOOK[value]
  return (
    <span className="badge">
      <span className={`dot ${tone}`} aria-hidden="true">{icon}</span>
      {children ?? value}
    </span>
  )
}
