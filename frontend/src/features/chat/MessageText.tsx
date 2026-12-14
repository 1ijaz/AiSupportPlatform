import type { ReactNode } from 'react'

// An answer's text with web links made clickable (Phase 13: the search_web tool gives a link for every source).
// Plain text in, React elements out: nothing is rendered as HTML, so text can't inject markup. Only http(s) links
// become <a>; they open in a new tab without passing on this page (noopener) or vouching for the site (nofollow).
// Small models sometimes answer in Markdown despite the instructions, so [label](url) links and **bold** are
// understood too, and shown without their markers.
const pattern = /\[([^\]\n]{1,200})\]\((https?:\/\/[^\s)]+)\)|(https?:\/\/[^\s<>"'`)\]]+)|\*\*([^*\n]{1,200})\*\*/g
const trailingPunctuation = /[.,;:!?]+$/

export function MessageText({ text }: Readonly<{ text: string }>) {
  const parts: ReactNode[] = []
  let last = 0
  for (const match of text.matchAll(pattern)) {
    const [whole, label, labelledUrl, bareUrl, bold] = match
    const start = match.index
    parts.push(text.slice(last, start))
    last = start + whole.length
    if (labelledUrl) parts.push(<WebLink key={start} url={labelledUrl} label={label} />)
    else if (bold) parts.push(<strong key={start}>{bold}</strong>)
    else {
      // "See https://dell.com/xps." ends with a full stop that isn't part of the link.
      const url = bareUrl.replace(trailingPunctuation, '')
      parts.push(<WebLink key={start} url={url} label={url} />)
      parts.push(bareUrl.slice(url.length))
    }
  }
  parts.push(text.slice(last))
  return <>{parts}</>
}

function WebLink({ url, label }: Readonly<{ url: string; label: string }>) {
  return (
    <a href={url} target="_blank" rel="noopener noreferrer nofollow" className="web-link">
      {label}
    </a>
  )
}
