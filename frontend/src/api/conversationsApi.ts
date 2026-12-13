import { httpClient } from './httpClient'
import type { TicketStatus } from './ticketsApi'

// Mirrors Features/Conversations/ConversationContracts.cs (the business's view of customer conversations).

export type ConversationStatus = 'Open' | 'Resolved' | 'Escalated'
export const conversationStatuses: ConversationStatus[] = ['Open', 'Resolved', 'Escalated']

export interface ConversationSummary {
  id: string
  assistantId: string
  assistantName: string
  status: ConversationStatus
  preview: string
  messageCount: number
  startedAtUtc: string
  lastMessageAtUtc: string
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
}

// Unlike the customer's view, the business sees which excerpt was used, its part and its score.
export interface MessageSource {
  number: number
  documentId: string
  fileName: string
  chunkIndex: number
  score: number
}

export interface ConversationMessage {
  id: string
  sequence: number
  role: 'Customer' | 'Assistant'
  content: string
  outcome: 'Completed' | 'Stopped' | 'Failed' | null
  sources: MessageSource[]
  createdAtUtc: string
}

export interface ConversationDetail extends ConversationSummary {
  statusChangedAtUtc: string | null
  messages: ConversationMessage[]
}

export interface ConversationFilters {
  assistantId?: string
  status?: ConversationStatus
  q?: string
  page?: number
  pageSize?: number
}

// 9.4: what the assistant did in a conversation (audit log, arguments masked) and its ticket.
export type ToolCallOutcome = 'Succeeded' | 'NotVerified' | 'Blocked' | 'InvalidArguments' | 'Repeated' | 'Failed' | 'AwaitingApproval'

export interface ToolCallEntry {
  id: string
  toolName: string
  label: string
  outcome: ToolCallOutcome
  summary: string | null
  arguments: string
  durationMs: number
  createdAtUtc: string
}

export interface ConversationActivity {
  toolCalls: ToolCallEntry[]
  ticket: { id: string; reference: string; status: TicketStatus; subject: string } | null
}

const path = (id: string) => `/api/conversations/${encodeURIComponent(id)}`

export const conversationsApi = {
  list: (filters: ConversationFilters, signal?: AbortSignal) => {
    const query = new URLSearchParams()
    for (const [key, value] of Object.entries(filters)) if (value !== undefined && value !== '') query.set(key, String(value))
    return httpClient.get<Paged<ConversationSummary>>(`/api/conversations?${query}`, signal)
  },
  get: (id: string, signal?: AbortSignal) => httpClient.get<ConversationDetail>(path(id), signal),
  changeStatus: (id: string, status: ConversationStatus) =>
    httpClient.put<ConversationSummary>(`${path(id)}/status`, { status }),
  delete: (id: string) => httpClient.delete(path(id)),
  activity: (id: string, signal?: AbortSignal) => httpClient.get<ConversationActivity>(`${path(id)}/activity`, signal),
}
