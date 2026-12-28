import { useEffect, useState } from 'react'
import { api } from './api.js'
import Login from './Login.jsx'
import Plans from './Plans.jsx'
import Model from './Model.jsx'

export default function App() {
  const [user, setUser] = useState(undefined) // undefined = still checking, null = signed out
  const [page, setPage] = useState('plans')
  const [notice, setNotice] = useState('')

  useEffect(() => {
    api('/auth/me').then(setUser).catch(() => setUser(null))
    const ended = () => setUser((u) => {
      if (u) setNotice('You were signed out. Your account may have signed in somewhere else.')
      return null
    })
    window.addEventListener('session-ended', ended)
    return () => window.removeEventListener('session-ended', ended)
  }, [])

  if (user === undefined) return null
  if (!user) return <Login notice={notice} onLogin={(u) => { setNotice(''); setUser(u) }} />

  const signOut = async () => {
    await api('/auth/logout', { method: 'POST' }).catch(() => {})
    setUser(null)
  }

  return (
    <>
      <header>
        <strong>Demand Planner</strong>
        <nav>
          <button aria-current={page === 'plans' ? 'page' : undefined} onClick={() => setPage('plans')}>Orders</button>
          <button aria-current={page === 'model' ? 'page' : undefined} onClick={() => setPage('model')}>Model</button>
        </nav>
        <span className="muted">{user.username} ({user.role})</span>
        <button onClick={signOut}>Sign out</button>
      </header>
      <main>
        {page === 'plans' ? <Plans role={user.role} /> : <Model role={user.role} />}
      </main>
    </>
  )
}
