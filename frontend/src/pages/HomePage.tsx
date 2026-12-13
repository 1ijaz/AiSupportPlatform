import { useEffect, useState } from 'react'
import { systemApi, type SystemInfo } from '../api/systemApi'
import { useAuth } from '../auth/authContext'
import { Dashboard } from '../features/dashboard/Dashboard'

// The signed-in home page: the business's dashboard (Phase 11). The connectivity check of Phase 1 shrank to one quiet
// line at the bottom: it still shows which API version and environment the page talks to.
export function HomePage() {
  const { state: auth } = useAuth()
  const [info, setInfo] = useState<SystemInfo | null>(null)

  useEffect(() => {
    // AbortController cancels the request if the component unmounts before the response arrives.
    const controller = new AbortController()
    systemApi
      .getInfo(controller.signal)
      .then(setInfo)
      .catch(() => {
        // The dashboard shows its own errors; this line just stays empty.
      })
    return () => controller.abort()
  }, [])

  return (
    <section>
      {/* Rendered only under ProtectedRoute, so the user is always known here. */}
      <h1>Welcome{auth.status === 'authenticated' ? `, ${auth.user.businessName}` : ''}</h1>
      <Dashboard />
      {info && (
        <p className="muted small system-line">
          {info.name} {info.version} · {info.environment}
        </p>
      )}
    </section>
  )
}
