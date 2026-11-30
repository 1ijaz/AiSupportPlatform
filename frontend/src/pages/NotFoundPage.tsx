import { Link, isRouteErrorResponse, useRouteError } from 'react-router'

// Used both as the catch-all "*" route and as the router's errorElement,
// so unknown URLs and unexpected render errors get a friendly page instead of a blank screen.
export function NotFoundPage() {
  const error = useRouteError()
  // On the "*" route there is no error: useRouteError() gives null (not undefined), so check for both.
  const isUnexpected = error != null && !(isRouteErrorResponse(error) && error.status === 404)

  return (
    <section className="app-main">
      <h1>{isUnexpected ? 'Something went wrong' : 'Page not found'}</h1>
      <p className="muted">
        {isUnexpected ? 'An unexpected error occurred while showing this page.' : "The page you're looking for doesn't exist."}
      </p>
      <Link to="/">Back to home</Link>
    </section>
  )
}
