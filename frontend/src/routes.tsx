import { createBrowserRouter } from 'react-router'
import { GuestOnlyRoute, ProtectedRoute } from './auth/RouteGuards'
import { Layout } from './components/Layout'
import { AssistantEditorPage } from './features/assistants/AssistantEditorPage'
import { AssistantPlaygroundPage } from './features/assistants/AssistantPlaygroundPage'
import { KnowledgeBasePage } from './features/assistants/KnowledgeBasePage'
import { AssistantsListPage } from './features/assistants/AssistantsListPage'
import { BusinessProfilePage } from './pages/BusinessProfilePage'
import { HomePage } from './pages/HomePage'
import { LoginPage } from './pages/LoginPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { RegisterPage } from './pages/RegisterPage'

// All routes in one place. Pages are nested under <Layout> so they share the header.
// Guard routes have no path of their own: they only decide whether their children may render.
// Upcoming: /knowledge-base (5.4), and a separate, layout-less public route
// for the customer chat widget (7.4).
export const router = createBrowserRouter([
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
        ],
      },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
])
