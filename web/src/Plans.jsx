import { useCallback, useEffect, useState } from 'react'
import { api, day, units } from './api.js'
import Badge from './Badge.jsx'
import PlanDetail from './PlanDetail.jsx'

const LEVELS = [
  [0.8, 'Less left over, more missed sales'],
  [0.9, 'A middle choice'],
  [0.95, 'Fewest missed sales, most left over'],
]

export default function Plans({ role }) {
  const isPlanner = role === 'Planner'
  const [plans, setPlans] = useState(null)
  const [open, setOpen] = useState(null)
  const [level, setLevel] = useState(0.8)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const load = useCallback(() => api('/plans').then(setPlans).catch((x) => setError(x.message)), [])
  useEffect(() => { load() }, [load])

  const create = async () => {
    setBusy(true); setError('')
    try {
      setOpen((await api('/plans', { method: 'POST', body: { level } })).id)
    } catch (x) {
      setError(x.message)
    }
    setBusy(false)
  }

  // The role only decides which buttons show. The API enforces who can do what.
  if (open) return <PlanDetail id={open} role={role} onClose={() => { setOpen(null); load() }} />

  return (
    <>
      <h1>Weekly orders</h1>
      {error && <p className="error" role="alert">{error}</p>}
      {isPlanner && (
        <section className="card form">
          <fieldset className="levels">
            <legend>How often should there be enough stock for the week?</legend>
            {LEVELS.map(([value, text]) => (
              <label key={value}>
                <input type="radio" name="level" checked={level === value} onChange={() => setLevel(value)} />
                <span><strong>{value * 100}% of the time</strong><br /><span className="muted">{text}</span></span>
              </label>
            ))}
          </fieldset>
          <div><button className="primary" onClick={create} disabled={busy}>{busy ? 'Forecasting…' : "Plan next week's order"}</button></div>
        </section>
      )}
      <section className="card">
        {plans?.length === 0 && <p className="muted">{isPlanner ? 'No plans yet.' : 'Nothing has been sent to you yet.'}</p>}
        {plans?.length > 0 && (
          <div className="scroll">
            <table>
              <thead><tr><th><span className="hidden">Open</span></th><th>#</th><th>Week starting</th><th>Status</th><th className="right">Stock level</th><th className="right">Products</th><th className="right">Units</th><th>Comment</th></tr></thead>
              <tbody>
                {plans.map((p) => (
                  <tr key={p.id}>
                    <td><button onClick={() => setOpen(p.id)}>{p.status === 'Pending' && !isPlanner ? 'Review' : 'Open'}</button></td>
                    <td>{p.id}</td><td>{day(p.week)}</td><td><Badge value={p.status} /></td>
                    <td className="right">{Math.round(p.level * 100)}%</td>
                    <td className="right">{units(p.products)}</td><td className="right">{units(p.units)}</td>
                    <td className="wrap">{p.comment}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  )
}
