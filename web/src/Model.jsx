import { useCallback, useEffect, useState } from 'react'
import { api, day, time } from './api.js'
import Accuracy from './Accuracy.jsx'
import Badge from './Badge.jsx'

const NAMES = { Train: 'Train the model', Forecast: 'Make the forecast' }

export default function Model({ role }) {
  const [model, setModel] = useState(null)
  const [jobs, setJobs] = useState(null)
  const [running, setRunning] = useState('')
  const [error, setError] = useState('')

  const load = useCallback(async () => {
    try {
      setJobs(await api('/jobs')) // works even while the forecasting service is off
      setModel(await api('/model'))
      setError('')
    } catch (x) {
      setError(x.message)
    }
  }, [])
  useEffect(() => { load() }, [load])

  const run = async (job) => {
    setRunning(job)
    try {
      await api(`/jobs/${job}/run`, { method: 'POST' })
      await load()
    } catch (x) {
      setError(x.message)
    }
    setRunning('')
  }

  return (
    <>
      <div className="title"><h1>Forecasting model</h1><button onClick={load}>Refresh</button></div>
      {error && <p className="error" role="alert">{error}</p>}
      <div className="tiles">
        <div className="card"><div className="muted">Model in use</div><div className="number">{model?.version ?? '–'}</div>{model && <div className="muted">Trained {time(model.trainedAt)}</div>}</div>
        <div className="card"><div className="muted">Sales data up to the week of</div><div className="number">{model ? day(model.dataUpTo) : '–'}</div></div>
        <div className="card"><div className="muted">Forecast ready for the week of</div><div className="number">{jobs?.forecast ? day(jobs.forecast.week) : '–'}</div>{jobs?.forecast && <div className="muted">Made {time(jobs.forecast.createdAt)} by {jobs.forecast.modelVersion}</div>}</div>
      </div>

      {jobs && (
        <section className="card">
          <h2>Scheduled jobs</h2>
          <div className="scroll">
            <table>
              <thead><tr><th>Job</th><th>Runs every</th>{role === 'Manager' && <th><span className="hidden">Run</span></th>}</tr></thead>
              <tbody>
                {jobs.schedule.map((s) => (
                  <tr key={s.job}>
                    <td>{NAMES[s.job]}</td><td>{s.when}</td>
                    {role === 'Manager' && (
                      <td className="right">
                        <button disabled={!!running} onClick={() => run(s.job)} aria-label={`Run now: ${NAMES[s.job]}`}>{running === s.job ? 'Running…' : 'Run now'}</button>
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <h2 className="gap">Recent runs</h2>
          {jobs.runs.length === 0 ? <p className="muted">Nothing has run yet. The first run starts when the forecasting service is ready.</p> : (
            <div className="scroll limit">
              <table>
                <thead><tr><th>Time</th><th>Job</th><th>Started by</th><th>Result</th><th>Detail</th></tr></thead>
                <tbody>
                  {jobs.runs.map((r, i) => (
                    <tr key={jobs.runs.length - i}>
                      <td>{time(r.startedAt)}</td><td>{NAMES[r.job]}</td><td>{r.startedBy}</td>
                      <td><Badge value={r.status} /></td><td className="wrap">{r.message}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      )}
      {model && <Accuracy accuracy={model.accuracy} />}
    </>
  )
}
