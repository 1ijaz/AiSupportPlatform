import { NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth/authContext'

// The app shell: header/navigation stays mounted while <Outlet /> swaps in the page
// for the current URL. More links (Assistants, Knowledge Base, Conversations...) are
// added as those features are built.
export function Layout() {
  const { state, logout } = useAuth()

  return (
    <div className="app">
      <header className="app-header">
        <span className="brand">AI Support Platform</span>
        {state.status === 'authenticated' && (
          <nav>
            <NavLink to="/" end>
              Home
            </NavLink>
            <NavLink to="/assistants">Assistants</NavLink>
            <NavLink to="/conversations">Conversations</NavLink>
            <NavLink to="/tickets">Tickets</NavLink>
            <NavLink to="/approvals">Approvals</NavLink>
            <NavLink to="/store">Store data</NavLink>
            <NavLink to="/business">Business</NavLink>
          </nav>
        )}
        <div className="header-user">
          {state.status === 'authenticated' ? (
            <>
              <span className="muted">
                {state.user.businessName} · {state.user.email}
              </span>
              <button type="button" onClick={logout}>
                Sign out
              </button>
            </>
          ) : state.status === 'anonymous' ? (
            <nav>
              <NavLink to="/login">Sign in</NavLink>
              <NavLink to="/register">Register</NavLink>
            </nav>
          ) : null}
        </div>
      </header>
      <main className="app-main">
        <Outlet />
      </main>
    </div>
  )
}
