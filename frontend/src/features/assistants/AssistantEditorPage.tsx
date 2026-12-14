import { useEffect, useState, type SubmitEvent } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { assistantLimits, assistantsApi, type Assistant, type AssistantRequest } from '../../api/assistantsApi'
import { ApiError } from '../../api/httpClient'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'
import { StatusBadge } from './AssistantsListPage'

const emptyForm: AssistantRequest = {
  name: '',
  description: '',
  welcomeMessage: 'Hi! How can I help you today?',
  systemInstructions: '',
  isActive: false,
  canCreateTickets: false,
  canRequestRefunds: false,
  canSearchWeb: false,
  webSearchDomains: [],
}

// One page for both "new" (/assistants/new) and "edit" (/assistants/:id).
//
// The key matters (found by testing): both routes render this component at the same place in the tree,
// so React would REUSE the instance (and its state) when navigating from /new to /:id after creating,
// or from one assistant to another. A different key per id forces a fresh component with fresh state.
export function AssistantEditorPage() {
  const { id } = useParams()
  return <AssistantEditor key={id ?? 'new'} id={id} />
}

function AssistantEditor({ id }: Readonly<{ id: string | undefined }>) {
  const isNew = id === undefined
  const navigate = useNavigate()
  // Set by navigate() after creating, so the edit page can say "created".
  const justCreated = (useLocation().state as { created?: boolean } | null)?.created === true

  const [loaded, setLoaded] = useState<Assistant | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [form, setForm] = useState<AssistantRequest>(emptyForm)
  // The allowed websites as typed (one per line); turned into a list when saving. The server normalises each one
  // ("https://www.Samsung.com/uk" → "samsung.com") and rejects anything that isn't a website.
  const [domainsText, setDomainsText] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({})
  const [notice, setNotice] = useState<string | null>(justCreated ? 'Assistant created.' : null)

  useEffect(() => {
    if (isNew) return
    const controller = new AbortController()
    assistantsApi
      .get(id, controller.signal)
      .then((assistant) => {
        setLoaded(assistant)
        setForm({
          name: assistant.name,
          description: assistant.description ?? '',
          welcomeMessage: assistant.welcomeMessage,
          systemInstructions: assistant.systemInstructions,
          isActive: assistant.isActive,
          canCreateTickets: assistant.canCreateTickets,
          canRequestRefunds: assistant.canRequestRefunds,
          canSearchWeb: assistant.canSearchWeb,
          webSearchDomains: assistant.webSearchDomains,
        })
        setDomainsText(assistant.webSearchDomains.join('\n'))
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted) return
        // 404 also covers "belongs to another business": the API doesn't tell them apart, on purpose.
        const notFound = err instanceof ApiError && err.status === 404
        setLoadError(notFound ? 'This assistant does not exist.' : messageOf(err))
      })
    return () => controller.abort()
  }, [id, isNew])

  const set = <K extends keyof AssistantRequest>(field: K, value: AssistantRequest[K]) => {
    setForm((f) => ({ ...f, [field]: value }))
    setNotice(null)
  }

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const request = {
        ...form,
        description: form.description?.trim() ? form.description : null,
        webSearchDomains: parseDomains(domainsText),
      }
      if (isNew) {
        const created = await assistantsApi.create(request)
        void navigate(`/assistants/${created.id}`, { replace: true, state: { created: true } })
        return
      }
      const updated = await assistantsApi.update(id, request)
      setLoaded(updated)
      setDomainsText(updated.webSearchDomains.join('\n'))
      setNotice('Saved.')
    } catch (err) {
      if (err instanceof ApiError && Object.keys(err.fieldErrors).length > 0) setFieldErrors(err.fieldErrors)
      else setError(messageOf(err))
    } finally {
      setBusy(false)
    }
  }

  async function handleDelete() {
    if (isNew || !loaded) return
    if (!window.confirm(`Delete "${loaded.name}"? This cannot be undone.`)) return
    setBusy(true)
    setError(null)
    try {
      await assistantsApi.delete(id)
      void navigate('/assistants', { replace: true })
    } catch (err) {
      setError(messageOf(err))
      setBusy(false)
    }
  }

  if (loadError)
    return (
      <section>
        <ErrorMessage message={loadError} />
        <p>
          <Link to="/assistants">Back to assistants</Link>
        </p>
      </section>
    )
  if (!isNew && !loaded) return <Spinner label="Loading assistant…" />

  return (
    <section className="narrow-page wide">
      <p>
        <Link to="/assistants">← Assistants</Link>
      </p>
      <div className="page-header start">
        <h1>{isNew ? 'New assistant' : loaded!.name}</h1>
        {!isNew && <StatusBadge active={loaded!.isActive} />}
        {!isNew && (
          <span className="header-action header-links">
            <Link className="button" to={`/assistants/${id}/knowledge`}>
              Knowledge base
            </Link>
            <Link className="button" to={`/assistants/${id}/playground`}>
              Test in playground
            </Link>
          </span>
        )}
      </div>

      <form className="card form" onSubmit={handleSubmit} noValidate>
        {error && <ErrorMessage message={error} />}
        {notice && (
          <p className="status status-success" role="status">
            {notice}
          </p>
        )}

        <label>
          Name
          <input
            value={form.name}
            maxLength={assistantLimits.name}
            required
            onChange={(e) => set('name', e.target.value)}
          />
          <span className="hint">Shown to your team, and to customers as the chat title.</span>
          <FieldError messages={fieldErrors.name} />
        </label>

        <label>
          Description <span className="hint">(optional, internal)</span>
          <input
            value={form.description ?? ''}
            maxLength={assistantLimits.description}
            onChange={(e) => set('description', e.target.value)}
          />
          <FieldError messages={fieldErrors.description} />
        </label>

        <label>
          Welcome message
          <textarea
            rows={2}
            value={form.welcomeMessage}
            maxLength={assistantLimits.welcomeMessage}
            required
            onChange={(e) => set('welcomeMessage', e.target.value)}
          />
          <CharCount value={form.welcomeMessage} max={assistantLimits.welcomeMessage} />
          <FieldError messages={fieldErrors.welcomeMessage} />
        </label>

        <label>
          Instructions for the AI
          <textarea
            rows={8}
            value={form.systemInstructions}
            maxLength={assistantLimits.systemInstructions}
            required
            placeholder="You are the support assistant for Acme Shoes. Answer questions about orders, returns and sizing. Be brief and friendly. If you don't know, say so and suggest emailing support@acme.example."
            onChange={(e) => set('systemInstructions', e.target.value)}
          />
          <span className="hint">
            This is the assistant's system prompt: its role, tone and limits. Customers never see it.
          </span>
          <CharCount value={form.systemInstructions} max={assistantLimits.systemInstructions} />
          <FieldError messages={fieldErrors.systemInstructions} />
        </label>

        <label className="checkbox">
          <input type="checkbox" checked={form.isActive} onChange={(e) => set('isActive', e.target.checked)} />
          Active: customers can chat with this assistant
        </label>

        <label className="checkbox">
          <input
            type="checkbox"
            checked={form.canCreateTickets}
            onChange={(e) => set('canCreateTickets', e.target.checked)}
          />
          Can create support tickets: hands a problem to your team (Tickets page) and marks the conversation Escalated
        </label>

        <label className="checkbox">
          <input
            type="checkbox"
            checked={form.canRequestRefunds}
            onChange={(e) => set('canRequestRefunds', e.target.checked)}
          />
          Can request refunds: for delivered orders; every refund waits for your approval (Approvals page)
        </label>

        <label className="checkbox">
          <input type="checkbox" checked={form.canSearchWeb} onChange={(e) => set('canSearchWeb', e.target.checked)} />
          Can search the web: reads the websites below live (prices, specs) and gives customers the links
        </label>

        {form.canSearchWeb && (
          <label>
            Websites it may search <span className="hint">(one per line, up to {assistantLimits.webSearchDomains})</span>
            <textarea
              rows={4}
              value={domainsText}
              placeholder={'samsung.com\ndell.com\nyour-shop.example'}
              onChange={(e) => {
                setDomainsText(e.target.value)
                setNotice(null)
              }}
            />
            <span className="hint">
              Manufacturer and shop sites you trust. Subdomains are included (samsung.com covers www.samsung.com). Only
              these sites are searched; prices are quoted only when a page publishes them as product data.
            </span>
            <FieldError messages={fieldErrors.webSearchDomains} />
          </label>
        )}

        {!isNew && (
          <div className="readonly-field">
            <span className="muted small">Customer chat link (share it with customers; works while the assistant is active)</span>
            <code>{`${window.location.origin}/chat/${loaded!.publicKey}`}</code>
            {loaded!.isActive ? (
              <a href={`/chat/${loaded!.publicKey}`} target="_blank" rel="noreferrer">
                Open customer chat
              </a>
            ) : (
              <span className="muted small">Activate and save the assistant to open the customer chat.</span>
            )}
          </div>
        )}

        <div className="form-actions">
          <button type="submit" className="primary" disabled={busy}>
            {submitLabel(busy, isNew)}
          </button>
          {!isNew && (
            <button type="button" className="danger" disabled={busy} onClick={handleDelete}>
              Delete
            </button>
          )}
        </div>
      </form>
    </section>
  )
}

function submitLabel(busy: boolean, isNew: boolean): string {
  if (busy) return 'Saving…'
  return isNew ? 'Create assistant' : 'Save changes'
}

// One website per line; commas and spaces also separate them, so a pasted list works too.
function parseDomains(text: string): string[] {
  return text
    .split(/[\s,]+/)
    .map((d) => d.trim())
    .filter((d) => d.length > 0)
}

function messageOf(err: unknown): string {
  return err instanceof ApiError ? err.message : 'Unexpected error.'
}

function CharCount({ value, max }: Readonly<{ value: string; max: number }>) {
  const near = value.length > max * 0.9
  return (
    <span className={`hint char-count${near ? ' near-limit' : ''}`}>
      {value.length.toLocaleString()} / {max.toLocaleString()}
    </span>
  )
}

function FieldError({ messages }: Readonly<{ messages?: string[] }>) {
  if (!messages?.length) return null
  return <span className="field-error">{messages.join(' ')}</span>
}
