import { createBrowserRouter } from 'react-router'
import { GuestOnlyRoute, ProtectedRoute } from './auth/RouteGuards'
import { Layout } from './components/Layout'
import { AssistantEditorPage } from './features/assistants/AssistantEditorPage'
import { AssistantPlaygroundPage } from './features/assistants/AssistantPlaygroundPage'
import { KnowledgeBasePage } from './features/assistants/KnowledgeBasePage'
import { AssistantsListPage } from './features/assistants/AssistantsListPage'
import { CustomerChatPage } from './features/chat/CustomerChatPage'
import { ConversationDetailPage } from './features/conversations/ConversationDetailPage'
import { ConversationsListPage } from './features/conversations/ConversationsListPage'
import { ApprovalsPage } from './features/refunds/ApprovalsPage'
import { StorePage } from './features/store/StorePage'
import { TicketsPage } from './features/tickets/TicketsPage'
import { BusinessProfilePage } from './pages/BusinessProfilePage'
import { HomePage } from './pages/HomePage'
import { LoginPage } from './pages/LoginPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { RegisterPage } from './pages/RegisterPage'

// All routes in one place. Pages are nested under <Layout> so they share the header.
// Guard routes have no path of their own: they only decide whether their children may render.
// The customer chat is a separate, layout-less PUBLIC route: no header, no sign-in.
export const router = createBrowserRouter([
  { path: '/chat/:publicKey', element: <CustomerChatPage />, errorElement: <NotFoundPage /> },
  {
    path: '/',
    element: <Layout />,
    errorElement: <NotFoundPage />,
    children: [
      {
        element: <GuestOnlyRoute />,
        children: [
          { path: 'login', element: <LoginPage /> },
          { path: 'register', element: <RegisterPage /> },
        ],
      },
      {
        element: <ProtectedRoute />,
        children: [
          { index: true, element: <HomePage /> },
          { path: 'business', element: <BusinessProfilePage /> },
          { path: 'assistants', element: <AssistantsListPage /> },
          { path: 'assistants/new', element: <AssistantEditorPage /> },
          { path: 'assistants/:id', element: <AssistantEditorPage /> },
          { path: 'assistants/:id/playground', element: <AssistantPlaygroundPage /> },
          { path: 'assistants/:id/knowledge', element: <KnowledgeBasePage /> },
          { path: 'conversations', element: <ConversationsListPage /> },
          { path: 'conversations/:id', element: <ConversationDetailPage /> },
          { path: 'store', element: <StorePage /> },
          { path: 'tickets', element: <TicketsPage /> },
          { path: 'approvals', element: <ApprovalsPage /> },
        ],
      },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
])
