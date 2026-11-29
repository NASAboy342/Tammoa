import { expect, test } from '@playwright/test'
import { startFakeGemini } from './fake-gemini'
import { card, edge, makeFlow, node, open, runAndWait, outputOf, setCode, trigger, unique } from './helpers'

const conn = (request: any, url: string, key = 'test-key') => request.post('/api/connections', { data: { name: unique('Google'), provider: 'gemini', baseUrl: url, apiKey: key } }).then((r: any) => r.json())

test.describe('Google AI Studio (Gemini) connection', () => {
  test('create it in the UI: the key is required, Test lists the models, the key is never shown again', async ({ page }) => {
    const fake = await startFakeGemini()
    try {
      await page.goto('/#/connections')
      await page.getByTestId('new-connection').click()
      await page.getByTestId('conn-provider').selectOption('gemini')
      await expect(page.getByTestId('conn-url')).toHaveValue('https://generativelanguage.googleapis.com')
      await expect(page.getByTestId('conn-key')).toBeVisible()
      await expect(page.getByTestId('connection-dialog')).toContainText('aistudio.google.com/apikey')
      const name = unique('Google')
      await page.getByTestId('conn-name').fill(name)
      await page.getByTestId('conn-url').fill(fake.url)
      await expect(page.getByTestId('conn-save')).toBeDisabled() // no key yet
      await page.getByTestId('conn-key').fill('test-key')
      await expect(page.getByTestId('conn-save')).toBeEnabled()
      await page.getByTestId('conn-save').click()

      const row = page.locator('[data-testid^="connection-row-"]', { hasText: name })
      await expect(row).toContainText('Google AI Studio (Gemini)')
      await row.locator('[data-testid^="connection-test-"]').click()
      const result = row.locator('[data-testid^="connection-result-"]')
      await expect(result).toContainText('Connected: Google AI Studio (Gemini) · 2 models')
      await expect(result).toContainText('gemini-big')
      await expect(result).not.toContainText('embed-1') // not a text model
      await expect(page.locator('body')).not.toContainText('test-key')

      await row.locator('[data-testid^="connection-edit-"]').click()
      await expect(page.getByTestId('conn-clear-key')).toHaveCount(0) // a required key can be replaced but not removed
      await expect(page.getByTestId('conn-key')).toHaveAttribute('placeholder', /saved/)
    } finally {
      await fake.close()
    }
  })

  test('API: a Gemini connection without a key is refused; a wrong key is a readable test failure', async ({ request }) => {
    const fake = await startFakeGemini()
    try {
      const refused = await request.post('/api/connections', { data: { name: 'x', provider: 'gemini', baseUrl: fake.url } })
      expect(refused.status()).toBe(400)
      expect((await refused.json()).error).toContain('API key')
      const c = await conn(request, fake.url, 'wrong-key')
      const test = await (await request.post(`/api/connections/${c.id}/test`)).json()
      expect(test.ok).toBe(false)
      expect(test.error).toContain('API key is not valid')
      expect(test.error).not.toContain('wrong-key')
      expect((await request.put(`/api/connections/${c.id}`, { data: { name: 'x', provider: 'gemini', baseUrl: fake.url, clearApiKey: true } })).status()).toBe(400)
      await request.delete(`/api/connections/${c.id}`)
    } finally {
      await fake.close()
    }
  })
})

test.describe('the Gemini card', () => {
  test('pick the connection, load its models, run: the answer arrives, and the key travelled in a header only', async ({ page, request }) => {
    const fake = await startFakeGemini()
    try {
      const c = await conn(request, fake.url)
      const flow = await makeFlow(request, [trigger(), card('ai', 'ai.gemini', {}, 280, 0, 'Ask Gemini')], [edge('t', 'ai')])
      await open(page, flow.id)
      await node(page, 'ai').click()
      const model = page.getByTestId('param-input-model')
      await expect(model).toBeDisabled()
      await page.getByTestId('param-input-connection').selectOption({ label: c.name })
      await expect(model.locator('option')).toHaveCount(3, { timeout: 10_000 })
      await model.selectOption('gemini-fast')
      await setCode(page, 'param-input-prompt', 'Say: {{run.input}}')
      await page.getByTestId('param-input-think').selectOption('off')
      await page.getByTestId('edit-save').click()
      await expect(page.getByTestId('edit-saved')).toBeVisible()
      await page.getByTestId('run-input').fill('hi')
      await page.getByTestId('run').click()
      await expect(node(page, 'ai')).toHaveAttribute('data-status', 'succeeded')

      const chat = fake.chats().at(-1)!
      expect(chat.key).toBe('test-key')
      expect(chat.url).not.toContain('test-key')
      expect(chat.body.contents[0].parts[0].text).toBe('Say: hi')
      expect(chat.body.generationConfig.thinkingConfig.thinkingBudget).toBe(0)
      await expect(page.locator('body')).not.toContainText('test-key')
    } finally {
      await fake.close()
    }
  })

  test('API run: output has text, model and tokens; JSON mode parses; a wrong model and a deleted connection explain themselves', async ({ request }) => {
    const fake = await startFakeGemini({ answer: (b) => (b.generationConfig?.responseMimeType ? '{"ok":true}' : 'plain answer') })
    try {
      const c = await conn(request, fake.url)
      const flow = await makeFlow(request, [trigger(), card('a', 'ai.gemini', { connection: c.id, model: 'gemini-fast', prompt: 'hello' }), card('b', 'ai.gemini', { connection: c.id, model: 'gemini-fast', prompt: 'json please', jsonMode: true }),
        card('m', 'ai.gemini', { connection: c.id, model: 'missing', prompt: 'x' }, 560, 0)], [edge('t', 'a'), edge('t', 'b'), edge('t', 'm')])
      const run = await runAndWait(request, flow.id)
      expect(outputOf(run, 'a')).toMatchObject({ text: 'plain answer', model: 'gemini-fast', done: true, promptTokens: 7 })
      expect(outputOf(run, 'b').json).toEqual({ ok: true })
      expect(run.nodes.find((n) => n.nodeId === 'm')!.error).toContain('model not found')
      await request.delete(`/api/connections/${c.id}`).then(async (r) => expect(r.status()).toBe(409)) // still used by the cards
    } finally {
      await fake.close()
    }
  })

  test('a chat flow with Gemini: the Chat trigger feeds the model the conversation and its answer shows in the chat', async ({ page, request }) => {
    const fake = await startFakeGemini({ answer: (b) => `echo: ${b.contents[0].parts[0].text.split('\n').at(-2)}` })
    try {
      const c = await conn(request, fake.url)
      const flow = await makeFlow(request, [card('c', 'trigger.chat', {}, 0, 0), card('g', 'ai.gemini', { connection: c.id, model: 'gemini-fast', prompt: '{{input.historyText}}\nUser: {{input.message}}\nAssistant:' }), card('r', 'chat.reply', { text: '{{input.text}}' }, 560, 0)], [edge('c', 'g'), edge('g', 'r')])
      await page.goto(`/#/flows/${flow.id}/chat`)
      await page.getByTestId('chat-input').fill('hello gemini')
      await page.getByTestId('chat-send').click()
      await expect(page.getByTestId('chat-msg-assistant')).toContainText('echo: User: hello gemini')
    } finally {
      await fake.close()
    }
  })
})
