import { SpanKind, SpanStatusCode } from '@opentelemetry/api'
import { injectTraceHeaders, webTracer } from './telemetry'
import type {
  Order,
  OrderPage,
  ProductPage,
  TraceEntry,
  User,
} from './types'

type ProblemShape = {
  title?: string
  detail?: string
  code?: string
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  readonly status: number
  readonly code: string
  readonly detail: string
  readonly errors: Record<string, string[]>
  readonly requestId: string
  readonly traceId: string

  constructor(options: {
    message: string
    status: number
    code: string
    detail: string
    errors?: Record<string, string[]>
    requestId: string
    traceId: string
  }) {
    super(options.message)
    this.name = 'ApiError'
    this.status = options.status
    this.code = options.code
    this.detail = options.detail
    this.errors = options.errors ?? {}
    this.requestId = options.requestId
    this.traceId = options.traceId
  }
}

type TraceSink = (entry: TraceEntry) => void

let traceSink: TraceSink | null = null

export function subscribeToTraces(sink: TraceSink): () => void {
  traceSink = sink
  return () => {
    if (traceSink === sink) {
      traceSink = null
    }
  }
}

type RequestOptions = {
  body?: unknown
  scenario?: string
  idempotencyKey?: string
}

async function apiRequest<T>(
  method: 'GET' | 'POST',
  path: string,
  route: string,
  options: RequestOptions = {},
): Promise<T> {
  const started = performance.now()
  const span = webTracer.startSpan(`${method} ${route}`, {
    kind: SpanKind.CLIENT,
    attributes: {
      'http.request.method': method,
      'http.route': route,
      'url.path': path.split('?')[0],
      ...(options.scenario ? { 'demo.scenario': options.scenario } : {}),
    },
  })
  const traceId = span.spanContext().traceId
  const requestId = crypto.randomUUID()
  const headers: Record<string, string> = {
    Accept: 'application/json',
    ...injectTraceHeaders(span),
    'X-Request-ID': requestId,
  }

  if (options.scenario) {
    headers['X-Demo-Scenario'] = options.scenario
  }
  if (options.idempotencyKey) {
    headers['Idempotency-Key'] = options.idempotencyKey
  }
  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json'
  }

  let status = 0
  let failure: string | null = null

  try {
    let response: Response
    try {
      response = await fetch(path, {
        method,
        headers,
        body: options.body === undefined ? undefined : JSON.stringify(options.body),
      })
    } catch (cause) {
      const error = cause instanceof Error ? cause : new Error(String(cause))
      span.recordException(error)
      span.setStatus({ code: SpanStatusCode.ERROR, message: error.message })
      failure = 'The API could not be reached.'
      throw new ApiError({
        message: 'The API could not be reached. Check that the gateway is running.',
        status: 0,
        code: 'network_error',
        detail: error.message,
        requestId,
        traceId,
      })
    }

    status = response.status
    span.setAttribute('http.response.status_code', status)

    const text = await response.text()
    let payload: unknown = undefined
    if (text.length > 0) {
      try {
        payload = JSON.parse(text)
      } catch {
        payload = undefined
      }
    }

    if (!response.ok) {
      const problem = (payload ?? {}) as ProblemShape
      const detail =
        problem.detail ??
        problem.title ??
        `The request failed with status ${status}.`
      const error = new ApiError({
        message: problem.title ?? `Request failed (${status})`,
        status,
        code: problem.code ?? 'request_failed',
        detail,
        errors: problem.errors,
        requestId,
        traceId,
      })
      failure = detail
      span.recordException(error)
      span.setStatus({ code: SpanStatusCode.ERROR, message: detail })
      throw error
    }

    span.setStatus({ code: SpanStatusCode.OK })
    return payload as T
  } finally {
    span.end()
    traceSink?.({
      id: `${requestId}-${Date.now()}`,
      method,
      route,
      status,
      durationMs: Math.max(0, Math.round(performance.now() - started)),
      requestId,
      traceId,
      scenario: options.scenario ?? null,
      error: failure,
      at: Date.now(),
    })
  }
}

export const api = {
  listUsers: () =>
    apiRequest<User[]>('GET', '/api/users?limit=100', '/api/users'),
  listProducts: () =>
    apiRequest<ProductPage>('GET', '/api/products?pageSize=100', '/api/products'),
  listOrders: (userId: string | null) => {
    const query = userId
      ? `/api/orders?userId=${encodeURIComponent(userId)}&pageSize=50`
      : '/api/orders?pageSize=50'
    return apiRequest<OrderPage>('GET', query, '/api/orders')
  },
  getOrder: (orderId: string) =>
    apiRequest<Order>(
      'GET',
      `/api/orders/${encodeURIComponent(orderId)}`,
      '/api/orders/{id}',
    ),
  createOrder: (
    body: { userId: string; items: { productId: string; quantity: number }[] },
    idempotencyKey: string,
    scenario: string,
  ) =>
    apiRequest<Order>('POST', '/api/orders', '/api/orders', {
      body,
      idempotencyKey,
      scenario: scenario || undefined,
    }),
}
