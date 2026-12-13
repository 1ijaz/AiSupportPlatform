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

export const storeApi = {
  products: (signal?: AbortSignal) => httpClient.get<Product[]>('/api/store/products', signal),
  loadSampleData: () => httpClient.post<void>('/api/store/sample-data', {}),
  deleteData: () => httpClient.delete('/api/store/data'),
}

export function formatMoney(amount: number, currency: string) {
  return new Intl.NumberFormat(undefined, { style: 'currency', currency }).format(amount)
}
