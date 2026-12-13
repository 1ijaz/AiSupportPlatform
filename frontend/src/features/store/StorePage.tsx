import { useEffect, useState } from 'react'
import { ApiError } from '../../api/httpClient'
import { formatMoney, storeApi, type Order, type Product } from '../../api/storeApi'
import { ErrorMessage, Spinner } from '../../components/StatusMessage'

type LoadState =
  | { status: 'loading' }
  | { status: 'error'; message: string }
  | { status: 'success'; products: Product[]; orders: Order[] }

// /store: the LIVE data your assistants can look up with tools (Phase 9), as opposed to the documents in a knowledge base.
// Read-only: in a real shop it would be synced from the e-commerce system. Sample data lets you try the tools.
export function StorePage() {
  const [state, setState] = useState<LoadState>({ status: 'loading' })
  const [reloadKey, setReloadKey] = useState(0)
  const [busy, setBusy] = useState(false)
  const [actionError, setActionError] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    Promise.all([storeApi.products(controller.signal), storeApi.orders(controller.signal)])
      .then(([products, orders]) => setState({ status: 'success', products, orders }))
      .catch((error: unknown) => {
        if (controller.signal.aborted) return
        setState({ status: 'error', message: error instanceof ApiError ? error.message : 'Unexpected error.' })
      })
    return () => controller.abort()
  }, [reloadKey])

  async function run(action: () => Promise<unknown>) {
    setBusy(true)
    setActionError(null)
    try {
      await action()
      setReloadKey((k) => k + 1)
    } catch (error) {
      setActionError(error instanceof ApiError ? error.message : 'Something went wrong.')
    } finally {
      setBusy(false)
    }
  }

  function removeData() {
    if (!window.confirm('Remove all store data? Your assistants will no longer be able to look it up.')) return
    void run(storeApi.deleteData)
  }

  const hasData = state.status === 'success' && (state.products.length > 0 || state.orders.length > 0)

  return (
    <section>
      <div className="page-header">
        <h1>Store data</h1>
        {state.status === 'success' &&
          (hasData ? (
            <button type="button" className="danger" disabled={busy} onClick={removeData}>
              Remove store data
            </button>
          ) : (
            <button type="button" className="primary" disabled={busy} onClick={() => void run(storeApi.loadSampleData)}>
              Load sample data
            </button>
          ))}
      </div>
      <p className="muted">
        Live data your assistants look up with tools while chatting: product prices and availability, and order status.
        Customers see availability (in stock, low stock, out of stock), never the exact stock count. To check an order
        they must give both its number and the email it was placed with.
      </p>
      {actionError && <ErrorMessage message={actionError} />}

      {state.status === 'loading' && <Spinner label="Loading store data…" />}
      {state.status === 'error' && <ErrorMessage message={state.message} onRetry={() => setReloadKey((k) => k + 1)} />}
      {state.status === 'success' && !hasData && (
        <div className="card empty-state">
          <p>No store data yet.</p>
          <p className="muted">Load the sample data (a small shoe shop) to try the assistant's product lookup.</p>
        </div>
      )}
      {hasData && (
        <>
          <h2>Products</h2>
          <table className="card table">
            <thead>
              <tr>
                <th>Product</th>
                <th>SKU</th>
                <th>Price</th>
                <th>Stock</th>
              </tr>
            </thead>
            <tbody>
              {state.products.map((p) => (
                <tr key={p.id}>
                  <td>
                    {p.name}
                    {p.description && <div className="muted small">{p.description}</div>}
                  </td>
                  <td className="muted">{p.sku}</td>
                  <td>{formatMoney(p.price, p.currency)}</td>
                  <td>{p.stockQuantity}</td>
                </tr>
              ))}
            </tbody>
          </table>

          <h2>Orders</h2>
          <p className="muted small">
            Try it in the playground or the customer chat: “Where is my order SS-10421? My email is alex.morgan@example.com”.
          </p>
          <table className="card table">
            <thead>
              <tr>
                <th>Order</th>
                <th>Customer</th>
                <th>Status</th>
                <th>Items</th>
                <th>Total</th>
                <th>Delivery</th>
              </tr>
            </thead>
            <tbody>
              {state.orders.map((o) => (
                <tr key={o.id}>
                  <td>
                    {o.orderNumber}
                    <div className="muted small">{new Date(o.placedAtUtc).toLocaleDateString()}</div>
                  </td>
                  <td>
                    {o.customerName}
                    <div className="muted small">{o.customerEmail}</div>
                  </td>
                  <td>
                    <span className={`badge badge-order-${o.status.toLowerCase()}`}>{o.status}</span>
                  </td>
                  <td>{o.items.map((i) => `${i.name} × ${i.quantity}`).join(', ')}</td>
                  <td>{formatMoney(o.total, o.currency)}</td>
                  <td className="muted small">
                    {o.estimatedDelivery && <div>ETA {o.estimatedDelivery}</div>}
                    {o.carrier && (
                      <div>
                        {o.carrier} {o.trackingNumber}
                      </div>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </section>
  )
}
