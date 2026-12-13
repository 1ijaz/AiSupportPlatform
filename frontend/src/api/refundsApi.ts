import { httpClient } from './httpClient'

// Mirrors Features/Refunds/RefundsController.cs: refunds the assistants REQUESTED (request_refund tool, 10.3). Each one
// waits for a person here; the decision resumes the paused assistant, which answers the customer in their chat.

export type RefundStatus = 'Pending' | 'Approved' | 'Rejected' | 'Refunded' | 'Failed'
export const refundStatuses: RefundStatus[] = ['Pending', 'Approved', 'Refunded', 'Rejected', 'Failed']
export const refundStatusLabels: Record<RefundStatus, string> = {
  Pending: 'Waiting for approval',
  Approved: 'Approved, processing',
  Refunded: 'Refunded',
  Rejected: 'Rejected',
  Failed: 'Approved, failed',
}

export interface Refund {
  id: string
  reference: string
  assistantId: string | null
  assistantName: string | null
  conversationId: string | null
  orderNumber: string
  customerName: string | null
  amount: number
  currency: string
  reason: string
  status: RefundStatus
  decidedBy: string | null
  decisionNote: string | null
  resultNote: string | null
  requestedAtUtc: string
  decidedAtUtc: string | null
  resumedAtUtc: string | null // the assistant's answer was posted to the customer
}

export const refundLimits = { note: 500 }

export const refundsApi = {
  list: (status: RefundStatus | undefined, signal?: AbortSignal) =>
    httpClient.get<Refund[]>(status ? `/api/refunds?status=${status}` : '/api/refunds', signal),
  approve: (id: string, note: string) => httpClient.post<Refund>(`/api/refunds/${id}/approve`, { note: note || null }),
  reject: (id: string, note: string) => httpClient.post<Refund>(`/api/refunds/${id}/reject`, { note }),
}
