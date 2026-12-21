import { useEffect, useMemo, useRef, useState } from 'react'
import { ApiError, api, subscribeToTraces } from './api'
import { ProductArt } from './components/ProductArt'
import { TraceDock } from './components/TraceDock'
import type {
  Order,
  OrderSummary,
  Product,
  ScenarioId,
  TraceEntry,
  User,
} from './types'

type View = 'shop' | 'orders' | 'lab'
type OrderScope = 'user' | 'all'

type UiError = {
  title: string
  detail: string
  code?: string
  status?: number
  requestId?: string
  traceId?: string
  fieldErrors?: string[]
}

type ScenarioOption = {
  id: ScenarioId
  label: string
  tag: string
  effect: string
  signal: string
}

const SCENARIOS: ScenarioOption[] = [
  {
    id: '',
    label: 'Clean run',
    tag: 'No fault',
    effect: 'No scenario header is sent. The order resolves at normal speed.',
    signal: 'outcome=created',
  },
  {
    id: 'slow-product',
    label: 'Slow product lookup',
    tag: '+1.5 s',
    effect:
      'The Products service delays /internal/products/lookup by 1,500 ms while Orders validates the basket.',
    signal: 'demo.scenario=slow-product',
  },
  {
    id: 'product-error',
    label: 'Product service error',
    tag: 'HTTP 503',
    effect:
      'The Products lookup fails with a 503. Orders returns dependency_unavailable and stores nothing.',
    signal: 'failure.reason=dependency_unavailable',
  },
  {
    id: 'slow-order',
    label: 'Slow order request',
    tag: '+1.5 s',
    effect:
      'The Orders service delays every /api/orders request by 1,500 ms before creating the order.',
    signal: 'demo.scenario=slow-order',
  },
  {
    id: 'order-error',
    label: 'Order service error',
    tag: 'HTTP 503',
    effect:
      'The Orders service rejects /api/orders with a 503 before validation runs. No order is stored.',
    signal: 'demo.scenario=order-error',
  },
]

const NAV_ITEMS: { id: View; label: string }[] = [
  { id: 'shop', label: 'Shop' },
  { id: 'orders', label: 'Orders' },
  { id: 'lab', label: 'Scenario lab' },
]

const moneyFormatter = new Intl.NumberFormat('en-US', {
  style: 'currency',
  currency: 'USD',
})

const dateFormatter = new Intl.DateTimeFormat('en-US', {
  month: 'short',
  day: 'numeric',
  year: 'numeric',
  hour: 'numeric',
  minute: '2-digit',
})

function freshIdempotencyKey(): string {
  return `web-${crypto.randomUUID()}`
}

function money(value: number): string {
  return moneyFormatter.format(value)
}

function formatDate(value: string): string {
  return dateFormatter.format(new Date(value))
}

function toUiError(cause: unknown): UiError {
  if (cause instanceof ApiError) {
    return {
      title: cause.message,
      detail: cause.detail,
      code: cause.code,
      status: cause.status,
      requestId: cause.requestId,
      traceId: cause.traceId,
      fieldErrors: Object.values(cause.errors).flat(),
    }
  }
  return {
    title: 'Something went wrong',
    detail: cause instanceof Error ? cause.message : String(cause),
  }
}

function initials(name: string): string {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0]?.toUpperCase() ?? '')
    .join('')
}

function ErrorNote({
  error,
  compact = false,
  onRetry,
}: {
  error: UiError
  compact?: boolean
  onRetry?: () => void
}) {
  return (
    <div className={`error-note ${compact ? 'is-compact' : ''}`} role="alert">
      <div className="error-note-copy">
        <strong>{error.title}</strong>
        <p>{error.detail}</p>
        {error.fieldErrors && error.fieldErrors.length > 0 && (
          <ul>
            {error.fieldErrors.map((message) => (
              <li key={message}>{message}</li>
            ))}
          </ul>
        )}
        {(error.code || error.requestId) && (
          <div className="error-meta">
            {error.code && (
              <span>
                {error.code}
                {error.status ? ` · HTTP ${error.status}` : ''}
              </span>
            )}
            {error.requestId && <code>req {error.requestId.slice(0, 8)}</code>}
            {error.traceId && <code>trace {error.traceId.slice(0, 12)}</code>}
          </div>
        )}
      </div>
      {onRetry && (
        <button type="button" className="btn btn-small btn-ghost" onClick={onRetry}>
          Try again
        </button>
      )}
    </div>
  )
}

function App() {
  const [view, setView] = useState<View>('shop')
  const [users, setUsers] = useState<User[]>([])
  const [products, setProducts] = useState<Product[]>([])
  const [shopLoading, setShopLoading] = useState(true)
  const [shopError, setShopError] = useState<UiError | null>(null)
  const [reloadKey, setReloadKey] = useState(0)
  const [selectedUserId, setSelectedUserId] = useState(
    () => window.localStorage.getItem('stockroom.userId') ?? '',
  )
  const [category, setCategory] = useState('All')
  const [search, setSearch] = useState('')
  const [cart, setCart] = useState<Record<string, number>>({})
  const [cartOpen, setCartOpen] = useState(false)
  const [scenario, setScenario] = useState<ScenarioId>('')
  const [toast, setToast] = useState<string | null>(null)
  const toastTimer = useRef<number | undefined>(undefined)

  const [submitting, setSubmitting] = useState(false)
  const checkoutInFlight = useRef(false)
  const [checkoutError, setCheckoutError] = useState<UiError | null>(null)
  const [lastOrder, setLastOrder] = useState<Order | null>(null)
  const [idempotencyKey, setIdempotencyKey] = useState(freshIdempotencyKey)

  const [orders, setOrders] = useState<OrderSummary[]>([])
  const [ordersTotal, setOrdersTotal] = useState(0)
  const [ordersLoading, setOrdersLoading] = useState(false)
  const [ordersError, setOrdersError] = useState<UiError | null>(null)
  const [ordersRefresh, setOrdersRefresh] = useState(0)
  const [orderScope, setOrderScope] = useState<OrderScope>('user')
  const [expandedOrderId, setExpandedOrderId] = useState<string | null>(null)
  const [orderDetails, setOrderDetails] = useState<Record<string, Order>>({})
  const [orderDetailLoading, setOrderDetailLoading] = useState<string | null>(null)
  const [orderDetailError, setOrderDetailError] = useState<UiError | null>(null)

  const [traceEntries, setTraceEntries] = useState<TraceEntry[]>([])
  const [traceOpen, setTraceOpen] = useState(false)

  useEffect(() => subscribeToTraces((entry) => {
    setTraceEntries((current) => [entry, ...current].slice(0, 14))
  }), [])

  useEffect(() => () => window.clearTimeout(toastTimer.current), [])

  useEffect(() => {
    let cancelled = false

    Promise.all([api.listUsers(), api.listProducts()])
      .then(([userList, productPage]) => {
        if (cancelled) return
        setUsers(userList)
        setProducts(productPage.items)
        setSelectedUserId((current) => {
          if (current && userList.some((user) => user.id === current)) {
            return current
          }
          return userList[0]?.id ?? ''
        })
      })
      .catch((cause: unknown) => {
        if (!cancelled) setShopError(toUiError(cause))
      })
      .finally(() => {
        if (!cancelled) setShopLoading(false)
      })

    return () => {
      cancelled = true
    }
  }, [reloadKey])

  useEffect(() => {
    if (selectedUserId) {
      window.localStorage.setItem('stockroom.userId', selectedUserId)
    }
  }, [selectedUserId])

  useEffect(() => {
    if (view !== 'orders') return
    const requestedUserId = orderScope === 'user' ? selectedUserId : null
    if (orderScope === 'user' && !requestedUserId) return

    let cancelled = false

    api
      .listOrders(requestedUserId)
      .then((page) => {
        if (cancelled) return
        setOrders(page.items)
        setOrdersTotal(page.total)
      })
      .catch((cause: unknown) => {
        if (!cancelled) setOrdersError(toUiError(cause))
      })
      .finally(() => {
        if (!cancelled) setOrdersLoading(false)
      })

    return () => {
      cancelled = true
    }
  }, [view, orderScope, selectedUserId, ordersRefresh])

  useEffect(() => {
    if (!cartOpen) return
    const previousOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setCartOpen(false)
    }
    window.addEventListener('keydown', onKeyDown)
    return () => {
      document.body.style.overflow = previousOverflow
      window.removeEventListener('keydown', onKeyDown)
    }
  }, [cartOpen])

  const selectedUser = users.find((user) => user.id === selectedUserId) ?? null
  const activeScenario =
    SCENARIOS.find((option) => option.id === scenario) ?? SCENARIOS[0]
  const hasOrderScopeUser = orderScope === 'all' || Boolean(selectedUserId)
  const visibleOrders = hasOrderScopeUser ? orders : []
  const visibleOrdersTotal = hasOrderScopeUser ? ordersTotal : 0
  const visibleOrdersError = hasOrderScopeUser ? ordersError : null
  const visibleOrdersLoading = hasOrderScopeUser && ordersLoading

  const categories = useMemo(
    () => ['All', ...Array.from(new Set(products.map((product) => product.category)))],
    [products],
  )

  const filteredProducts = useMemo(() => {
    const term = search.trim().toLowerCase()
    return products.filter((product) => {
      const matchesCategory = category === 'All' || product.category === category
      const matchesSearch =
        term.length === 0 ||
        product.name.toLowerCase().includes(term) ||
        product.sku.toLowerCase().includes(term)
      return matchesCategory && matchesSearch
    })
  }, [products, category, search])

  const featuredProducts = useMemo(() => {
    const picks = ['KIT-001', 'LGT-001', 'CLN-001']
    return picks
      .map((sku) => products.find((product) => product.sku === sku))
      .filter((product): product is Product => product !== undefined)
  }, [products])

  const cartLines = useMemo(() => {
    const lines: { product: Product; quantity: number }[] = []
    for (const product of products) {
      const quantity = cart[product.id]
      if (quantity) lines.push({ product, quantity })
    }
    return lines
  }, [cart, products])

  const cartCount = cartLines.reduce((sum, line) => sum + line.quantity, 0)
  const cartTotal = cartLines.reduce(
    (sum, line) => sum + line.product.price * line.quantity,
    0,
  )
  function resetIdempotencyKey() {
    setIdempotencyKey(freshIdempotencyKey())
  }

  function notify(message: string) {
    setToast(message)
    window.clearTimeout(toastTimer.current)
    toastTimer.current = window.setTimeout(() => setToast(null), 2200)
  }

  function goTo(nextView: View) {
    if (nextView === 'orders' && view !== 'orders') {
      setOrdersError(null)
      setOrdersLoading(true)
    }
    setView(nextView)
    window.scrollTo({ top: 0, behavior: 'auto' })
  }

  function addToCart(product: Product) {
    setCart((current) => ({
      ...current,
      [product.id]: Math.min(99, (current[product.id] ?? 0) + 1),
    }))
    setLastOrder(null)
    setCheckoutError(null)
    resetIdempotencyKey()
    notify(`${product.name} added to cart`)
  }

  function setQuantity(productId: string, quantity: number) {
    setCart((current) => {
      const next = { ...current }
      if (quantity <= 0) {
        delete next[productId]
      } else {
        next[productId] = Math.min(99, quantity)
      }
      return next
    })
    setCheckoutError(null)
    resetIdempotencyKey()
  }

  function changeOrderScope(nextScope: OrderScope) {
    if (nextScope === orderScope) return
    setOrderScope(nextScope)
    setExpandedOrderId(null)
    setOrdersError(null)
    setOrdersLoading(true)
  }

  function refreshOrders() {
    setOrdersError(null)
    setOrdersLoading(true)
    setOrdersRefresh((value) => value + 1)
  }

  function openCart() {
    setCheckoutError(null)
    setCartOpen(true)
  }

  async function placeOrder() {
    if (!selectedUserId || cartLines.length === 0 || checkoutInFlight.current) {
      return
    }

    checkoutInFlight.current = true
    setSubmitting(true)
    setCheckoutError(null)

    try {
      const order = await api.createOrder(
        {
          userId: selectedUserId,
          items: cartLines.map((line) => ({
            productId: line.product.id,
            quantity: line.quantity,
          })),
        },
        idempotencyKey,
        scenario,
      )
      setLastOrder(order)
      setOrderDetails((current) => ({ ...current, [order.id]: order }))
      setCart({})
      resetIdempotencyKey()
      setOrdersRefresh((value) => value + 1)
      if (view === 'orders') {
        setOrdersError(null)
        setOrdersLoading(true)
      }
      notify('Order placed')
    } catch (cause) {
      setCheckoutError(toUiError(cause))
    } finally {
      checkoutInFlight.current = false
      setSubmitting(false)
    }
  }

  function handleUserChange(userId: string) {
    setSelectedUserId(userId)
    setExpandedOrderId(null)
    setLastOrder(null)
    setCheckoutError(null)
    resetIdempotencyKey()
    setOrdersError(null)
    setOrdersLoading(true)
  }

  async function toggleOrder(orderId: string) {
    if (expandedOrderId === orderId) {
      setExpandedOrderId(null)
      return
    }

    setExpandedOrderId(orderId)
    setOrderDetailError(null)

    if (orderDetails[orderId]) return

    setOrderDetailLoading(orderId)
    try {
      const detail = await api.getOrder(orderId)
      setOrderDetails((current) => ({ ...current, [detail.id]: detail }))
    } catch (cause) {
      setOrderDetailError(toUiError(cause))
    } finally {
      setOrderDetailLoading((current) => (current === orderId ? null : current))
    }
  }

  function userName(userId: string): string {
    return users.find((user) => user.id === userId)?.name ?? 'Unknown shopper'
  }

  function openLastOrder() {
    if (!lastOrder) return
    setCartOpen(false)
    setLastOrder(null)
    setOrdersError(null)
    setOrdersLoading(true)
    setOrdersRefresh((value) => value + 1)
    setView('orders')
    setOrderScope('user')
    setExpandedOrderId(lastOrder.id)
    setOrderDetailError(null)
    window.scrollTo({ top: 0, behavior: 'auto' })
  }

  return (
    <div className="page">
      <div className="announce">
        <div className="container announce-inner">
          <p>
            <span className="announce-dot" aria-hidden="true" />
            Demo storefront · every API call is traced end to end
          </p>
          <button
            type="button"
            className="announce-link"
            onClick={() => setTraceOpen(true)}
          >
            Open trace stream
          </button>
        </div>
      </div>

      <header className="site-header">
        <div className="container header-inner">
          <button
            type="button"
            className="brand"
            onClick={() => goTo('shop')}
            aria-label="Stockroom home"
          >
            <span className="brand-mark" aria-hidden="true">
              <span />
            </span>
            <span className="brand-word">STOCKROOM</span>
          </button>

          <nav className="main-nav" aria-label="Primary">
            {NAV_ITEMS.map((item) => (
              <button
                key={item.id}
                type="button"
                className={`nav-link ${view === item.id ? 'is-active' : ''}`}
                onClick={() => goTo(item.id)}
                aria-current={view === item.id ? 'page' : undefined}
              >
                {item.label}
                {item.id === 'lab' && scenario !== '' && (
                  <span className="nav-dot" aria-label="scenario active" />
                )}
              </button>
            ))}
          </nav>

          <div className="header-actions">
            <label className="user-picker">
              <span className="user-avatar" aria-hidden="true">
                {selectedUser ? initials(selectedUser.name) : '··'}
              </span>
              <span className="user-picker-copy">
                <span className="user-picker-label">Shopping as</span>
                <select
                  value={selectedUserId}
                  onChange={(event) => handleUserChange(event.target.value)}
                  disabled={users.length === 0}
                  aria-label="Demo shopper"
                >
                  {users.length === 0 && (
                    <option value="">
                      {shopLoading ? 'Loading shoppers…' : 'No demo users'}
                    </option>
                  )}
                  {users.map((user) => (
                    <option key={user.id} value={user.id}>
                      {user.name}
                    </option>
                  ))}
                </select>
              </span>
            </label>

            <button
              type="button"
              className="cart-button"
              onClick={openCart}
              aria-label={`Open cart, ${cartCount} items`}
            >
              <span className="cart-button-label">Cart</span>
              <span className="cart-count">{cartCount}</span>
            </button>
          </div>
        </div>
      </header>

      {view === 'shop' && (
        <main>
          <section className="hero">
            <div className="container hero-grid">
              <div className="hero-copy">
                <p className="eyebrow">
                  <span aria-hidden="true" />
                  Home utilities, plainly stocked
                </p>
                <h1>
                  <span className="hero-line">Everything</span>{' '}
                  <span className="hero-line">a home needs</span>{' '}
                  <span className="hero-line hero-em">to run.</span>
                </h1>
                <p className="hero-lede">
                  Kettles, lamps, mops and the rest of it. {products.length || 38}{' '}
                  genuinely useful things for the rooms you actually live in—chosen
                  once, priced honestly.
                </p>
                <div className="hero-actions">
                  <a href="#catalogue" className="btn btn-primary">
                    Shop the catalogue <span aria-hidden="true">↓</span>
                  </a>
                  <button
                    type="button"
                    className="btn btn-ghost"
                    onClick={() => goTo('lab')}
                  >
                    Break something on purpose <span aria-hidden="true">→</span>
                  </button>
                </div>
              </div>

              <aside className="shelf" aria-label="Featured home utilities">
                <div className="shelf-head">
                  <span className="shelf-kicker">The everyday shelf</span>
                  <span className="shelf-tag">3 picks</span>
                </div>
                <div className="shelf-list">
                  {featuredProducts.map((product) => (
                    <article className="shelf-item" key={product.id}>
                      <ProductArt
                        category={product.category}
                        sku={product.sku}
                        compact
                      />
                      <div className="shelf-item-copy">
                        <span className="shelf-item-cat">{product.category}</span>
                        <h2>{product.name}</h2>
                        <span className="shelf-item-price">
                          {money(product.price)}
                        </span>
                      </div>
                      <button
                        type="button"
                        className="shelf-add"
                        onClick={() => addToCart(product)}
                        aria-label={`Add ${product.name} to cart`}
                      >
                        +
                      </button>
                    </article>
                  ))}
                  {shopLoading &&
                    featuredProducts.length === 0 &&
                    [0, 1, 2].map((slot) => (
                      <div className="shelf-item shelf-skeleton" key={slot}>
                        <span className="skeleton-block skeleton-square" />
                        <span className="shelf-skeleton-lines">
                          <span className="skeleton-block skeleton-line short" />
                          <span className="skeleton-block skeleton-line" />
                        </span>
                      </div>
                    ))}
                  {!shopLoading && featuredProducts.length === 0 && (
                    <p className="shelf-empty">
                      The shelf fills up once the catalogue is reachable.
                    </p>
                  )}
                </div>
              </aside>
            </div>
          </section>

          <section className="catalogue container" id="catalogue">
            <div className="catalogue-head">
              <div>
                <p className="eyebrow eyebrow-dark">
                  <span aria-hidden="true" />
                  The catalogue
                </p>
                <h2>Useful, room by room.</h2>
              </div>
              <p className="catalogue-count">
                {filteredProducts.length} of {products.length} items
                {category !== 'All' ? ` in ${category}` : ''}
              </p>
            </div>

            <div className="catalogue-tools">
              <div
                className="category-chips"
                role="group"
                aria-label="Filter by category"
              >
                {categories.map((item) => (
                  <button
                    key={item}
                    type="button"
                    className={`chip ${category === item ? 'is-active' : ''}`}
                    onClick={() => setCategory(item)}
                    aria-pressed={category === item}
                  >
                    {item}
                  </button>
                ))}
              </div>
              <label className="search-field">
                <span className="sr-only">Search catalogue</span>
                <input
                  type="search"
                  value={search}
                  onChange={(event) => setSearch(event.target.value)}
                  placeholder="Search name or SKU"
                />
              </label>
            </div>

            {shopError && (
              <ErrorNote
                error={shopError}
                onRetry={() => {
                  setShopError(null)
                  setShopLoading(true)
                  setReloadKey((value) => value + 1)
                }}
              />
            )}

            {shopLoading ? (
              <div className="product-grid" aria-label="Loading products">
                {Array.from({ length: 8 }).map((_, index) => (
                  <div className="product-card product-skeleton" key={index}>
                    <span className="skeleton-block skeleton-art" />
                    <span className="skeleton-block skeleton-line short" />
                    <span className="skeleton-block skeleton-line" />
                  </div>
                ))}
              </div>
            ) : filteredProducts.length > 0 ? (
              <div className="product-grid">
                {filteredProducts.map((product) => (
                  <article className="product-card" key={product.id}>
                    <ProductArt category={product.category} sku={product.sku} />
                    <div className="product-body">
                      <div className="product-topline">
                        <span>{product.category}</span>
                        <span>{product.stockQuantity} in stock</span>
                      </div>
                      <h3>{product.name}</h3>
                      <div className="product-buy">
                        <span className="price">{money(product.price)}</span>
                        <button
                          type="button"
                          className="add-button"
                          onClick={() => addToCart(product)}
                          aria-label={`Add ${product.name} to cart`}
                        >
                          Add <span aria-hidden="true">+</span>
                        </button>
                      </div>
                    </div>
                  </article>
                ))}
              </div>
            ) : (
              !shopError && (
                <div className="empty-state catalogue-empty">
                  <h3>No matches on this shelf.</h3>
                  <p>
                    {search.trim()
                      ? `Nothing matches “${search.trim()}” in ${category === 'All' ? 'the catalogue' : category}.`
                      : 'Try another category or clear the filters.'}
                  </p>
                  <button
                    type="button"
                    className="btn btn-small btn-ghost"
                    onClick={() => {
                      setCategory('All')
                      setSearch('')
                    }}
                  >
                    Clear filters
                  </button>
                </div>
              )
            )}
          </section>
        </main>
      )}

      {view === 'orders' && (
        <main className="workspace container">
          <div className="workspace-head">
            <div>
              <p className="eyebrow eyebrow-dark">
                <span aria-hidden="true" />
                Orders
              </p>
              <h1>What the shop has recorded.</h1>
              <p className="workspace-lede">
                Orders live in the Orders service, keyed by the shopper who placed
                them. Open a row to see the price lines captured at checkout.
              </p>
            </div>
            <div className="segmented" role="group" aria-label="Order scope">
              <button
                type="button"
                className={orderScope === 'user' ? 'is-active' : ''}
                onClick={() => changeOrderScope('user')}
                aria-pressed={orderScope === 'user'}
              >
                This shopper
              </button>
              <button
                type="button"
                className={orderScope === 'all' ? 'is-active' : ''}
                onClick={() => changeOrderScope('all')}
                aria-pressed={orderScope === 'all'}
              >
                Everyone
              </button>
            </div>
          </div>

          <div className="orders-meta">
            <span>
              {orderScope === 'user'
                ? selectedUser
                  ? `${selectedUser.name} · ${visibleOrdersTotal} order${visibleOrdersTotal === 1 ? '' : 's'}`
                  : 'No shopper selected'
                : `All shoppers · ${visibleOrdersTotal} orders`}
            </span>
            <button
              type="button"
              className="text-button"
              onClick={refreshOrders}
              disabled={visibleOrdersLoading || !hasOrderScopeUser}
            >
              Refresh
            </button>
          </div>

          {visibleOrdersError && <ErrorNote error={visibleOrdersError} />}

          {visibleOrdersLoading ? (
            <div className="orders-list" aria-label="Loading orders">
              {Array.from({ length: 4 }).map((_, index) => (
                <div className="order-card order-skeleton" key={index}>
                  <span className="skeleton-block skeleton-line short" />
                  <span className="skeleton-block skeleton-line" />
                  <span className="skeleton-block skeleton-line short" />
                </div>
              ))}
            </div>
          ) : visibleOrders.length === 0 ? (
            <div className="empty-state orders-empty">
              <h3>
                {orderScope === 'user'
                  ? 'No orders for this shopper yet.'
                  : 'No orders have been recorded yet.'}
              </h3>
              <p>
                Place one from the shop and it will appear here—complete with the
                request ID from its checkout call.
              </p>
              <button
                type="button"
                className="btn btn-primary"
                onClick={() => goTo('shop')}
              >
                Start shopping
              </button>
            </div>
          ) : (
            <div className="orders-list">
              {visibleOrders.map((order) => {
                const expanded = expandedOrderId === order.id
                const detail = orderDetails[order.id]
                return (
                  <article
                    className={`order-card ${expanded ? 'is-open' : ''}`}
                    key={order.id}
                  >
                    <button
                      type="button"
                      className="order-summary"
                      onClick={() => toggleOrder(order.id)}
                      aria-expanded={expanded}
                      aria-controls={`order-detail-${order.id}`}
                    >
                      <span className="order-cell order-id">
                        <span className="order-label">Order</span>
                        <code>{order.id.slice(0, 8)}</code>
                      </span>
                      <span className="order-cell order-date">
                        {formatDate(order.createdAtUtc)}
                      </span>
                      <span className="order-cell order-shopper">
                        {userName(order.userId)}
                      </span>
                      <span className="order-cell order-items">
                        {order.itemCount} {order.itemCount === 1 ? 'item' : 'items'}
                      </span>
                      <span className="order-cell order-total">
                        {money(order.totalAmount)}
                      </span>
                      <span className="order-toggle" aria-hidden="true">
                        {expanded ? '−' : '+'}
                      </span>
                    </button>

                    {expanded && (
                      <div
                        className="order-detail"
                        id={`order-detail-${order.id}`}
                      >
                        {orderDetailError && <ErrorNote error={orderDetailError} compact />}
                        {!detail && !orderDetailError && (
                          <p className="order-detail-note">
                            {orderDetailLoading === order.id
                              ? 'Loading order lines…'
                              : 'Fetching order…'}
                          </p>
                        )}
                        {detail && (
                          <>
                            <div className="order-detail-top">
                              <span>
                                Full order ID <code>{detail.id}</code>
                              </span>
                              <span>{formatDate(detail.createdAtUtc)}</span>
                            </div>
                            <ul className="order-lines">
                              {detail.items.map((item) => (
                                <li key={`${item.productId}-${item.sku}`}>
                                  <span className="line-copy">
                                    <strong>{item.productName}</strong>
                                    <span>
                                      {item.sku} · {item.quantity} ×{' '}
                                      {money(item.unitPrice)}
                                    </span>
                                  </span>
                                  <span className="line-total">
                                    {money(item.lineTotal)}
                                  </span>
                                </li>
                              ))}
                            </ul>
                            <div className="order-detail-foot">
                              <span>Total</span>
                              <strong>{money(detail.totalAmount)}</strong>
                            </div>
                          </>
                        )}
                      </div>
                    )}
                  </article>
                )
              })}
            </div>
          )}
        </main>
      )}

      {view === 'lab' && (
        <main className="workspace container">
          <div className="lab-head">
            <p className="eyebrow eyebrow-dark">
              <span aria-hidden="true" />
              Scenario lab
            </p>
            <h1>
              Break things <span className="lab-em">on purpose.</span>
            </h1>
            <p className="workspace-lede">
              Choose a fault, then place an order. The gateway forwards the scenario
              header only in this demo, and the target service injects a deterministic
              delay or 503. The choice resets when you reload.
            </p>
          </div>

          <div className="lab-grid">
            {SCENARIOS.map((option) => {
              const active = scenario === option.id
              return (
                <button
                  key={option.id || 'clean'}
                  type="button"
                  className={`scenario-card ${active ? 'is-active' : ''}`}
                  onClick={() => setScenario(option.id)}
                  aria-pressed={active}
                >
                  <span className="scenario-top">
                    <span className="scenario-radio" aria-hidden="true" />
                    <span className="scenario-tag">{option.tag}</span>
                  </span>
                  <strong>{option.label}</strong>
                  <span className="scenario-effect">{option.effect}</span>
                  <code>{option.signal}</code>
                </button>
              )
            })}
          </div>

          <div className="lab-foot">
            <div className="lab-active">
              <span className="lab-foot-label">Active on the next order</span>
              <strong>{activeScenario.label}</strong>
              <code>{activeScenario.signal}</code>
            </div>
            <button
              type="button"
              className="btn btn-primary"
              onClick={() => {
                setView('shop')
                window.scrollTo({ top: 0, behavior: 'auto' })
                if (cartCount > 0) {
                  setCartOpen(true)
                } else {
                  notify('Add an item to your cart, then check out to test this scenario.')
                }
              }}
            >
              {cartCount > 0 ? 'Review cart & test order' : 'Pick something to order'}{' '}
              <span aria-hidden="true">→</span>
            </button>
          </div>
          <p className="lab-hint">
            Faults apply to order placement, not catalogue browsing. The trace stream
            in the corner shows status and duration for every call from this tab.
          </p>
        </main>
      )}

      <footer className="site-footer">
        <div className="container footer-inner">
          <div>
            <span className="brand-word brand-word-footer">STOCKROOM</span>
            <p>
              A working storefront for showing how traces, metrics and logs line up.
              No real payments, no accounts, no stock decremented.
            </p>
          </div>
          <div className="footer-facts">
            <span>ASP.NET Core 11</span>
            <span>OpenTelemetry</span>
            <span>React + TypeScript</span>
          </div>
        </div>
      </footer>

      {cartOpen && (
        <div className="cart-layer">
          <button
            type="button"
            className="cart-backdrop"
            onClick={() => setCartOpen(false)}
            aria-label="Close cart"
          />
          <aside
            className="cart-drawer"
            role="dialog"
            aria-modal="true"
            aria-labelledby="cart-title"
          >
            <header className="cart-head">
              <div>
                <p className="cart-kicker">
                  {lastOrder && cartLines.length === 0
                    ? 'Order confirmed'
                    : 'Your cart'}
                </p>
                <h2 id="cart-title">
                  {lastOrder && cartLines.length === 0
                    ? 'That one is in the books.'
                    : `${cartCount} ${cartCount === 1 ? 'item' : 'items'}, ready when you are.`}
                </h2>
              </div>
              <button
                type="button"
                className="icon-button"
                onClick={() => setCartOpen(false)}
                aria-label="Close cart"
              >
                ×
              </button>
            </header>

            {lastOrder && cartLines.length === 0 ? (
              <div className="cart-success">
                <div className="success-stamp" aria-hidden="true">
                  ✓
                </div>
                <p className="cart-success-lede">
                  The Orders service priced the basket, checked the shopper and
                  products, and stored the order. This is a demo checkout—no payment
                  was taken and stock was not decremented.
                </p>
                <dl className="success-facts">
                  <div>
                    <dt>Order</dt>
                    <dd>
                      <code>{lastOrder.id.slice(0, 8)}</code>
                    </dd>
                  </div>
                  <div>
                    <dt>Shopper</dt>
                    <dd>{userName(lastOrder.userId)}</dd>
                  </div>
                  <div>
                    <dt>Items</dt>
                    <dd>{lastOrder.items.length}</dd>
                  </div>
                  <div>
                    <dt>Total</dt>
                    <dd>{money(lastOrder.totalAmount)}</dd>
                  </div>
                  {scenario && (
                    <div>
                      <dt>Scenario</dt>
                      <dd>
                        <code>{scenario}</code>
                      </dd>
                    </div>
                  )}
                </dl>
                <div className="cart-success-actions">
                  <button
                    type="button"
                    className="btn btn-primary btn-block"
                    onClick={openLastOrder}
                  >
                    View order <span aria-hidden="true">→</span>
                  </button>
                  <button
                    type="button"
                    className="btn btn-ghost btn-block"
                    onClick={() => {
                      setLastOrder(null)
                      setCartOpen(false)
                    }}
                  >
                    Keep shopping
                  </button>
                </div>
              </div>
            ) : cartLines.length === 0 ? (
              <div className="empty-state cart-empty">
                <h3>Nothing in the cart yet.</h3>
                <p>
                  Pick a kettle, a lamp, a very serious vacuum. Useful things live
                  just over there.
                </p>
                <button
                  type="button"
                  className="btn btn-primary"
                  onClick={() => {
                    setCartOpen(false)
                    setView('shop')
                  }}
                >
                  Browse the catalogue
                </button>
              </div>
            ) : (
              <>
                <div className="cart-body">
                  <ul className="cart-lines">
                    {cartLines.map(({ product, quantity }) => (
                      <li className="cart-line" key={product.id}>
                        <div className="cart-line-art">
                          <ProductArt
                            category={product.category}
                            sku={product.sku}
                            compact
                          />
                        </div>
                        <div className="cart-line-copy">
                          <span className="cart-line-meta">{product.sku}</span>
                          <h3>{product.name}</h3>
                          <div className="cart-line-controls">
                            <div
                              className="qty-stepper"
                              role="group"
                              aria-label={`Quantity for ${product.name}`}
                            >
                              <button
                                type="button"
                                onClick={() => setQuantity(product.id, quantity - 1)}
                                aria-label={`Decrease ${product.name} quantity`}
                              >
                                −
                              </button>
                              <span aria-live="polite">{quantity}</span>
                              <button
                                type="button"
                                onClick={() => setQuantity(product.id, quantity + 1)}
                                aria-label={`Increase ${product.name} quantity`}
                              >
                                +
                              </button>
                            </div>
                            <button
                              type="button"
                              className="remove-button"
                              onClick={() => setQuantity(product.id, 0)}
                            >
                              Remove
                            </button>
                          </div>
                        </div>
                        <span className="cart-line-price">
                          {money(product.price * quantity)}
                        </span>
                      </li>
                    ))}
                  </ul>
                </div>

                <footer className="cart-foot">
                  <label className="checkout-user">
                    <span>Ordering as</span>
                    <select
                      value={selectedUserId}
                      onChange={(event) => handleUserChange(event.target.value)}
                      disabled={users.length === 0}
                    >
                      {users.map((user) => (
                        <option key={user.id} value={user.id}>
                          {user.name}
                        </option>
                      ))}
                    </select>
                  </label>

                  {scenario !== '' && (
                    <div className="scenario-banner">
                      <span>
                        Scenario active: <strong>{activeScenario.label}</strong>
                      </span>
                      <button
                        type="button"
                        onClick={() => {
                          setCartOpen(false)
                          goTo('lab')
                        }}
                      >
                        Change
                      </button>
                    </div>
                  )}

                  {checkoutError && <ErrorNote error={checkoutError} compact />}

                  <div className="cart-total-row">
                    <span>Total</span>
                    <strong>{money(cartTotal)}</strong>
                  </div>
                  <p className="cart-policy">
                    Demo checkout · no payment, no stock decrement. Prices are
                    recalculated by the Orders service.
                  </p>
                  <button
                    type="button"
                    className="btn btn-primary btn-block"
                    disabled={submitting || !selectedUserId}
                    onClick={placeOrder}
                  >
                    {submitting ? (
                      <>
                        <span className="spinner" aria-hidden="true" /> Placing
                        order…
                      </>
                    ) : (
                      <>
                        Place order · {money(cartTotal)}{' '}
                        <span aria-hidden="true">→</span>
                      </>
                    )}
                  </button>
                  <p className="idempotency-note">
                    Retry-safe with <code>{idempotencyKey.slice(0, 16)}…</code>
                  </p>
                </footer>
              </>
            )}
          </aside>
        </div>
      )}

      {toast && (
        <div className="toast" role="status" aria-live="polite">
          {toast}
        </div>
      )}

      <TraceDock
        entries={traceEntries}
        open={traceOpen}
        onToggle={() => setTraceOpen((value) => !value)}
      />
    </div>
  )
}

export default App
