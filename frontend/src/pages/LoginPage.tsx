import { useState, type SubmitEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router'
import { ApiError } from '../api/httpClient'
import { useAuth } from '../auth/authContext'
import { ErrorMessage } from '../components/StatusMessage'

export function LoginPage() {
  const { login } = useAuth()
  const navigate = useNavigate()
  // ProtectedRoute put the page the user originally wanted into the navigation state.
  const from = (useLocation().state as { from?: string } | null)?.from ?? '/'

  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitting(true)
    setError(null)
    try {
      await login({ email, password })
      void navigate(from, { replace: true })
    } catch (err) {
      // 401 → "Invalid email or password.", 429 → locked out / too many attempts. Shown as-is.
      setError(err instanceof ApiError ? err.message : 'Unexpected error.')
      setSubmitting(false)
    }
  }

  return (
    <section className="auth-page">
      <h1>Sign in</h1>
      <form className="card form" onSubmit={handleSubmit} noValidate>
        {error && <ErrorMessage message={error} />}

        <label>
          Email
          <input type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>

        <label>
          Password
          <input
            type="password"
            autoComplete="current-password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </label>

        <button type="submit" className="primary" disabled={submitting}>
          {submitting ? 'Signing in…' : 'Sign in'}
        </button>
        <p className="muted">
          New here? <Link to="/register">Create a business account</Link>
        </p>
      </form>
    </section>
  )
}
