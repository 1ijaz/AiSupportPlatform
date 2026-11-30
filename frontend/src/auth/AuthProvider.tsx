import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { authApi, type AuthResponse } from '../api/authApi'
import { configureAuth } from '../api/httpClient'
import { AuthContext, type AuthState } from './authContext'
import { tokenStorage, type StoredToken } from './tokenStorage'

// Owns the login state for the whole app:
//   1. On startup, if a token is stored, asks the server "is it still valid?" (GET /api/auth/me).
//   2. Gives httpClient the token to attach to every request.
//   3. Logs out when the server rejects the token (401) or when it expires.
export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>(() =>
    tokenStorage.load() ? { status: 'checking' } : { status: 'anonymous' },
  )
  // A ref, not state: httpClient reads it on every request, and changing it shouldn't re-render.
  const tokenRef = useRef<StoredToken | null>(tokenStorage.load())

  const logout = useCallback(() => {
    tokenRef.current = null
    tokenStorage.clear()
    setState({ status: 'anonymous' })
  }, [])

  // Register the token source + 401 handler with httpClient once.
  useEffect(() => {
    configureAuth({ getAccessToken: () => tokenRef.current?.accessToken ?? null, onUnauthorized: logout })
  }, [logout])

  // Startup check of a stored token.
  useEffect(() => {
    if (!tokenRef.current) return
    const controller = new AbortController()
    authApi
      .me(controller.signal)
      .then((user) => setState({ status: 'authenticated', user }))
      .catch(() => {
        // 401 already triggered logout via onUnauthorized. For other errors (API down) we also
        // fall back to logged out; the login page will show the connection error on the next attempt.
        if (!controller.signal.aborted) logout()
      })
    return () => controller.abort()
  }, [logout])

  // Auto-logout at expiry, so the UI doesn't keep showing protected pages with a dead token.
  // The effect only schedules a timer; the state change happens later in the timer callback.
  useEffect(() => {
    const token = tokenRef.current
    if (state.status !== 'authenticated' || !token) return
    const msUntilExpiry = new Date(token.expiresAtUtc).getTime() - Date.now()
    const timer = window.setTimeout(logout, Math.max(0, msUntilExpiry))
    return () => window.clearTimeout(timer)
  }, [state, logout])

  const signIn = useCallback((response: AuthResponse) => {
    tokenRef.current = { accessToken: response.accessToken, expiresAtUtc: response.expiresAtUtc }
    tokenStorage.save(tokenRef.current)
    setState({ status: 'authenticated', user: response.user })
  }, [])

  const refreshUser = useCallback(async () => {
    const user = await authApi.me()
    setState({ status: 'authenticated', user })
  }, [])

  const value = useMemo(
    () => ({
      state,
      login: async (request: Parameters<typeof authApi.login>[0]) => signIn(await authApi.login(request)),
      register: async (request: Parameters<typeof authApi.register>[0]) => signIn(await authApi.register(request)),
      logout,
      refreshUser,
    }),
    [state, signIn, logout, refreshUser],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
