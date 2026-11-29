import { expect, test } from '@playwright/test'
import { card, edge, makeFlow, openTab, node, open, script, trigger } from './helpers'

const chatTrigger = (id = 'c', params: Record<string, unknown> = {}) => card(id, 'trigger.chat', params, 0, 0, 'Chat trigger')
const reply = (id: string, text: string, x = 280) => card(id, 'chat.reply', { text }, x, 0, 'Chat reply')

const say = async (page: import('@playwright/test').Page, text: string) => {
  await page.getByTestId('chat-input').fill(text)
  await page.getByTestId('chat-send').click()
}

test.describe('a chat flow is a chat room', () => {
  test('type a message: it starts the flow, the Chat reply shows as the answer, history reaches the next message, and it all survives a reload', async ({ page, request }) => {
    const flow = await makeFlow(request, [chatTrigger(), reply('r', 'heard: {{input.message}} | before: {{input.historyText}}')], [edge('c', 'r')])
    await page.goto(`/#/flows/${flow.id}/chat`)
    await expect(page.getByTestId('chat-title')).toHaveText(flow.name)
    await expect(page.getByTestId('chat-empty')).toBeVisible()

    await say(page, 'hello there')
    await expect(page.getByTestId('chat-msg-user').first()).toContainText('hello there')
    await expect(page.getByTestId('chat-msg-assistant').first()).toContainText('heard: hello there | before:')
    await expect(page.getByTestId('chat-pending')).toHaveCount(0)
    await expect(page.getByTestId('chat-input')).toHaveValue('')

    await say(page, 'and again')
    await expect(page.getByTestId('chat-msg-assistant').nth(1)).toContainText('heard: and again')
    await expect(page.getByTestId('chat-msg-assistant').nth(1)).toContainText('User: hello there')
    await expect(page.getByTestId('chat-msg-assistant').nth(1)).toContainText('Assistant: heard: hello there')

    await page.reload()
    await expect(page.getByTestId('chat-msg-user')).toHaveCount(2)
    await expect(page.getByTestId('chat-msg-assistant')).toHaveCount(2)
  })

  test('Enter sends, Shift+Enter makes a new line, an empty message cannot be sent', async ({ page, request }) => {
    const flow = await makeFlow(request, [chatTrigger(), reply('r', '{{input.message}}')], [edge('c', 'r')])
    await page.goto(`/#/flows/${flow.id}/chat`)
    await expect(page.getByTestId('chat-send')).toBeDisabled()
    await page.getByTestId('chat-input').fill('line one')
    await page.getByTestId('chat-input').press('Shift+Enter')
    await page.getByTestId('chat-input').pressSequentially('line two')
    await page.getByTestId('chat-input').press('Enter')
    await expect(page.getByTestId('chat-msg-assistant')).toContainText('line one')
    await expect(page.getByTestId('chat-msg-assistant')).toContainText('line two')
  })

  test('the flow list offers Chat only for flows with a Chat trigger; the editor has a Chat button and the page explains a flow without one', async ({ page, request }) => {
    const chatFlow = await makeFlow(request, [chatTrigger(), reply('r', 'x')], [edge('c', 'r')])
    const plain = await makeFlow(request, [trigger()])
    await page.goto('/#/')
    await expect(page.getByTestId(`flow-chat-${chatFlow.id}`)).toBeVisible()
    await expect(page.getByTestId(`flow-chat-${plain.id}`)).toHaveCount(0)
    await page.getByTestId(`flow-chat-${chatFlow.id}`).click()
    await expect(page.getByTestId('chat')).toBeVisible()

    await open(page, chatFlow.id)
    await expect(page.getByTestId('edit-chat')).toBeVisible()
    await page.getByTestId('edit-chat').click()
    await expect(page.getByTestId('chat-title')).toHaveText(chatFlow.name)
    await page.getByTestId('chat-open-flow').click()
    await expect(page.getByTestId('canvas')).toBeVisible()

    await page.goto(`/#/flows/${plain.id}/chat`)
    await expect(page.getByTestId('chat-no-trigger')).toBeVisible()
    await expect(page.getByTestId('chat-input')).toHaveCount(0)
  })

  test('a failing flow shows why there is no reply; a flow without a Chat reply card shows the last card text', async ({ page, request }) => {
    const failing = await makeFlow(request, [chatTrigger(), script('s', 'echo nope >&2; exit 3')], [edge('c', 's')])
    await page.goto(`/#/flows/${failing.id}/chat`)
    await say(page, 'go')
    await expect(page.getByTestId('chat-msg-error')).toBeVisible()
    await expect(page.getByTestId('chat-msg-error')).toContainText(/exit|code|3/i)

    const noReply = await makeFlow(request, [chatTrigger(), card('v', 'data.set', { values: '{"text":"from the last card"}' })], [edge('c', 'v')])
    await page.goto(`/#/flows/${noReply.id}/chat`)
    await say(page, 'go')
    await expect(page.getByTestId('chat-msg-assistant')).toContainText('from the last card')
  })

  test('Stop ends a slow reply with "Stopped." and the chat is usable again; Clear asks first', async ({ page, request }) => {
    const flow = await makeFlow(request, [chatTrigger(), card('w', 'flow.wait', { seconds: 60 }), reply('r', 'late', 560)], [edge('c', 'w'), edge('w', 'r')])
    await page.goto(`/#/flows/${flow.id}/chat`)
    await say(page, 'slow one')
    await expect(page.getByTestId('chat-pending')).toBeVisible()
    await expect(page.getByTestId('chat-status')).toContainText('Running')
    await expect(page.getByTestId('chat-input')).toBeVisible()
    await expect(page.getByTestId('chat-clear')).toBeDisabled()
    await page.getByTestId('chat-stop').click()
    await expect(page.getByTestId('chat-msg-error')).toHaveText(/Stopped/)
    await expect(page.getByTestId('chat-pending')).toHaveCount(0)
    await expect(page.getByTestId('chat-send')).toBeDisabled() // nothing typed yet

    await page.getByTestId('chat-clear').click()
    await expect(page.getByTestId('confirm-dialog')).toBeVisible()
    await page.getByTestId('confirm-cancel').click()
    await expect(page.getByTestId('chat-msg-user')).toHaveCount(1)
    await page.getByTestId('chat-clear').click()
    await page.getByTestId('confirm-ok').click()
    await expect(page.getByTestId('chat-empty')).toBeVisible()
  })

  test('the API refuses a message while the flow is still answering (409), an empty one (400) and a flow without a Chat trigger (400)', async ({ request }) => {
    const flow = await makeFlow(request, [chatTrigger(), card('w', 'flow.wait', { seconds: 60 })], [edge('c', 'w')])
    const first = await request.post(`/api/flows/${flow.id}/chat/messages`, { data: { text: 'one' } })
    expect(first.status()).toBe(202)
    expect((await request.post(`/api/flows/${flow.id}/chat/messages`, { data: { text: 'two' } })).status()).toBe(409)
    expect((await request.delete(`/api/flows/${flow.id}/chat`)).status()).toBe(409)
    await request.post(`/api/flows/${flow.id}/chat/cancel`)
    await expect.poll(async () => ((await (await request.get(`/api/flows/${flow.id}/chat`)).json()) as { pendingRunId?: string }).pendingRunId).toBeUndefined()
    expect((await request.post(`/api/flows/${flow.id}/chat/messages`, { data: { text: '  ' } })).status()).toBe(400)
    const plain = await makeFlow(request, [trigger()])
    expect((await request.post(`/api/flows/${plain.id}/chat/messages`, { data: { text: 'hi' } })).status()).toBe(400)
    expect((await request.get('/api/flows/nope/chat')).status()).toBe(404)
  })

  test('only one Chat trigger per flow; deleting the flow deletes its chat', async ({ request }) => {
    const res = await request.post('/api/flows', { data: { name: 'two chats', description: '' } })
    const f = await res.json()
    const put = await request.put(`/api/flows/${f.id}`, { data: { name: f.name, description: '', definition: { schemaVersion: 1, nodes: [chatTrigger('a'), chatTrigger('b')], edges: [] } } })
    expect(put.status()).toBe(400)
    expect((await put.json()).error).toContain('only one Chat trigger')
    const ok = await makeFlow(request, [chatTrigger(), reply('r', 'x')], [edge('c', 'r')])
    await request.post(`/api/flows/${ok.id}/chat/messages`, { data: { text: 'bye' } })
    await expect.poll(async () => ((await (await request.get(`/api/flows/${ok.id}/chat`)).json()) as { messages: unknown[] }).messages.length).toBe(2)
    expect((await request.delete(`/api/flows/${ok.id}`, { data: { confirmName: ok.name } })).status()).toBe(204)
  })

  test('Run in the editor tests a chat flow too: the Run input is the message', async ({ page, request }) => {
    const flow = await makeFlow(request, [chatTrigger(), reply('r', 'got {{input.message}}')], [edge('c', 'r')])
    await open(page, flow.id)
    await page.getByTestId('run-input').fill('from the editor')
    await page.getByTestId('run').click()
    await node(page, 'r').click()
    await openTab(page, 'output')
    await expect(page.getByTestId('output-data')).toContainText('got from the editor')
  })
})

test.describe('the schedule trigger', () => {
  test('an enabled flow runs by itself, starting only the schedule branch; a disabled one does not', async ({ page, request }) => {
    const flow = await makeFlow(
      request,
      [trigger('m'), card('tick', 'trigger.schedule', { mode: 'interval', intervalValue: 10, intervalUnit: 'seconds', runInput: 'ping' }, 0, 160, 'Every 10 s'), script('a', 'echo manual', 280), script('b', 'echo scheduled', 280)],
      [edge('m', 'a'), edge('tick', 'b')],
    )
    const runs = async () => (await (await request.get(`/api/flows/${flow.id}/runs`)).json()) as { status: string; nodes: { nodeId: string; status: string; output?: any }[] }[]
    await page.waitForTimeout(12_000)
    expect(await runs(), 'a disabled flow never runs by itself').toHaveLength(0)

    await open(page, flow.id)
    await expect(page.getByTestId('edit-schedule')).toContainText('Schedule paused')
    await page.getByTestId('edit-toggle').click()
    await expect(page.getByTestId('edit-schedule')).toContainText('Next run')

    await expect.poll(async () => (await runs()).length, { timeout: 40_000 }).toBeGreaterThan(0)
    const first = (await runs())[0]
    const status = Object.fromEntries(first.nodes.map((n) => [n.nodeId, n.status]))
    expect(status).toMatchObject({ tick: 'succeeded', b: 'succeeded', m: 'skipped', a: 'skipped' })
    const tick = first.nodes.find((n) => n.nodeId === 'tick')!.output
    expect(tick.input).toBe('ping')
    expect(tick.firedAt).toMatch(/^\d{4}-\d\d-\d\dT/)

    await request.post(`/api/flows/${flow.id}/disable`) // do not leave a ticking flow behind
    const schedules = (await (await request.get('/api/schedules')).json()) as { flowId: string; enabled: boolean; summary: string; nextRunAt?: string }[]
    const mine = schedules.find((s) => s.flowId === flow.id)!
    expect(mine).toMatchObject({ enabled: false, summary: 'Every 10 seconds' })
    expect(mine.nextRunAt).toBeUndefined()
  })

  test('the card settings follow the chosen type, and a bad setting is refused with the reason', async ({ page, request }) => {
    const flow = await makeFlow(request, [card('tick', 'trigger.schedule', {}, 0, 0, 'Clock')])
    await open(page, flow.id)
    await node(page, 'tick').click()
    await expect(page.getByTestId('param-intervalValue')).toBeVisible()
    await expect(page.getByTestId('param-time')).toHaveCount(0)
    await expect(page.getByTestId('param-days')).toHaveCount(0)

    const f = await (await request.post('/api/flows', { data: { name: 'bad schedule', description: '' } })).json()
    const put = await request.put(`/api/flows/${f.id}`, { data: { name: f.name, description: '', definition: { schemaVersion: 1, nodes: [card('s', 'trigger.schedule', { mode: 'daily', time: 'soon' }, 0, 0)], edges: [] } } })
    expect(put.status()).toBe(400)
    expect((await put.json()).error).toContain('HH:mm')
  })
})
