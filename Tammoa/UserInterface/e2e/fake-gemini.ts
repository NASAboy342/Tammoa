import http from 'node:http'
import type { AddressInfo } from 'node:net'

export interface GeminiSeen {
  method: string
  url: string
  key?: string
  body?: any
}

/** A tiny stand-in for Google AI Studio's Gemini API (list models + streamGenerateContent over SSE), so the connection and Gemini card are tested without a key. */
export async function startFakeGemini(options: { key?: string; models?: string[]; answer?: string | ((request: any) => string) } = {}) {
  const seen: GeminiSeen[] = []
  const key = options.key ?? 'test-key'
  const models = options.models ?? ['gemini-fast', 'gemini-big']
  const server = http.createServer((req, res) => {
    let raw = ''
    req.on('data', (c) => (raw += c))
    req.on('end', () => {
      const body = raw ? JSON.parse(raw) : undefined
      const sent = req.headers['x-goog-api-key'] as string | undefined
      seen.push({ method: req.method ?? '', url: req.url ?? '', key: sent, body })
      const json = (status: number, payload: unknown) => {
        res.writeHead(status, { 'Content-Type': 'application/json' })
        res.end(JSON.stringify(payload))
      }
      if (sent !== key) return json(400, { error: { code: 400, message: 'API key not valid. Please pass a valid API key.', status: 'INVALID_ARGUMENT' } })
      if (req.url?.startsWith('/v1beta/models?')) {
        return json(200, { models: [...models.map((m) => ({ name: `models/${m}`, supportedGenerationMethods: ['generateContent'] })), { name: 'models/embed-1', supportedGenerationMethods: ['embedContent'] }] })
      }
      const m = /^\/v1beta\/models\/([^:]+):streamGenerateContent\?alt=sse$/.exec(req.url ?? '')
      if (m) {
        if (m[1] === 'missing') return json(404, { error: { message: 'models/missing is not found for API version v1beta' } })
        const user = body.contents.at(-1).parts[0].text as string
        const answer = typeof options.answer === 'function' ? options.answer(body) : (options.answer ?? `gemini says: ${user}`)
        res.writeHead(200, { 'Content-Type': 'text/event-stream' })
        const pieces = answer.split(/(?<= )/)
        pieces.forEach((text, i) => {
          const last = i === pieces.length - 1
          res.write('data: ' + JSON.stringify({ candidates: [{ content: { role: 'model', parts: [{ text }] }, ...(last ? { finishReason: 'STOP' } : {}) }], ...(last ? { usageMetadata: { promptTokenCount: 7, candidatesTokenCount: pieces.length } } : {}), modelVersion: m[1] }) + '\r\n\r\n')
        })
        res.end()
        return
      }
      json(404, { error: { message: 'not found' } })
    })
  })
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve))
  const url = `http://127.0.0.1:${(server.address() as AddressInfo).port}`
  return {
    url,
    key,
    seen,
    chats: () => seen.filter((s) => s.url.includes(':streamGenerateContent')),
    close: () => new Promise<void>((resolve) => server.close(() => resolve())),
  }
}
