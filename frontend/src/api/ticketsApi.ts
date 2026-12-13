import { httpClient } from "./httpClient";

// Mirrors Features/Tickets/TicketsController.cs: tickets created by assistants with the create_support_ticket tool.

export type TicketStatus = "Open" | "InProgress" | "Closed";
export const ticketStatuses: TicketStatus[] = ["Open", "InProgress", "Closed"];
export const ticketStatusLabels: Record<TicketStatus, string> = {
  Open: "Open",
  InProgress: "In progress",
  Closed: "Closed",
};

export interface Ticket {
  id: string;
  reference: string;
  assistantId: string | null;
  assistantName: string | null;
  conversationId: string | null;
  channel: "Playground" | "CustomerChat";
  customerName: string;
  customerEmail: string;
  subject: string;
  description: string;
  status: TicketStatus;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export const ticketsApi = {
  list: (status: TicketStatus | undefined, signal?: AbortSignal) =>
    httpClient.get<Ticket[]>(
      status ? `/api/tickets?status=${status}` : "/api/tickets",
      signal,
    ),
  changeStatus: (id: string, status: TicketStatus) =>
    httpClient.put<Ticket>(`/api/tickets/${id}/status`, { status }),
};
