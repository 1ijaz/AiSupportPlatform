import { httpClient } from './httpClient'
import type { StreamEvent } from './playgroundApi'

// Mirrors Features/PublicChat/PublicChatController.cs: the anonymous customer chat, addressed by public key.

export interface PublicAssistant {
  name: string
  welcomeMessage: string
  businessName: string
}

export interface PublicChatSource {
  fileName: string
  numbers: number[]
}

// Customers only see the documents the answer cited (with the [n] numbers used in the text), nothing internal.
export interface PublicChatDone {
  sources: PublicChatSource[]
  awaitingApproval?: boolean // 10.3: the answer requested a refund; the team's decision will be posted later
}

// The server stores the conversation (8.1): send only the new message, plus the conversation to continue (if any).
export interface PublicChatRequest {
  message: string
  conversationId?: string
  conversationToken?: string
}

// The first event of every answer. conversationToken only comes when a NEW conversation started: it's the secret that
// lets this browser continue and reload it (the server keeps only a hash, so it can't be sent again).
export interface PublicChatStart {
  type: 'start'
  conversationId: string
  conversationToken?: string
}

export type PublicStreamEvent = StreamEvent<PublicChatDone> | PublicChatStart

export interface PublicMessage {
  role: 'user' | 'assistant'
  content: string
  outcome: 'Completed' | 'Stopped' | 'Failed' | null // replies only
  sources: PublicChatSource[]
}

export interface PublicConversation {
  id: string
  awaitingApproval: boolean // a refund decision is still to be posted in this conversation
  messages: PublicMessage[]
}

export const conversationTokenHeader = 'X-Conversation-Token'

const base = (publicKey: string) => `/api/public/assistants/${encodeURIComponent(publicKey)}`

export const publicChatApi = {
  get: (publicKey: string, signal?: AbortSignal) => httpClient.get<PublicAssistant>(base(publicKey), signal),

  // The transcript, for a customer who comes back. 404 if the conversation is gone or the token is wrong.
  conversation: (publicKey: string, conversationId: string, token: string, signal?: AbortSignal) =>
    httpClient.get<PublicConversation>(
      `${base(publicKey)}/conversations/${encodeURIComponent(conversationId)}`,
      signal,
      { [conversationTokenHeader]: token },
    ),

  stream: (publicKey: string, request: PublicChatRequest, signal?: AbortSignal) =>
    httpClient.postStream<PublicStreamEvent>(`${base(publicKey)}/chat/stream`, request, signal),
}
