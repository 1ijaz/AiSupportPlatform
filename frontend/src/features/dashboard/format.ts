// Small formatting helpers for the dashboard (pure functions, no React).

// "2026-12-07" (a local calendar day from the API) → "Dec 7". Parsed as UTC and shown in UTC, so the browser's own time
// zone can't shift the day.
export function formatDay(date: string, withWeekday = false): string {
  return new Date(`${date}T00:00:00Z`).toLocaleDateString(undefined, {
    timeZone: 'UTC',
    month: 'short',
    day: 'numeric',
    ...(withWeekday ? { weekday: 'short' } : {}),
  })
}

// Axis ticks at clean numbers: 0 and four steps of 1, 2 or 5 × 10ⁿ covering the maximum (at least 0–4, so an empty
// period still draws a sensible axis).
export function niceScale(max: number): { top: number; ticks: number[] } {
  if (max <= 4) return { top: 4, ticks: [0, 1, 2, 3, 4] }
  const raw = max / 4
  const magnitude = 10 ** Math.floor(Math.log10(raw))
  const step = [1, 2, 5, 10].map((m) => m * magnitude).find((s) => s >= raw)!
  const top = Math.ceil(max / step) * step
  return { top, ticks: Array.from({ length: Math.round(top / step) + 1 }, (_, i) => i * step) }
}

// Change against the previous period, as the stat tiles show it: "▲ 25%", "▼ 10%", "No change", or "New" when there
// was nothing to compare with.
export function describeChange(current: number, before: number): string {
  if (before === 0) return current === 0 ? 'No change' : 'New this period'
  const change = Math.round(((current - before) / before) * 100)
  if (change === 0) return 'No change'
  return `${change > 0 ? '▲' : '▼'} ${Math.abs(change)}%`
}

// 1,284 / 12.9K: stat-tile values stay short.
export function compact(value: number): string {
  return value < 10_000 ? value.toLocaleString() : new Intl.NumberFormat(undefined, { notation: 'compact' }).format(value)
}

export function share(part: number, whole: number): number {
  return whole === 0 ? 0 : Math.round((part / whole) * 100)
}
