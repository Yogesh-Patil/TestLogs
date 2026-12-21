import http from 'k6/http';
import { check } from 'k6';

const BASE_URL = (__ENV.BASE_URL || 'http://localhost:8081').replace(/\/+$/, '');
const requestedScenario = (__ENV.SCENARIO || '').trim();
const scenario = requestedScenario === 'clean' ? '' : requestedScenario;
const supportedScenarios = ['', 'slow-order', 'slow-product', 'product-error', 'order-error'];

if (!supportedScenarios.includes(scenario)) {
  throw new Error(
    `Unsupported SCENARIO "${requestedScenario}". Use one of: clean, slow-order, slow-product, product-error, order-error.`,
  );
}

const scenarioLabel = scenario || 'clean';
const isErrorScenario = scenario === 'product-error' || scenario === 'order-error';
const expectedStatus = isErrorScenario ? 503 : 201;
const expectedErrorCode =
  scenario === 'order-error'
    ? 'demo_injected_fault'
    : scenario === 'product-error'
      ? 'dependency_unavailable'
      : null;
const testId = __ENV.TEST_ID || `${scenarioLabel}-${Date.now()}`;

const thresholds = {
  checks: ['rate>0.99'],
};

if (scenario === '') {
  thresholds.http_req_failed = ['rate<0.01'];
  thresholds.http_req_duration = ['p(95)<1000'];
}

export const options = {
  scenarios: {
    checkout: {
      executor: 'constant-arrival-rate',
      rate: Number(__ENV.RATE || 5),
      timeUnit: '1s',
      duration: __ENV.DURATION || '3m',
      preAllocatedVUs: Number(__ENV.VUS || 20),
      maxVUs: Number(__ENV.MAX_VUS || 60),
      gracefulStop: '30s',
      tags: {
        scenario: scenarioLabel,
        testid: testId,
      },
    },
  },
  thresholds,
};

export function setup() {
  const responseHeaders = { Accept: 'application/json' };

  const usersResponse = http.get(`${BASE_URL}/api/users?limit=100`, {
    headers: responseHeaders,
    tags: { endpoint: 'setup-users', testid: testId },
  });
  if (usersResponse.status !== 200) {
    throw new Error(`GET /api/users failed with HTTP ${usersResponse.status}: ${usersResponse.body}`);
  }
  const users = usersResponse.json();
  if (!Array.isArray(users) || users.length === 0) {
    throw new Error('The Users service returned no demo shoppers. Is Seed__Enabled=true and the database ready?');
  }

  const productsResponse = http.get(`${BASE_URL}/api/products?pageSize=100`, {
    headers: responseHeaders,
    tags: { endpoint: 'setup-products', testid: testId },
  });
  if (productsResponse.status !== 200) {
    throw new Error(`GET /api/products failed with HTTP ${productsResponse.status}: ${productsResponse.body}`);
  }
  const page = productsResponse.json();
  if (!page || !Array.isArray(page.items) || page.items.length === 0) {
    throw new Error('The Products service returned no products. Is Seed__Enabled=true and the database ready?');
  }

  return {
    userIds: users.map((user) => user.id),
    productIds: page.items.map((product) => product.id),
  };
}

export default function (data) {
  const firstProductIndex = __VU % data.productIds.length;
  const secondProductIndex = (firstProductIndex + 1 + (__ITER % 3)) % data.productIds.length;
  const items = [{ productId: data.productIds[firstProductIndex], quantity: 1 }];
  if (secondProductIndex !== firstProductIndex) {
    items.push({ productId: data.productIds[secondProductIndex], quantity: 2 });
  }

  const payload = {
    userId: data.userIds[(__VU + __ITER) % data.userIds.length],
    items,
  };

  const suffix = `${__VU}-${__ITER}-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;
  const headers = {
    Accept: 'application/json',
    'Content-Type': 'application/json',
    'X-Request-ID': `k6-${suffix}`.slice(0, 64),
    'Idempotency-Key': `idem-${suffix}`.slice(0, 64),
  };
  if (scenario !== '') {
    headers['X-Demo-Scenario'] = scenario;
  }

  const response = http.post(`${BASE_URL}/api/orders`, JSON.stringify(payload), {
    headers,
    tags: { endpoint: 'create-order', scenario: scenarioLabel, testid: testId },
    timeout: '20s',
  });

  let body = null;
  try {
    body = response.json();
  } catch (_) {
    body = null;
  }

  const checks = {};
  checks[`${scenarioLabel}: HTTP ${expectedStatus}`] = (res) => res.status === expectedStatus;

  if (expectedErrorCode !== null) {
    checks[`${scenarioLabel}: code ${expectedErrorCode}`] = () => body !== null && body.code === expectedErrorCode;
    checks[`${scenarioLabel}: problem status ${expectedStatus}`] = () =>
      body !== null && body.status === expectedStatus;
  } else {
    checks[`${scenarioLabel}: created order id`] = () =>
      body !== null && typeof body.id === 'string' && body.id.length > 0;
    checks[`${scenarioLabel}: priced items returned`] = () =>
      body !== null &&
      Array.isArray(body.items) &&
      body.items.length === items.length &&
      typeof body.totalAmount === 'number' &&
      body.totalAmount > 0;
  }

  check(response, checks);
}
