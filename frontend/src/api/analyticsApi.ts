import { httpClient } from './httpClient'

// Mirrors Features/Analytics/AnalyticsController.cs: everything the dashboard shows, in one request.

export type PeriodDays = 7 | 30 | 90
export const periodOptions: PeriodDays[] = [7, 30, 90]

export interface ActivityTotals {
  conversations: number
  conversationsBefore: number // the same number of days just before the period
  activeConversations: number // any message in the last 24 hours
  customerMessages: number
  aiReplies: number
  aiRepliesBefore: number
  completedReplies: number
  stoppedReplies: number
  failedReplies: number
}

export interface DailyActivity {
  date: string // yyyy-MM-dd, the caller's local day
  conversations: number
  customerMessages: number
  aiReplies: number
}

export interface AssistantActivity {
  id: string
  name: string
  isActive: boolean
  conversations: number
  aiReplies: number
}

export interface ToolUsage {
  name: string
  label: string
  calls: number
  succeeded: number
  averageDurationMs: number
}

export interface AnalyticsOverview {
  days: PeriodDays
  from: string
  to: string
  utcOffsetMinutes: number
  generatedAtUtc: string
  totals: ActivityTotals
  daily: DailyActivity[]
  assistants: AssistantActivity[]
  conversationStatus: { open: number; resolved: number; escalated: number }
  tools: ToolUsage[]
  knowledge: {
    assistants: number
    activeAssistants: number
    documents: number
    readyDocuments: number
    processingDocuments: number
    failedDocuments: number
    chunks: number
  }
  followUps: { escalatedConversations: number; openTickets: number; pendingRefunds: number }
}

export const analyticsApi = {
  // The browser's own UTC offset, so "today" and the daily buckets are the user's local days.
  overview: (days: PeriodDays, signal?: AbortSignal) =>
    httpClient.get<AnalyticsOverview>(
      `/api/analytics/overview?days=${days}&utcOffsetMinutes=${-new Date().getTimezoneOffset()}`,
      signal,
    ),
}
