import { httpClient } from './httpClient'

// Mirrors Features/Chat/ChatContracts.cs and PlaygroundController.cs.

export type ChatRole = 'user' | 'assistant'

export interface ChatTurn {
  role: ChatRole
  content: string
}

export const chatLimits = { maxMessageLength: 2000, maxMessages: 20 } as const

// A knowledge base excerpt the model was given for a reply (RAG). number = its id in the prompt.
export interface ChatSource {
  number: number
  documentId: string
  fileName: string
  chunkIndex: number
  score: number
  cited: boolean // the answer referred to it as [number]
}

export interface PlaygroundReply {
  reply: string
  model: string
  durationMs: number
  inputTokens: number | null
  outputTokens: number | null
  sources: ChatSource[]
}

// The events both chat endpoints stream (playground and public chat); only the "done" payload differs.
export type StreamEvent<TDone> =
  | { type: 'delta'; text: string }
  | ({ type: 'done' } & TDone)
  | { type: 'error'; message: string }
  // Phase 9: the model called a tool. text = a label ("Checking the order"); tool = its name (playground only).
  | { type: 'tool'; text: string; tool?: string }

// The streaming endpoint's "done" event: stats and the excerpts the model was given.
export interface PlaygroundDone {
  model: string | null
  durationMs: number
  inputTokens: number | null
  outputTokens: number | null
  sources: ChatSource[]
}

// One Server-Sent Event from the streaming endpoint.
export type PlaygroundStreamEvent = StreamEvent<PlaygroundDone>

const base = (assistantId: string) => `/api/assistants/${encodeURIComponent(assistantId)}/playground`

export const playgroundApi = {
  chat: (assistantId: string, messages: ChatTurn[], signal?: AbortSignal) =>
    httpClient.post<PlaygroundReply>(`${base(assistantId)}/chat`, { messages }, signal),

  // Async generator: `for await (const event of playgroundApi.stream(...))` receives events as tokens arrive.
  stream: (assistantId: string, messages: ChatTurn[], signal?: AbortSignal) =>
    httpClient.postStream<PlaygroundStreamEvent>(`${base(assistantId)}/chat/stream`, { messages }, signal),
}
