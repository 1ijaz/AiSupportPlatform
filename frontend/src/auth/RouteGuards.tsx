import { Navigate, Outlet, useLocation } from 'react-router'
import { Spinner } from '../components/StatusMessage'
import { useAuth } from './authContext'

// Layout routes that decide whether their child routes may render.
//
// NOTE: this is a UX feature, NOT security. Anyone can change JavaScript in their browser.
// The real protection is the API, which rejects requests without a valid token (fallback policy).

/** Pages for signed-in users. Anonymous visitors are sent to /login, then back here afterwards. */
export function ProtectedRoute() {
  const { state } = useAuth()
  const location = useLocation()

  if (state.status === 'checking') return <Spinner label="Checking your session…" />
  if (state.status === 'anonymous') return <Navigate to="/login" replace state={{ from: location.pathname }} />
  return <Outlet />
}

/** Login/register: pointless when already signed in, so go to the app instead. */
export function GuestOnlyRoute() {
  const { state } = useAuth()

  if (state.status === 'checking') return <Spinner label="Checking your session…" />
  if (state.status === 'authenticated') return <Navigate to="/" replace />
  return <Outlet />
}
