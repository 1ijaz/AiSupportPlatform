import { useCallback, useEffect, useRef, useState, type ChangeEvent, type DragEvent } from 'react'
import { Link, useParams } from 'react-router'
import { assistantsApi, type Assistant } from '../../api/assistantsApi'
import {
  checkFileBeforeUpload,
  documentLimits,
  documentsApi,
  type DocumentStatus,
  type KnowledgeDocument,
} from '../../api/documentsApi'
import { ApiError } from '../../api/httpClient'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'
import { KnowledgeSearchPanel } from './KnowledgeSearchPanel'

// Files being sent right now, or that the client/server refused (shown above the list until dismissed).
interface UploadItem {
  key: number
  fileName: string
  state: 'uploading' | 'rejected'
  message?: string
}

const pollIntervalMs = 2000

// An assistant's knowledge base: upload documents, watch them being processed in the background, retry, delete.
export function KnowledgeBasePage() {
  const { id } = useParams()
  return <KnowledgeBase key={id} assistantId={id!} />
}

function KnowledgeBase({ assistantId }: Readonly<{ assistantId: string }>) {
  const [assistant, setAssistant] = useState<Assistant | null>(null)
  const [documents, setDocuments] = useState<KnowledgeDocument[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [uploads, setUploads] = useState<UploadItem[]>([])
  const [actionError, setActionError] = useState<string | null>(null)
  const [dragging, setDragging] = useState(false)
  const nextKey = useRef(1)
  const fileInput = useRef<HTMLInputElement>(null)

  const refresh = useCallback(
    (signal?: AbortSignal) =>
      documentsApi
        .list(assistantId, signal)
        .then(setDocuments)
        .catch((err: unknown) => {
          if (!signal?.aborted) setLoadError(messageOf(err))
        }),
    [assistantId],
  )

  useEffect(() => {
    const controller = new AbortController()
    assistantsApi
      .get(assistantId, controller.signal)
      .then(setAssistant)
      .catch((err: unknown) => {
        if (controller.signal.aborted) return
        setLoadError(err instanceof ApiError && err.status === 404 ? 'This assistant does not exist.' : messageOf(err))
      })
    void refresh(controller.signal)
    return () => controller.abort()
  }, [assistantId, refresh])

  // POLLING: while any document is queued or processing, re-read the list every 2 s. The server does the work
  // in the background (Hangfire); polling is the simplest way to see it finish (server push would also work).
  const inProgress = documents?.some((d) => d.status === 'Uploaded' || d.status === 'Processing') ?? false
  useEffect(() => {
    if (!inProgress) return
    const controller = new AbortController()
    const timer = window.setTimeout(() => void refresh(controller.signal), pollIntervalMs)
    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [inProgress, documents, refresh])

  async function uploadFiles(files: File[]) {
    setActionError(null)
    for (const file of files) {
      const key = nextKey.current++
      const problem = checkFileBeforeUpload(file)
      if (problem) {
        setUploads((u) => [...u, { key, fileName: file.name, state: 'rejected', message: problem }])
        continue
      }
      setUploads((u) => [...u, { key, fileName: file.name, state: 'uploading' }])
      try {
        // One at a time: simple, gentle on a slow connection, and the order in the list stays predictable.
        const document = await documentsApi.upload(assistantId, file)
        setUploads((u) => u.filter((x) => x.key !== key))
        setDocuments((d) => [document, ...(d ?? [])])
      } catch (err) {
        // 400/413 from the server (e.g. a renamed file whose contents don't match): show its reason.
        const message = err instanceof ApiError ? (err.fieldErrors.file?.join(' ') ?? err.message) : 'Unexpected error.'
        setUploads((u) => u.map((x) => (x.key === key ? { ...x, state: 'rejected', message } : x)))
      }
    }
  }

  function handlePicked(event: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(event.target.files ?? [])
    event.target.value = '' // allow picking the same file again
    void uploadFiles(files)
  }

  function handleDrop(event: DragEvent<HTMLDivElement>) {
    event.preventDefault()
    setDragging(false)
    void uploadFiles(Array.from(event.dataTransfer.files))
  }

  async function retry(document: KnowledgeDocument) {
    setActionError(null)
    try {
      const queued = await documentsApi.reprocess(assistantId, document.id)
      setDocuments((d) => d?.map((x) => (x.id === queued.id ? queued : x)) ?? null)
    } catch (err) {
      setActionError(messageOf(err))
    }
  }

  async function remove(document: KnowledgeDocument) {
    if (!window.confirm(`Delete "${document.fileName}" from the knowledge base?`)) return
    setActionError(null)
    try {
      await documentsApi.delete(assistantId, document.id)
      setDocuments((d) => d?.filter((x) => x.id !== document.id) ?? null)
    } catch (err) {
      setActionError(messageOf(err))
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
  if (!assistant || !documents) return <Spinner label="Loading knowledge base…" />

  return (
    <section className="knowledge-base">
      <p>
        <Link to={`/assistants/${assistant.id}`}>← {assistant.name}</Link>
      </p>
      <h1>Knowledge base</h1>
      <p className="muted">
        Documents {assistant.name} can learn from: FAQs, policies, product guides. In the background each one is split
        into chunks and indexed for search by meaning; answering from them comes in the next phase.
      </p>

      <div
        className={`card drop-zone${dragging ? ' dragging' : ''}`}
        onDragOver={(e) => {
          e.preventDefault()
          setDragging(true)
        }}
        onDragLeave={() => setDragging(false)}
        onDrop={handleDrop}
      >
        <p>Drag files here, or</p>
        <button type="button" className="primary" onClick={() => fileInput.current?.click()}>
          Choose files
        </button>
        <input
          ref={fileInput}
          type="file"
          multiple
          hidden
          accept={documentLimits.extensions.join(',')}
          onChange={handlePicked}
          aria-label="Upload documents"
        />
        <p className="muted small">{documentLimits.extensions.join(', ')} · up to 10 MB each</p>
      </div>

      {uploads.length > 0 && (
        <ul className="upload-list">
          {uploads.map((u) => (
            <li key={u.key} className={u.state === 'rejected' ? 'upload-rejected' : ''}>
              {u.state === 'uploading' ? <span className="spinner" aria-hidden="true" /> : '⚠'}
              <strong>{u.fileName}</strong>
              <span>{u.state === 'uploading' ? 'Uploading…' : u.message}</span>
              {u.state === 'rejected' && (
                <button
                  type="button"
                  className="link-button"
                  onClick={() => setUploads((all) => all.filter((x) => x.key !== u.key))}
                >
                  Dismiss
                </button>
              )}
            </li>
          ))}
        </ul>
      )}

      {actionError && <ErrorMessage message={actionError} />}

      {documents.length === 0 ? (
        <p className="muted">No documents yet.</p>
      ) : (
        <table className="card table">
          <thead>
            <tr>
              <th>Document</th>
              <th>Status</th>
              <th>Text</th>
              <th>Uploaded</th>
              <th aria-label="Actions" />
            </tr>
          </thead>
          <tbody>
            {documents.map((d) => (
              <tr key={d.id}>
                <td>
                  {d.fileName}
                  <div className="muted small">
                    {d.kind.toUpperCase()} · {formatSize(d.sizeBytes)}
                  </div>
                  {d.status === 'Failed' && d.error && <div className="field-error">{d.error}</div>}
                </td>
                <td>
                  <DocumentStatusBadge status={d.status} />
                </td>
                <td className="muted">{describeText(d)}</td>
                <td className="muted">{new Date(d.createdAtUtc).toLocaleString()}</td>
                <td className="row-actions">
                  {d.status === 'Failed' && (
                    <button type="button" onClick={() => void retry(d)}>
                      Retry
                    </button>
                  )}
                  <button type="button" className="danger" onClick={() => void remove(d)}>
                    Delete
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      {documents.some((d) => d.status === 'Ready') && <KnowledgeSearchPanel assistantId={assistant.id} />}
    </section>
  )
}

function DocumentStatusBadge({ status }: Readonly<{ status: DocumentStatus }>) {
  const label: Record<DocumentStatus, string> = {
    Uploaded: 'Queued',
    Processing: 'Processing…',
    Ready: 'Ready',
    Failed: 'Failed',
  }
  return <span className={`badge badge-${status.toLowerCase()}`}>{label[status]}</span>
}

function describeText(d: KnowledgeDocument): string {
  if (d.status !== 'Ready' || d.characterCount === null) return '–'
  const parts = [`${d.characterCount.toLocaleString()} characters`]
  if (d.pageCount) parts.push(`${d.pageCount} page${d.pageCount === 1 ? '' : 's'}`)
  // Chunks = the searchable pieces the assistant will retrieve from (one vector each).
  if (d.chunkCount !== null) parts.push(`${d.chunkCount} chunk${d.chunkCount === 1 ? '' : 's'}`)
  return parts.join(' · ')
}

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

function messageOf(err: unknown): string {
  return err instanceof ApiError ? err.message : 'Unexpected error.'
}
