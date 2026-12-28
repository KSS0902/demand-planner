export async function api(path, { method = 'GET', body } = {}) {
  let res
  try {
    res = await fetch(`/api${path}`, {
      method,
      headers: body ? { 'Content-Type': 'application/json' } : undefined,
      body: body && JSON.stringify(body),
    })
  } catch {
    throw new Error("Can't reach the server.")
  }
  const data = await res.json().catch(() => null)
  if (res.ok) return data
  const fallback =
    res.status === 429 ? 'Too many attempts. Wait a minute and try again.'
    : res.status >= 500 ? "Can't reach the API. Is it running on port 5100?"
    : `Request failed (${res.status}).`
  // Every request except signing in: a 401 means the session is over.
  if (res.status === 401 && path !== '/auth/login') window.dispatchEvent(new Event('session-ended'))
  throw Object.assign(new Error(data?.message ?? fallback), { status: res.status })
}

export const units = (n) => n.toLocaleString()
export const percent = (x) => `${(x * 100).toFixed(1)}%`

// "2011-12-05" names a UTC day, so format it as UTC or it can shift by one.
export const day = (iso) =>
  new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })
export const time = (iso) =>
  new Date(iso).toLocaleString(undefined, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })
export const shortDay = (iso) =>
  new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short', timeZone: 'UTC' })
