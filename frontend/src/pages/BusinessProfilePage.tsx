import { useEffect, useState, type SubmitEvent } from 'react'
import { businessApi, type Business } from '../api/businessApi'
import { ApiError } from '../api/httpClient'
import { useAuth } from '../auth/authContext'
import { ErrorMessage, Spinner } from '../components/StatusMessage'

type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'success'; business: Business }

export function BusinessProfilePage() {
  const { refreshUser } = useAuth()
  const [state, setState] = useState<LoadState>({ status: 'loading' })
  const [reloadKey, setReloadKey] = useState(0)

  const [name, setName] = useState('')
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState<string | null>(null)
  const [fieldError, setFieldError] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    businessApi
      .get(controller.signal)
      .then((business) => {
        setState({ status: 'success', business })
        setName(business.name)
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        setState({ status: 'error', message: error instanceof ApiError ? error.message : 'Unexpected error.' })
      })
    return () => controller.abort()
  }, [reloadKey])

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setSaving(true)
    setSaveError(null)
    setFieldError(null)
    setSaved(false)
    try {
      const business = await businessApi.update({ name })
      setState({ status: 'success', business })
      setName(business.name) // shows the server's trimmed value
      setSaved(true)
      await refreshUser() // header shows the business name too
    } catch (err) {
      if (err instanceof ApiError && err.fieldErrors.name) setFieldError(err.fieldErrors.name.join(' '))
      else setSaveError(err instanceof ApiError ? err.message : 'Unexpected error.')
    } finally {
      setSaving(false)
    }
  }

  if (state.status === 'loading') return <Spinner label="Loading business…" />
  if (state.status === 'error')
    return (
      <ErrorMessage
        message={state.message}
        onRetry={() => {
          setState({ status: 'loading' })
          setReloadKey((k) => k + 1)
        }}
      />
    )

  const unchanged = name.trim() === state.business.name

  return (
    <section className="narrow-page">
      <h1>Business profile</h1>
      <p className="muted">
        Customer support assistants you create belong to this business. Created{' '}
        {new Date(state.business.createdAtUtc).toLocaleDateString()}.
      </p>

      <form className="card form" onSubmit={handleSubmit} noValidate>
        {saveError && <ErrorMessage message={saveError} />}
        {saved && (
          <p className="status status-success" role="status">
            Saved.
          </p>
        )}

        <label>
          Business name
          <input
            value={name}
            required
            maxLength={200}
            onChange={(e) => {
              setName(e.target.value)
              setSaved(false)
            }}
          />
          {fieldError && <span className="field-error">{fieldError}</span>}
        </label>

        <button type="submit" className="primary" disabled={saving || unchanged}>
          {saving ? 'Saving…' : 'Save changes'}
        </button>
      </form>
    </section>
  )
}
