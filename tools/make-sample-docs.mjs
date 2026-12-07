// Builds the sample knowledge base (samples/knowledge-base/*.txt|pdf|docx) from the plain-text sources in
// samples/knowledge-base/source/. No dependencies: PDFs and DOCX files are written by hand, which also shows how
// simple those formats are underneath (PDF = text drawing commands; DOCX = a ZIP of XML files).
//
// Usage: node tools/make-sample-docs.mjs
// Stride Shoes is a FICTIONAL business; all names, addresses, e-mails and phone numbers are made up (example domains).
import { readFileSync, writeFileSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { crc32 } from 'node:zlib'

const root = join(dirname(fileURLToPath(import.meta.url)), '..', 'samples', 'knowledge-base')
const source = (name) => readFileSync(join(root, 'source', `${name}.txt`), 'utf8').replace(/\r\n/g, '\n')

const outputs = [
  ['returns-and-refunds', 'txt'],
  ['faq', 'txt'],
  ['shipping-and-delivery', 'pdf'],
  ['warranty-and-repairs', 'pdf'],
  ['sizing-and-care-guide', 'docx'],
  ['stride-rewards', 'docx'],
]

for (const [name, format] of outputs) {
  const text = source(name)
  const bytes = format === 'txt' ? Buffer.from(text, 'utf8') : format === 'pdf' ? makePdf(text) : makeDocx(text)
  writeFileSync(join(root, `${name}.${format}`), bytes)
  console.log(`${name}.${format}  ${bytes.length} bytes`)
}

// ── PDF: A4 pages, Helvetica 11 pt, wrapped at ~95 characters ───────────────
function makePdf(text) {
  const lines = []
  for (const paragraph of text.split('\n')) {
    if (paragraph.trim() === '') { lines.push(''); continue }
    let line = ''
    for (const word of paragraph.split(' ')) {
      if ((line + ' ' + word).trim().length > 95) { lines.push(line); line = word }
      else line = (line + ' ' + word).trim()
    }
    lines.push(line)
  }
  const perPage = 52
  const pages = []
  for (let i = 0; i < lines.length; i += perPage) pages.push(lines.slice(i, i + perPage))

  const escape = (s) => s.replace(/\\/g, '\\\\').replace(/\(/g, '\\(').replace(/\)/g, '\\)')
  const objects = ['<< /Type /Catalog /Pages 2 0 R >>', null, '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>']
  const kids = []
  for (const pageLines of pages) {
    const content = ['BT', '/F1 11 Tf', '14 TL', '50 790 Td', ...pageLines.map((l) => `(${escape(l)}) '`), 'ET'].join('\n')
    objects.push(`<< /Length ${Buffer.byteLength(content, 'latin1')} >>\nstream\n${content}\nendstream`)
    const contentRef = objects.length
    objects.push(`<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents ${contentRef} 0 R /Resources << /Font << /F1 3 0 R >> >> >>`)
    kids.push(`${objects.length} 0 R`)
  }
  objects[1] = `<< /Type /Pages /Kids [${kids.join(' ')}] /Count ${kids.length} >>`

  let pdf = '%PDF-1.4\n'
  const offsets = objects.map((body, i) => {
    const offset = Buffer.byteLength(pdf, 'latin1')
    pdf += `${i + 1} 0 obj\n${body}\nendobj\n`
    return offset
  })
  const xref = Buffer.byteLength(pdf, 'latin1')
  pdf += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n`
  for (const o of offsets) pdf += `${String(o).padStart(10, '0')} 00000 n \n`
  pdf += `trailer\n<< /Size ${objects.length + 1} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`
  return Buffer.from(pdf, 'latin1')
}

// ── DOCX: the three parts Word needs, in an uncompressed ZIP ────────────────
function makeDocx(text) {
  const xml = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
  const paragraphs = text.split('\n').filter((l) => l.trim() !== '').map((line, i, all) => {
    // Short lines without a full stop are headings: shown bold, like in a real policy document.
    const heading = i === 0 || (line.length < 60 && !/[.?!:]$/.test(line) && i + 1 < all.length)
    const run = heading ? `<w:r><w:rPr><w:b/></w:rPr><w:t xml:space="preserve">${xml(line)}</w:t></w:r>`
                        : `<w:r><w:t xml:space="preserve">${xml(line)}</w:t></w:r>`
    return `<w:p>${run}</w:p>`
  })
  return zip([
    ['[Content_Types].xml', '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>'],
    ['_rels/.rels', '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>'],
    ['word/document.xml', `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>${paragraphs.join('')}</w:body></w:document>`],
  ])
}

function zip(entries) {
  const locals = [], centrals = []
  let offset = 0
  for (const [name, content] of entries) {
    const nameBytes = Buffer.from(name, 'utf8')
    const data = Buffer.from(content, 'utf8')
    const crc = crc32(data)
    const local = Buffer.alloc(30)
    local.writeUInt32LE(0x04034b50, 0); local.writeUInt16LE(20, 4); local.writeUInt16LE(0, 6); local.writeUInt16LE(0, 8)
    local.writeUInt32LE(0, 10); local.writeUInt32LE(crc, 14); local.writeUInt32LE(data.length, 18); local.writeUInt32LE(data.length, 22)
    local.writeUInt16LE(nameBytes.length, 26); local.writeUInt16LE(0, 28)
    locals.push(local, nameBytes, data)
    const central = Buffer.alloc(46)
    central.writeUInt32LE(0x02014b50, 0); central.writeUInt16LE(20, 4); central.writeUInt16LE(20, 6); central.writeUInt16LE(0, 8)
    central.writeUInt16LE(0, 10); central.writeUInt32LE(0, 12); central.writeUInt32LE(crc, 16); central.writeUInt32LE(data.length, 20)
    central.writeUInt32LE(data.length, 24); central.writeUInt16LE(nameBytes.length, 28); central.writeUInt32LE(offset, 42)
    centrals.push(central, nameBytes)
    offset += 30 + nameBytes.length + data.length
  }
  const centralSize = centrals.reduce((s, b) => s + b.length, 0)
  const end = Buffer.alloc(22)
  end.writeUInt32LE(0x06054b50, 0); end.writeUInt16LE(entries.length, 8); end.writeUInt16LE(entries.length, 10)
  end.writeUInt32LE(centralSize, 12); end.writeUInt32LE(offset, 16)
  return Buffer.concat([...locals, ...centrals, end])
}
