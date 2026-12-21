export type Product = {
  id: string
  sku: string
  name: string
  category: string
  price: number
  stockQuantity: number
}

export type ProductPage = {
  items: Product[]
  total: number
  page: number
  pageSize: number
}

export type User = {
  id: string
  name: string
  email: string
  createdAtUtc: string
}

export type OrderItem = {
  productId: string
  sku: string
  productName: string
  unitPrice: number
  quantity: number
  lineTotal: number
}

export type Order = {
  id: string
  userId: string
  totalAmount: number
  currency: string
  createdAtUtc: string
  items: OrderItem[]
}

export type OrderSummary = {
  id: string
  userId: string
  totalAmount: number
  currency: string
  itemCount: number
  createdAtUtc: string
}

export type OrderPage = {
  items: OrderSummary[]
  total: number
  page: number
  pageSize: number
}

export type ScenarioId =
  | ''
  | 'slow-product'
  | 'product-error'
  | 'slow-order'
  | 'order-error'

export type TraceEntry = {
  id: string
  method: string
  route: string
  status: number
  durationMs: number
  requestId: string
  traceId: string
  scenario: string | null
  error: string | null
  at: number
}
