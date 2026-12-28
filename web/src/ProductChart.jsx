import { useEffect, useState } from 'react'
import { Line, LineChart, ResponsiveContainer } from 'recharts'
import { api } from './api.js'
import { chartParts } from './chart.jsx'

export default function ProductChart({ line, week, level, onClose }) {
  const [history, setHistory] = useState(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let current = true // ignore a slow answer for a product that is no longer selected
    setHistory(null); setError('')
    api(`/products/${line.code}/history`)
      .then((h) => current && setHistory(h)).catch((x) => current && setError(x.message))
    return () => { current = false }
  }, [line.code])

  return (
    <section className="card">
      <div className="title"><h2>{line.name}: units sold per week</h2><button onClick={onClose}>Close</button></div>
      {error && <p className="error" role="alert">{error}</p>}
      <ResponsiveContainer width="100%" height={260}>
        <LineChart data={history ? [...history, { week, needed: line.needed }] : []} margin={{ top: 8, right: 16, left: 0, bottom: 0 }}>
          {chartParts}
          <Line dataKey="sales" name="Sold" stroke="var(--sales)" strokeWidth={2} dot={false} isAnimationActive={false} />
          <Line dataKey="needed" name={`Stock needed, at the ${Math.round(level * 100)}% level`} stroke="var(--forecast)" strokeWidth={2}
            dot={{ r: 5, fill: 'var(--forecast)' }} isAnimationActive={false} />
        </LineChart>
      </ResponsiveContainer>
    </section>
  )
}
