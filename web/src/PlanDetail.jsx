import { useCallback, useEffect, useState } from 'react'
import { api, day, units } from './api.js'
import Badge from './Badge.jsx'
import ProductChart from './ProductChart.jsx'

export default function PlanDetail({ id, role, onClose }) {
  const [data, setData] = useState(null)
  const [search, setSearch] = useState('')
  const [all, setAll] = useState(false)
  const [product, setProduct] = useState(null)
  const [comment, setComment] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const load = useCallback(() => api(`/plans/${id}`).then(setData).catch((x) => setError(x.message)), [id])
  useEffect(() => { load() }, [load])

  const run = async (path, options) => {
    setBusy(true); setError('')
    try {
      await api(`/plans/${id}${path}`, options)
      onClose()
    } catch (x) {
      setError(x.message)
      if (x.status === 409) load() // someone else changed it first
      setBusy(false)
    }
  }

  const save = async (code, quantity) => {
    setBusy(true); setError('')
    try {
      await api(`/plans/${id}/lines/${code}`, { method: 'PUT', body: { quantity } })
    } catch (x) {
      setError(x.message)
    }
    await load()
    setBusy(false)
  }

  const back = <button onClick={onClose}>Back to the list</button>
  if (!data) return <>{error && <p className="error" role="alert">{error}</p>}{back}</>

  const { plan, lines } = data
  const canEdit = role === 'Planner' && plan.status === 'Draft'
  const canDecide = role === 'Manager' && plan.status === 'Pending'
  const text = search.trim().toLowerCase()
  const shown = lines.filter((l) =>
    (all || l.suggested > 0 || l.quantity > 0) && `${l.code} ${l.name}`.toLowerCase().includes(text))
  const changed = lines.filter((l) => l.quantity !== l.suggested).length

  return (
    <>
      <div className="title"><h1>Order for the week of {day(plan.week)}</h1>{back}</div>
      {error && <p className="error" role="alert">{error}</p>}

      <p className="muted">Forecast made by model {plan.modelVersion}, at the {Math.round(plan.level * 100)}% stock level.</p>

      <div className="tiles">
        <div className="card"><div className="muted">Status</div><div className="number"><Badge value={plan.status} /></div></div>
        <div className="card"><div className="muted">Products to order</div><div className="number">{units(plan.products)}</div></div>
        <div className="card"><div className="muted">Units</div><div className="number">{units(plan.units)}</div></div>
        <div className="card"><div className="muted">Changed by hand</div><div className="number">{changed}</div></div>
      </div>

      {plan.decidedBy && plan.comment && <p className="card">{plan.decidedBy}: {plan.comment}</p>}

      {canEdit && (
        <div className="actions">
          <button className="primary" disabled={busy} onClick={() => run('/submit', { method: 'POST' })}>Send for approval</button>
          <button disabled={busy} onClick={() => run('', { method: 'DELETE' })}>Delete draft</button>
        </div>
      )}
      {canDecide && (
        <section className="card form">
          <label>
            Comment (required to reject)
            <textarea rows="2" maxLength="500" value={comment} onChange={(e) => setComment(e.target.value)} />
          </label>
          <div className="actions">
            <button className="primary" disabled={busy} onClick={() => run('/decision', { method: 'POST', body: { approve: true, comment } })}>Approve</button>
            <button disabled={busy} onClick={() => run('/decision', { method: 'POST', body: { approve: false, comment } })}>Reject</button>
          </div>
        </section>
      )}
      {plan.status === 'Approved' && <p><a href={`/api/plans/${id}/order.csv`}>Download the order (CSV)</a></p>}

      {product && <ProductChart line={product} week={plan.week} level={plan.level} onClose={() => setProduct(null)} />}

      <section className="card">
        <div className="actions">
          <input className="search" type="search" placeholder="Search products" aria-label="Search products"
            value={search} onChange={(e) => setSearch(e.target.value)} />
          <label><input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} /> Show products that need no order</label>
        </div>
        <div className="scroll">
          <table>
            <thead><tr><th>Code</th><th>Product</th><th className="right">Needed</th><th className="right">On hand</th><th className="right">Suggested</th><th className="right">Order</th></tr></thead>
            <tbody>
              {shown.map((l) => (
                <tr key={l.code}>
                  <td>{l.code}</td>
                  <td><button className="link" onClick={() => { setProduct(l); window.scrollTo({ top: 0 }) }}>{l.name}</button></td>
                  <td className="right">{units(l.needed)}</td>
                  <td className="right">{units(l.onHand)}</td>
                  <td className="right">{units(l.suggested)}</td>
                  <td className={`right ${l.quantity !== l.suggested ? 'changed' : ''}`}>
                    {canEdit ? <Quantity key={l.quantity} line={l} onSave={save} /> : units(l.quantity)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {shown.length === 0 && <p className="muted">No products match.</p>}
      </section>
    </>
  )
}

function Quantity({ line, onSave }) {
  const [value, setValue] = useState(String(line.quantity))
  const save = () => {
    const number = Number(value)
    if (value.trim() === '' || !Number.isInteger(number) || number < 0) setValue(String(line.quantity))
    else if (number !== line.quantity) onSave(line.code, number)
  }
  return (
    <input className="quantity" type="number" min="0" step="1" aria-label={`Order for ${line.name}`} value={value}
      onChange={(e) => setValue(e.target.value)} onBlur={save}
      onKeyDown={(e) => e.key === 'Enter' && e.currentTarget.blur()} />
  )
}
