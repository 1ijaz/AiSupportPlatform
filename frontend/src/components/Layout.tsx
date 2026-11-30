import { NavLink, Outlet } from 'react-router'

// The app shell: header/navigation stays mounted while <Outlet /> swaps in the page
// for the current URL. More links (Assistants, Knowledge Base, Conversations...) are
// added as those features are built.
export function Layout() {
  return (
    <div className="app">
      <header className="app-header">
        <span className="brand">AI Support Platform</span>
        <nav>
          <NavLink to="/" end>
            Home
          </NavLink>
        </nav>
      </header>
      <main className="app-main">
        <Outlet />
      </main>
    </div>
  )
}
