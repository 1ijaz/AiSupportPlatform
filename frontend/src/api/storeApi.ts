import { httpClient } from './httpClient'

// Mirrors Features/Store/StoreController.cs: the live store data the assistant's tools read.

export interface Product {
  id: string
  sku: string
  name: string
  description: string | null
  price: number
  currency: string
  stockQuantity: number
}

export type OrderStatus = 'Processing' | 'Shipped' | 'Delivered' | 'Cancelled' | 'Refunded'

export interface OrderItem {
  sku: string
  name: string
  quantity: number
  unitPrice: number
}

export interface Order {
  id: string
  orderNumber: string
  customerName: string
  customerEmail: string
  status: OrderStatus
  items: OrderItem[]
  total: number
  currency: string
  placedAtUtc: string
  estimatedDelivery: string | null
  carrier: string | null
  trackingNumber: string | null
}

export const storeApi = {
  products: (signal?: AbortSignal) => httpClient.get<Product[]>('/api/store/products', signal),
  orders: (signal?: AbortSignal) => httpClient.get<Order[]>('/api/store/orders', signal),
  loadSampleData: () => httpClient.post<void>('/api/store/sample-data', {}),
  deleteData: () => httpClient.delete('/api/store/data'),
}

export function formatMoney(amount: number, currency: string) {
  return new Intl.NumberFormat(undefined, { style: 'currency', currency }).format(amount)
}
