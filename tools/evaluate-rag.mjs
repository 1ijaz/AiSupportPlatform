// RAG evaluation against the RUNNING app (API + Ollama + Qdrant), using the sample knowledge base and its question set.
//
//   node tools/evaluate-rag.mjs retrieval     how well SEARCH finds the right document; which MinScore separates
//                                             answerable from unanswerable questions
//
// It signs up a throwaway business (eval-<time>@example.com), uploads samples/knowledge-base/*, waits until every
// document is Ready, runs the questions, prints a report, and deletes the assistant again (pass --keep to keep it).
// Options: --api=http://localhost:5080
import { readFileSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'

const args = process.argv.slice(2)
const mode = args.find((a) => !a.startsWith('--')) ?? 'retrieval'
const option = (name, fallback) => args.find((a) => a.startsWith(`--${name}=`))?.split('=')[1] ?? fallback
const api = option('api', 'http://localhost:5080')
const keep = args.includes('--keep')
const samples = join(dirname(fileURLToPath(import.meta.url)), '..', 'samples', 'knowledge-base')
const { questions } = JSON.parse(readFileSync(join(samples, 'eval-questions.json'), 'utf8'))
const files = ['returns-and-refunds.txt', 'faq.txt', 'shipping-and-delivery.pdf', 'warranty-and-repairs.pdf',
  'sizing-and-care-guide.docx', 'stride-rewards.docx']

async function call(method, path, body, token, isForm = false) {
  const response = await fetch(api + path, {
    method,
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(body && !isForm ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? (isForm ? body : JSON.stringify(body)) : undefined,
  })
  if (!response.ok) throw new Error(`${method} ${path} → ${response.status} ${await response.text()}`)
  return response.status === 204 ? null : response.json()
}

// ── Set up a business with the sample knowledge base ──
const auth = await call('POST', '/api/auth/register',
  { businessName: 'Stride Shoes (eval)', email: `eval-${Date.now()}@example.com`, password: 'correct horse battery' })
const token = auth.accessToken
const assistant = await call('POST', '/api/assistants', {
  name: 'Stride Helper', welcomeMessage: 'Hi! How can I help?', isActive: true,
  systemInstructions: 'Help Stride Shoes customers with orders, returns, shipping, sizing and products.',
}, token)
const started = Date.now()
for (const file of files) {
  const form = new FormData()
  form.append('file', new Blob([readFileSync(join(samples, file))]), file)
  await call('POST', `/api/assistants/${assistant.id}/documents`, form, token, true)
}
for (;;) {
  const docs = await call('GET', `/api/assistants/${assistant.id}/documents`, null, token)
  const failed = docs.filter((d) => d.status === 'Failed')
  if (failed.length) throw new Error('Processing failed: ' + failed.map((d) => `${d.fileName}: ${d.error}`).join('; '))
  if (docs.every((d) => d.status === 'Ready')) {
    console.log(`Knowledge base ready in ${((Date.now() - started) / 1000).toFixed(1)} s: ` +
      docs.map((d) => `${d.fileName} (${d.chunkCount} chunks)`).join(', '))
    break
  }
  await new Promise((r) => setTimeout(r, 500))
}

try {
  if (mode === 'retrieval') await evaluateRetrieval()
  else throw new Error(`Unknown mode '${mode}'.`)
} finally {
  if (!keep) await call('DELETE', `/api/assistants/${assistant.id}`, null, token)
}

// ── Retrieval: rank of the right document, and score separation ──
async function evaluateRetrieval() {
  const rows = []
  for (const q of questions) {
    const result = await call('POST', `/api/assistants/${assistant.id}/knowledge/search`, { query: q.question, limit: 10 }, token)
    const hits = result.results
    const rank = q.source ? hits.findIndex((h) => h.fileName === q.source) + 1 : null   // 1-based, 0 = not found
    rows.push({ q, hits, rank, best: hits[0]?.score ?? 0, correct: rank ? hits[rank - 1].score : null, topK: result.topK, minScore: result.minScore })
  }
  const answerable = rows.filter((r) => r.q.source)
  const unanswerable = rows.filter((r) => !r.q.source)
  const topK = rows[0].topK

  console.log('\nPer question (rank of the right document, its score, and the best score overall):')
  for (const r of rows)
    console.log(`  ${r.q.id.padEnd(20)} ${r.q.source ? `rank ${r.rank || '-'}`.padEnd(8) : 'n/a     '} ` +
      `right ${r.correct?.toFixed(3) ?? '  -  '}  best ${r.best.toFixed(3)} (${r.hits[0]?.fileName ?? '-'})`)

  const hitAt = (k) => answerable.filter((r) => r.rank >= 1 && r.rank <= k).length / answerable.length
  const mrr = answerable.reduce((s, r) => s + (r.rank ? 1 / r.rank : 0), 0) / answerable.length
  console.log(`\nRetrieval quality on ${answerable.length} answerable questions:`)
  console.log(`  hit@1 ${pct(hitAt(1))}   hit@${topK} ${pct(hitAt(topK))}   MRR ${mrr.toFixed(3)}`)
  const sorted = (xs) => xs.filter((x) => x !== null).sort((a, b) => a - b).map((x) => x.toFixed(3))
  console.log(`  score of the right chunk: ${sorted(answerable.map((r) => r.correct)).join(' ')}`)
  console.log(`  best score, unanswerable: ${sorted(unanswerable.map((r) => r.best)).join(' ')}`)

  // For each candidate threshold: how many answerable questions still get their right chunk (within top-k, above the
  // threshold), and how many unanswerable questions would still receive some (irrelevant) context.
  console.log(`\nMinScore candidates (current: ${rows[0].minScore}):`)
  console.log('  minScore  answerable-with-right-chunk  unanswerable-with-any-context')
  for (let t = 0.45; t <= 0.751; t += 0.025) {
    const kept = answerable.filter((r) => r.rank >= 1 && r.rank <= topK && r.correct >= t).length
    const leaked = unanswerable.filter((r) => r.best >= t).length
    console.log(`  ${t.toFixed(3)}     ${`${kept}/${answerable.length}`.padEnd(29)}${leaked}/${unanswerable.length}`)
  }
}

function pct(x) { return `${(x * 100).toFixed(0)}%` }
