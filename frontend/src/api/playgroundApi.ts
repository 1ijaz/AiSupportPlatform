import { httpClient } from './httpClient'

// Mirrors Features/Chat/ChatContracts.cs and PlaygroundController.cs.

export type ChatRole = 'user' | 'assistant'

export interface ChatTurn {
  role: ChatRole
  content: string
}

export const chatLimits = { maxMessageLength: 2000, maxMessages: 20 } as const

export interface PlaygroundReply {
  reply: string
  model: string
  durationMs: number
  inputTokens: number | null
  outputTokens: number | null
}

// One Server-Sent Event from the streaming endpoint.
export type PlaygroundStreamEvent =
  | { type: 'delta'; text: string }
  | { type: 'done'; model: string | null; durationMs: number; inputTokens: number | null; outputTokens: number | null }
  | { type: 'error'; message: string }

const base = (assistantId: string) => `/api/assistants/${encodeURIComponent(assistantId)}/playground`

export const playgroundApi = {
  chat: (assistantId: string, messages: ChatTurn[], signal?: AbortSignal) =>
    httpClient.post<PlaygroundReply>(`${base(assistantId)}/chat`, { messages }, signal),

  // Async generator: `for await (const event of playgroundApi.stream(...))` receives events as tokens arrive.
  stream: (assistantId: string, messages: ChatTurn[], signal?: AbortSignal) =>
    httpClient.postStream<PlaygroundStreamEvent>(`${base(assistantId)}/chat/stream`, { messages }, signal),
}
