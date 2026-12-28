import { Line, LineChart, ResponsiveContainer } from 'recharts'
import { day, percent } from './api.js'
import { chartParts } from './chart.jsx'

const BIAS_WARNING = 0.1

export default function Accuracy({ accuracy: a }) {
  const better = a.error < a.baselineError
  return (
    <>
      <h2>How good are the forecasts?</h2>
      <p className="muted">
        Tested on the {a.weeks.length} weeks from {day(a.weeks[0].week)}, for {a.products} products.
        The model was trained only on the weeks before them.
      </p>
      {!better && <p className="error">A simple average beats the model. Don't rely on these forecasts.</p>}
      {Math.abs(a.bias) > BIAS_WARNING && (
        <p className="notice">
          The middle forecast was {percent(Math.abs(a.bias))} too {a.bias < 0 ? 'low' : 'high'} in total.
          Orders use the stock levels below instead.
        </p>
      )}
      <div className="tiles">
        <div className="card"><div className="muted">Forecast error</div><div className="number">{percent(a.error)}</div></div>
        <div className="card"><div className="muted">Error of the best simple method</div><div className="number">{percent(a.baselineError)}</div></div>
      </div>
      <section className="card">
        <h2>Stock levels: promised and delivered</h2>
        <div className="scroll">
          <table>
            <thead><tr><th>Level</th><th className="right">Had enough stock</th><th className="right">Missed sales</th><th className="right">Left over each week</th></tr></thead>
            <tbody>
              {a.levels.map((l) => (
                <tr key={l.level}>
                  <td>{Math.round(l.level * 100)}%</td>
                  <td className="right">{percent(l.hadEnough)}</td><td className="right">{percent(l.missed)}</td><td className="right">{percent(l.leftOver)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="muted">Missed sales and left-over stock are shares of all units sold.</p>
      </section>
      <section className="card">
        <h2>Middle forecast and actual sales, all products</h2>
        <ResponsiveContainer width="100%" height={280}>
          <LineChart data={a.weeks} margin={{ top: 8, right: 16, left: 0, bottom: 0 }}>
            {chartParts}
            <Line dataKey="sales" name="Sold" stroke="var(--sales)" strokeWidth={2} dot={false} isAnimationActive={false} />
            <Line dataKey="forecast" name="Forecast" stroke="var(--forecast)" strokeWidth={2} strokeDasharray="6 4" dot={false} isAnimationActive={false} />
          </LineChart>
        </ResponsiveContainer>
      </section>
    </>
  )
}
