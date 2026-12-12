import type { ConversationStatus } from '../../api/conversationsApi'

export function ConversationStatusBadge({ status }: Readonly<{ status: ConversationStatus }>) {
  return <span className={`badge badge-${status.toLowerCase()}`}>{status}</span>
}
