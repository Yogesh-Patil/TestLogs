import type { TraceEntry } from '../types'

type TraceDockProps = {
  entries: TraceEntry[]
  open: boolean
  onToggle: () => void
}

function shortId(value: string, length = 8): string {
  return value ? value.slice(0, length) : '—'
}

function statusLabel(status: number): string {
  if (status === 0) return 'ERR'
  return String(status)
}

export function TraceDock({ entries, open, onToggle }: TraceDockProps) {
  const failures = entries.filter((entry) => entry.status === 0 || entry.status >= 400).length

  return (
    <div className={`trace-dock ${open ? 'is-open' : ''}`}>
      {open && (
        <section className="trace-panel" aria-label="Recent browser API spans">
          <header className="trace-panel-head">
            <div>
              <p className="trace-kicker">Live trace stream</p>
              <h2>This tab&apos;s requests</h2>
            </div>
            <button
              type="button"
              className="trace-close"
              onClick={onToggle}
              aria-label="Collapse trace stream"
            >
              <span aria-hidden="true">×</span>
            </button>
          </header>
          <p className="trace-note">
            Browser spans export over OTLP to the collector. Request IDs and trace IDs
            also ride on API calls, so one click connects UI, gateway, and services.
          </p>
          {entries.length === 0 ? (
            <div className="trace-empty">
              No requests captured yet. Browse the catalogue or place an order.
            </div>
          ) : (
            <ol className="trace-list">
              {entries.map((entry) => {
                const failed = entry.status === 0 || entry.status >= 400
                return (
                  <li
                    key={entry.id}
                    className={`trace-row ${failed ? 'trace-row-error' : ''}`}
                  >
                    <div className="trace-row-top">
                      <span className="trace-method">{entry.method}</span>
                      <span className="trace-route">{entry.route}</span>
                      <span className={`trace-status ${failed ? 'is-bad' : 'is-good'}`}>
                        {statusLabel(entry.status)}
                      </span>
                      <span className="trace-duration">{entry.durationMs} ms</span>
                    </div>
                    <div className="trace-meta">
                      <span title={entry.requestId}>req {shortId(entry.requestId)}</span>
                      <span title={entry.traceId}>trace {shortId(entry.traceId, 12)}</span>
                      {entry.scenario && (
                        <span className="trace-scenario">{entry.scenario}</span>
                      )}
                    </div>
                    {entry.error && <p className="trace-error">{entry.error}</p>}
                  </li>
                )
              })}
            </ol>
          )}
        </section>
      )}
      <button
        type="button"
        className="trace-toggle"
        onClick={onToggle}
        aria-expanded={open}
      >
        <span className="trace-pulse" aria-hidden="true" />
        <span className="trace-toggle-label">Trace stream</span>
        <span className="trace-toggle-count">{entries.length}</span>
        {failures > 0 && (
          <span className="trace-toggle-failures" aria-label={`${failures} failed`}>
            {failures} failed
          </span>
        )}
        <span className="trace-toggle-chevron" aria-hidden="true">
          {open ? '↓' : '↑'}
        </span>
      </button>
    </div>
  )
}
