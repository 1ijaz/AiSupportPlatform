import { useState, type ChangeEvent, type SubmitEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { ApiError } from '../api/httpClient'
import { useAuth } from '../auth/authContext'
import { ErrorMessage } from '../components/StatusMessage'

const minPasswordLength = 10 // mirrors the server policy; the SERVER remains the source of truth

export function RegisterPage() {
  const { register } = useAuth()
  const navigate = useNavigate()

  const [form, setForm] = useState({ businessName: '', email: '', password: '' })
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // Per-field messages from the server's ValidationProblemDetails (e.g. email already registered).
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({})

  const update = (field: keyof typeof form) => (e: ChangeEvent<HTMLInputElement>) =>
    setForm((f) => ({ ...f, [field]: e.target.value }))

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitting(true)
    setError(null)
    setFieldErrors({})
    try {
      await register(form)
      void navigate('/', { replace: true })
    } catch (err) {
      if (err instanceof ApiError && Object.keys(err.fieldErrors).length > 0) {
        setFieldErrors(err.fieldErrors)
      } else {
        setError(err instanceof ApiError ? err.message : 'Unexpected error.')
      }
      setSubmitting(false)
    }
  }

  return (
    <section className="auth-page">
      <h1>Create your business account</h1>
      <form className="card form" onSubmit={handleSubmit} noValidate>
        {error && <ErrorMessage message={error} />}

        <label>
          Business name
          <input autoComplete="organization" required value={form.businessName} onChange={update('businessName')} />
          <FieldError messages={fieldErrors.businessName} />
        </label>

        <label>
          Email
          <input type="email" autoComplete="email" required value={form.email} onChange={update('email')} />
          <FieldError messages={fieldErrors.email} />
        </label>

        <label>
          Password
          <input
            type="password"
            autoComplete="new-password"
            required
            minLength={minPasswordLength}
            value={form.password}
            onChange={update('password')}
          />
          <span className="hint">At least {minPasswordLength} characters. A short sentence works well.</span>
          <FieldError messages={fieldErrors.password} />
        </label>

        <button type="submit" className="primary" disabled={submitting}>
          {submitting ? 'Creating account…' : 'Create account'}
        </button>
        <p className="muted">
          Already registered? <Link to="/login">Sign in</Link>
        </p>
      </form>
    </section>
  )
}

function FieldError({ messages }: { messages?: string[] }) {
  if (!messages?.length) return null
  return <span className="field-error">{messages.join(' ')}</span>
}
