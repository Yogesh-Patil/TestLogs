import { context, propagation, trace, type Span } from '@opentelemetry/api'
import { OTLPTraceExporter } from '@opentelemetry/exporter-trace-otlp-http'
import { resourceFromAttributes } from '@opentelemetry/resources'
import { SimpleSpanProcessor } from '@opentelemetry/sdk-trace-base'
import { WebTracerProvider } from '@opentelemetry/sdk-trace-web'

const exporter = new OTLPTraceExporter({
  url: new URL('/otlp/v1/traces', window.location.origin).toString(),
})

const provider = new WebTracerProvider({
  resource: resourceFromAttributes({
    'service.name': 'commerce-web',
    'service.version': '1.0.0',
    'deployment.environment.name': 'demo',
  }),
  spanProcessors: [new SimpleSpanProcessor(exporter)],
})

provider.register()

export const webTracer = trace.getTracer('commerce-web', '1.0.0')

export function injectTraceHeaders(span: Span): Record<string, string> {
  const carrier: Record<string, string> = {}
  propagation.inject(trace.setSpan(context.active(), span), carrier)
  return carrier
}
