import { httpClient } from './httpClient'

// Mirrors Features/KnowledgeBase/DocumentContracts.cs and DocumentLimits (UploadValidator.cs).
// The client-side checks are for quick feedback only; the server re-checks everything (incl. the file contents).
export const documentLimits = {
  maxFileBytes: 10 * 1024 * 1024,
  extensions: ['.txt', '.pdf', '.docx'],
} as const

export type DocumentKind = 'Txt' | 'Pdf' | 'Docx'
export type DocumentStatus = 'Uploaded' | 'Processing' | 'Ready' | 'Failed'

export interface KnowledgeDocument {
  id: string
  assistantId: string
  fileName: string
  kind: DocumentKind
  sizeBytes: number
  status: DocumentStatus
  error: string | null
  characterCount: number | null
  pageCount: number | null
  chunkCount: number | null
  createdAtUtc: string
  processedAtUtc: string | null
}

const base = (assistantId: string) => `/api/assistants/${encodeURIComponent(assistantId)}/documents`

export const documentsApi = {
  list: (assistantId: string, signal?: AbortSignal) => httpClient.get<KnowledgeDocument[]>(base(assistantId), signal),

  upload: (assistantId: string, file: File) => {
    const form = new FormData()
    form.append('file', file, file.name)   // "file" = the part name the API reads
    return httpClient.postForm<KnowledgeDocument>(base(assistantId), form)
  },

  reprocess: (assistantId: string, documentId: string) =>
    httpClient.post<KnowledgeDocument>(`${base(assistantId)}/${encodeURIComponent(documentId)}/reprocess`, {}),

  delete: (assistantId: string, documentId: string) =>
    httpClient.delete(`${base(assistantId)}/${encodeURIComponent(documentId)}`),

  // Semantic search over the assistant's Ready documents (Features/KnowledgeBase/Search).
  search: (assistantId: string, query: string, limit: number, signal?: AbortSignal) =>
    httpClient.post<KnowledgeSearchResponse>(
      `/api/assistants/${encodeURIComponent(assistantId)}/knowledge/search`,
      { query, limit },
      signal,
    ),
}

export interface KnowledgeSearchResult {
  chunkId: string
  documentId: string
  fileName: string
  chunkIndex: number
  score: number // cosine similarity: higher = closer in meaning
  text: string
  usedForAnswers: boolean // the assistant would give this chunk to the AI (top-k and score >= minScore)
}

export interface KnowledgeSearchResponse {
  query: string
  durationMs: number
  topK: number
  minScore: number
  results: KnowledgeSearchResult[]
}

// Quick client-side check; returns an error message or null.
export function checkFileBeforeUpload(file: File): string | null {
  const name = file.name.toLowerCase()
  if (!documentLimits.extensions.some((ext) => name.endsWith(ext)))
    return `Only ${documentLimits.extensions.join(', ')} files are supported.`
  if (file.size === 0) return 'The file is empty.'
  if (file.size > documentLimits.maxFileBytes) return 'The file is larger than 10 MB.'
  return null
}
