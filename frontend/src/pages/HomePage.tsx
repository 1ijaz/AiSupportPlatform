import { useEffect, useState } from 'react'
import { ApiError } from '../api/httpClient'
import { systemApi, type SystemInfo } from '../api/systemApi'
import { useAuth } from '../auth/authContext'
import { ErrorMessage, Spinner } from '../components/StatusMessage'

// Represents the three states every API-backed view has. A single union type
// makes impossible combinations (e.g. "loading AND has error") unrepresentable.
type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'success'; data: SystemInfo }

export function HomePage() {
  const { state: auth } = useAuth()
  const [state, setState] = useState<LoadState>({ status: 'loading' })
  // Bumping this number re-runs the effect, which is how "Retry" works.
  const [reloadKey, setReloadKey] = useState(0)

  useEffect(() => {
    // AbortController cancels the request if the component unmounts (or re-runs)
    // before the response arrives, so we never set state on a stale request.
    // React StrictMode runs effects twice in development, so you'll see one cancelled request in DevTools.
    const controller = new AbortController()

    systemApi
      .getInfo(controller.signal)
      .then((data) => setState({ status: 'success', data }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        const message = error instanceof ApiError ? error.message : 'Unexpected error.'
        setState({ status: 'error', message })
      })

    return () => controller.abort()
  }, [reloadKey])

  const retry = () => {
    setState({ status: 'loading' })
    setReloadKey((k) => k + 1)
  }

  return (
    <section>
      {/* Rendered only under ProtectedRoute, so the user is always known here. */}
      <h1>Welcome{auth.status === 'authenticated' ? `, ${auth.user.businessName}` : ''}</h1>
      <p className="muted">
        Frontend ↔ backend connectivity check. This card is loaded from <code>GET /api/system/info</code>.
      </p>

      <div className="card">
        {state.status === 'loading' && <Spinner label="Contacting the API…" />}
        {state.status === 'error' && <ErrorMessage message={state.message} onRetry={retry} />}
        {state.status === 'success' && (
          <dl className="info-grid">
            <dt>Application</dt>
            <dd>{state.data.name}</dd>
            <dt>Version</dt>
            <dd>{state.data.version}</dd>
            <dt>Environment</dt>
            <dd>{state.data.environment}</dd>
            <dt>Server time</dt>
            <dd>{new Date(state.data.serverTimeUtc).toLocaleString()}</dd>
          </dl>
        )}
      </div>
    </section>
  )
}
