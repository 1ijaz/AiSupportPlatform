import { createBrowserRouter } from 'react-router'
import { Layout } from './components/Layout'
import { HomePage } from './pages/HomePage'
import { NotFoundPage } from './pages/NotFoundPage'

// All routes in one place. Pages are nested under <Layout> so they share the header.
// Upcoming: /login, /register (2.5), /assistants (3.3), /knowledge-base (5.4),
// and a separate, layout-less public route for the customer chat widget (7.4).
export const router = createBrowserRouter([
  {
    path: '/',
    element: <Layout />,
    errorElement: <NotFoundPage />,
    children: [
      { index: true, element: <HomePage /> },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
])
