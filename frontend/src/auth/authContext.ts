import { createContext, useContext } from 'react'
import type { CurrentUser, LoginRequest, RegisterRequest } from '../api/authApi'

// Same idea as HomePage's LoadState: one union, so "authenticated but no user" can't exist.
//   checking:      on startup, validating a stored token with GET /api/auth/me
//   anonymous:     not logged in
//   authenticated: logged in, and we know who the user and business are
export type AuthState =
  | { status: 'checking' }
  | { status: 'anonymous' }
  | { status: 'authenticated'; user: CurrentUser }

export interface AuthContextValue {
  state: AuthState
  login: (request: LoginRequest) => Promise<void>
  register: (request: RegisterRequest) => Promise<void>
  logout: () => void
  // Re-reads the user from GET /api/auth/me, e.g. after renaming the business, so the header updates.
  refreshUser: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)

// Kept in a separate file from the AuthProvider component so Vite's Fast Refresh keeps working
// (a module should export either components or non-components, not both).
export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth must be used inside <AuthProvider>.')
  return context
}
