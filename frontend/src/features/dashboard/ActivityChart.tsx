import { useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react'
import type { DailyActivity } from '../../api/analyticsApi'
import { formatDay, niceScale } from './format'

// Day-by-day activity: two series on ONE axis (both are counts). Hand-made SVG instead of a chart library: two lines,
// a few ticks and a tooltip don't justify a dependency, and every part follows the dashboard's mark specs:
// 2px lines, hairline grid, end dots with a surface ring, values at the line ends, a crosshair that snaps to the nearest
// day (hover AND keyboard), and a table view with every number (the chart never hides a value behind hover).
const series = [
  { key: 'conversations', name: 'Conversations started', className: 'series-1' },
  { key: 'aiReplies', name: 'AI replies', className: 'series-2' },
] as const

const margin = { top: 12, right: 44, bottom: 28, left: 40 }
const height = 230

export function ActivityChart({ daily }: Readonly<{ daily: DailyActivity[] }>) {
  const [width, ref] = useElementWidth<HTMLDivElement>()
  const [active, setActive] = useState<number | null>(null)
  const [asTable, setAsTable] = useState(false)

  const plotWidth = Math.max(width - margin.left - margin.right, 10)
  const plotHeight = height - margin.top - margin.bottom
  const max = Math.max(...daily.flatMap((d) => [d.conversations, d.aiReplies]), 0)
  const { top, ticks } = niceScale(max)
  const step = daily.length > 1 ? plotWidth / (daily.length - 1) : 0
  const x = (i: number) => margin.left + i * step
  const y = (v: number) => margin.top + plotHeight - (v / top) * plotHeight
  const last = daily.length - 1

  // A handful of dates along the axis (all of them for a week).
  const labelled = daily.length <= 8 ? daily.map((_, i) => i) : [0, 1, 2, 3, 4].map((k) => Math.round((k * last) / 4))

  // Values at the line ends, unless the two ends are too close to tell apart: then the legend + tooltip + table carry
  // them (moving labels away from their lines would detach them).
  const ends = series.map((s) => ({ ...s, value: daily[last]?.[s.key] ?? 0, y: y(daily[last]?.[s.key] ?? 0) }))
  const showEnds = ends.length < 2 || Math.abs(ends[0].y - ends[1].y) >= 14

  function nearest(event: PointerEvent<SVGRectElement>) {
    const box = event.currentTarget.getBoundingClientRect()
    const index = Math.round((event.clientX - box.left) / (step || 1))
    setActive(Math.min(Math.max(index, 0), last))
  }

  function handleKey(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
      event.preventDefault()
      const delta = event.key === 'ArrowLeft' ? -1 : 1
      setActive((current) => Math.min(Math.max((current ?? last) + delta, 0), last))
    } else if (event.key === 'Escape') setActive(null)
  }

  const day = active === null ? null : daily[active]

  return (
    <figure className="viz chart-card card">
      <div className="chart-head">
        <figcaption>
          <strong>Activity per day</strong>
          <span className="muted small">Your local days</span>
        </figcaption>
        <ul className="legend" aria-label="Legend">
          {series.map((s) => (
            <li key={s.key}>
              <span className={`legend-line ${s.className}`} aria-hidden="true" />
              {s.name}
            </li>
          ))}
        </ul>
        <button type="button" className="link-button small" onClick={() => setAsTable((t) => !t)}>
          {asTable ? 'Show chart' : 'Show table'}
        </button>
      </div>

      {asTable ? (
        <div className="chart-table-wrap">
          <table className="table chart-table">
            <thead>
              <tr>
                <th>Day</th>
                <th>Conversations started</th>
                <th>Customer messages</th>
                <th>AI replies</th>
              </tr>
            </thead>
            <tbody>
              {daily.map((d) => (
                <tr key={d.date}>
                  <td>{formatDay(d.date)}</td>
                  <td>{d.conversations}</td>
                  <td>{d.customerMessages}</td>
                  <td>{d.aiReplies}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div
          ref={ref}
          className="chart-plot"
          tabIndex={0}
          role="group"
          aria-label="Activity per day chart. Use the left and right arrow keys to read each day, or show the table."
          onKeyDown={handleKey}
          onFocus={() => setActive((current) => current ?? last)}
          onBlur={() => setActive(null)}
        >
          {width > 0 && (
            <svg width={width} height={height} aria-hidden="true">
              {ticks.map((t) => (
                <g key={t}>
                  <line className="grid" x1={margin.left} x2={margin.left + plotWidth} y1={y(t)} y2={y(t)} />
                  <text className="tick" x={margin.left - 8} y={y(t)} dy="0.32em" textAnchor="end">
                    {t.toLocaleString()}
                  </text>
                </g>
              ))}
              <line className="axis" x1={margin.left} x2={margin.left + plotWidth} y1={y(0)} y2={y(0)} />
              {labelled.map((i) => (
                <text
                  key={i}
                  className="tick"
                  x={x(i)}
                  y={height - 8}
                  textAnchor={i === 0 ? 'start' : i === last ? 'end' : 'middle'}
                >
                  {formatDay(daily[i].date)}
                </text>
              ))}

              {active !== null && (
                <line className="crosshair" x1={x(active)} x2={x(active)} y1={margin.top} y2={y(0)} />
              )}
              {series.map((s) => (
                <polyline
                  key={s.key}
                  className={`line ${s.className}`}
                  points={daily.map((d, i) => `${x(i)},${y(d[s.key])}`).join(' ')}
                />
              ))}
              {ends.map((e) => (
                <circle key={e.key} className={`dot ${e.className}`} cx={x(last)} cy={e.y} r={4} />
              ))}
              {active !== null &&
                series.map((s) => (
                  <circle key={s.key} className={`dot ${s.className}`} cx={x(active)} cy={y(daily[active][s.key])} r={4} />
                ))}
              {showEnds &&
                ends.map((e) => (
                  <text key={e.key} className="end-label" x={x(last) + 8} y={e.y} dy="0.32em">
                    {e.value.toLocaleString()}
                  </text>
                ))}
              {/* The hit area is the whole plot: the crosshair finds the nearest day, the reader never aims at a line. */}
              <rect
                className="hit"
                x={margin.left - step / 2}
                y={margin.top}
                width={plotWidth + step}
                height={plotHeight}
                onPointerMove={nearest}
                onPointerLeave={() => setActive(null)}
              />
            </svg>
          )}
          {day && active !== null && (
            <div
              className="chart-tooltip"
              style={{ left: Math.min(Math.max(x(active) - 110, 0), Math.max(width - 220, 0)) }}
              role="status"
            >
              <div className="muted small">{formatDay(day.date, true)}</div>
              {series.map((s) => (
                <div key={s.key} className="tooltip-row">
                  <span className={`legend-line ${s.className}`} aria-hidden="true" />
                  <strong>{day[s.key].toLocaleString()}</strong>
                  <span className="muted small">{s.name}</span>
                </div>
              ))}
              <div className="tooltip-row">
                <span className="legend-line" aria-hidden="true" />
                <strong>{day.customerMessages.toLocaleString()}</strong>
                <span className="muted small">Customer messages</span>
              </div>
            </div>
          )}
        </div>
      )}
    </figure>
  )
}

// The rendered width of an element, kept up to date (the SVG is drawn at real pixel size: text and 2px lines stay
// crisp, unlike a stretched viewBox).
function useElementWidth<T extends HTMLElement>(): [number, (element: T | null) => void] {
  const [element, setElement] = useState<T | null>(null)
  const [width, setWidth] = useState(0)
  const observer = useRef<ResizeObserver | null>(null)

  useEffect(() => {
    if (!element) return
    observer.current = new ResizeObserver((entries) => {
      setWidth(Math.floor(entries[0].contentRect.width))
    })
    observer.current.observe(element)
    return () => {
      observer.current?.disconnect()
    }
  }, [element])

  return [width, setElement]
}
