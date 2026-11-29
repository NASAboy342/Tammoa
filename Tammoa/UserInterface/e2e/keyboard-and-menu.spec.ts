import { expect, test, type Page } from '@playwright/test'
import { card, edge, makeFlow, node, open, script, trigger } from './helpers'

/** Standards for every desktop app: (1) a focused control is activated by Enter; (2) quick actions are also in the right-click menu. */
const CLICKABLE = 'button, a[href], [role=button], [role=tab], [role=radio], [role=menuitem], [role=switch], [role=checkbox], input[type=checkbox], input[type=radio], [data-node-card], [data-group-head]'

/** Every visible, enabled clickable must be reachable with the keyboard (Tab). */
async function notFocusable(page: Page): Promise<string[]> {
  return page.evaluate((selector) => {
    const bad: string[] = []
    for (const el of Array.from(document.querySelectorAll<HTMLElement>(selector))) {
      const r = el.getBoundingClientRect()
      if (r.width === 0 || r.height === 0 || getComputedStyle(el).visibility === 'hidden') continue
      if ((el as HTMLButtonElement).disabled || el.getAttribute('aria-disabled') === 'true' || el.hasAttribute('data-icon-exempt')) continue
      if (el.tabIndex < 0 && el.getAttribute('role') !== 'menuitem') bad.push(`${el.tagName.toLowerCase()}[${el.getAttribute('data-testid') ?? el.textContent?.trim().slice(0, 30)}]`)
    }
    return bad
  }, CLICKABLE)
}

test.describe('Enter activates the focused control', () => {
  test('every clickable on the main screens can take keyboard focus', async ({ page, request }) => {
    const flow = await makeFlow(request, [card('c', 'trigger.chat', {}, 0, 0), script('s', 'echo hi'), card('r', 'chat.reply', { text: 'x' }, 560, 0)], [edge('c', 's'), edge('s', 'r')])
    for (const [route, ready] of [['/#/', 'flows'], [`/#/flows/${flow.id}`, 'canvas'], [`/#/flows/${flow.id}/chat`, 'chat'], ['/#/connections', 'connections'], ['/#/settings', 'settings'], ['/#/agent', 'agent-access']] as const) {
      await page.goto(route)
      await page.getByTestId(ready).first().waitFor()
      expect(await notFocusable(page), route).toEqual([])
    }
  })

  test('buttons, switches and links: focus then Enter does what a click does', async ({ page, request }) => {
    const flow = await makeFlow(request, [trigger()])
    await page.goto('/#/')
    await page.getByTestId('new-flow').focus()
    await page.keyboard.press('Enter')
    await expect(page.getByTestId('create-dialog')).toBeVisible()
    await page.keyboard.press('Escape')

    const toggle = page.getByTestId(`flow-toggle-${flow.id}`)
    const before = await toggle.getAttribute('aria-checked')
    await toggle.focus()
    await page.keyboard.press('Enter')
    await expect.poll(() => toggle.getAttribute('aria-checked')).not.toBe(before)

    await page.getByTestId(`flow-open-${flow.id}`).focus()
    await page.keyboard.press('Enter')
    await expect(page.getByTestId('canvas')).toBeVisible()
  })

  test('a focused card on the canvas is selected by Enter (settings open), and Delete asks before removing it', async ({ page, request }) => {
    const flow = await makeFlow(request, [trigger(), script('s', 'echo hi')], [edge('t', 's')])
    await open(page, flow.id)
    await node(page, 's').focus()
    await page.keyboard.press('Enter')
    await expect(page.getByTestId('inspector-name')).toHaveValue('Script s')
    await node(page, 't').focus()
    await page.keyboard.press('Enter')
    await expect(page.getByTestId('inspector-name')).toHaveValue('Manual trigger')
    await node(page, 's').focus()
    await page.keyboard.press('Delete')
    await expect(page.getByTestId('confirm-dialog')).toBeVisible()
  })

  test('an element with role=button that is not a <button>, and a checkbox, are activated by Enter (the global safety net)', async ({ page }) => {
    await page.goto('/#/')
    await page.getByTestId('flows').waitFor()
    const result = await page.evaluate(async () => {
      const log: string[] = []
      const div = Object.assign(document.createElement('div'), { tabIndex: 0 })
      div.setAttribute('role', 'button')
      div.addEventListener('click', () => log.push('div'))
      const box = Object.assign(document.createElement('input'), { type: 'checkbox' })
      box.addEventListener('click', () => log.push('box'))
      const text = Object.assign(document.createElement('input'), { type: 'text' })
      text.addEventListener('click', () => log.push('text'))
      document.body.append(div, box, text)
      for (const el of [div, box, text]) {
        el.focus()
        el.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }))
      }
      div.remove(); box.remove(); text.remove()
      return log
    })
    expect(result).toEqual(['div', 'box']) // Enter inside a text field is left alone
  })
})

test.describe('right-click menus', () => {
  const menu = (page: Page) => page.getByTestId('context-menu')
  const item = (page: Page, id: string) => page.getByTestId(`menu-${id}`)

  test('a flow row: Open, Enable, Duplicate, Delete are in the menu, with icons; keyboard works; Esc closes and gives the focus back', async ({ page, request }) => {
    const flow = await makeFlow(request, [trigger()])
    await page.goto('/#/')
    const row = page.getByTestId(`flow-row-${flow.id}`)
    await row.click({ button: 'right' })
    await expect(menu(page)).toBeVisible()
    for (const id of ['open', 'toggle', 'duplicate', 'delete']) await expect(item(page, id)).toBeVisible()
    await expect(item(page, 'chat')).toHaveCount(0) // no Chat trigger
    expect(await menu(page).locator('[role=menuitem]:not(:has(svg[data-icon]))').count()).toBe(0)
    await expect(item(page, 'open')).toBeFocused()
    await page.keyboard.press('ArrowDown')
    await expect(item(page, 'toggle')).toBeFocused()
    await page.keyboard.press('End')
    await expect(item(page, 'delete')).toBeFocused()
    await page.keyboard.press('Escape')
    await expect(menu(page)).toHaveCount(0)

    await row.click({ button: 'right' })
    await item(page, 'duplicate').click()
    await expect(page.getByTestId('flow-name').filter({ hasText: flow.name })).toHaveCount(2) // the original and its copy

    await row.click({ button: 'right' })
    await item(page, 'delete').click()
    await expect(page.getByTestId('delete-dialog')).toBeVisible() // still asks for the name
    await page.getByTestId('delete-cancel').click()
  })

  test('Enter chooses the focused menu item; clicking elsewhere closes the menu', async ({ page, request }) => {
    const flow = await makeFlow(request, [trigger()])
    await page.goto('/#/')
    await page.getByTestId(`flow-row-${flow.id}`).click({ button: 'right' })
    await page.keyboard.press('Enter') // the first item is Open
    await expect(page.getByTestId('canvas')).toBeVisible()

    await page.getByTestId('canvas').click({ button: 'right', position: { x: 300, y: 300 } })
    await expect(menu(page)).toBeVisible()
    await page.getByTestId('edit-name').click()
    await expect(menu(page)).toHaveCount(0)
  })

  test('cards: Copy duplicates, Group needs two, Delete asks first; a connection offers Remove; the canvas offers Add card and Select all', async ({ page, request }) => {
    const flow = await makeFlow(request, [trigger(), script('s', 'echo hi')], [edge('t', 's')])
    await open(page, flow.id)
    const count = () => page.locator('[data-node-card]').count()

    await node(page, 's').click({ button: 'right' })
    await expect(item(page, 'group')).toBeDisabled()
    await item(page, 'copy').click()
    await expect.poll(count).toBe(3)

    await node(page, 's').click({ button: 'right' })
    await item(page, 'delete').click()
    await expect(page.getByTestId('confirm-dialog')).toBeVisible()
    await page.getByTestId('confirm-cancel').click()
    expect(await count()).toBe(3)

    await page.getByTestId('edge-' + 'e-t-main-s').locator('path').last().click({ button: 'right', force: true })
    await expect(item(page, 'remove-connection')).toBeVisible()
    await item(page, 'remove-connection').click()
    await expect(page.locator('[data-testid^="edge-e-"]')).toHaveCount(0)

    await page.getByTestId('canvas').click({ button: 'right', position: { x: 700, y: 400 } })
    await item(page, 'select-all').click()
    await expect(page.getByTestId('selection-count')).toContainText('3')
    await page.getByTestId('canvas').click({ button: 'right', position: { x: 700, y: 400 } })
    await expect(item(page, 'copy')).toBeVisible() // a selection adds Copy and Delete
    await page.keyboard.press('Escape')
    await page.getByTestId('canvas').click({ button: 'right', position: { x: 700, y: 400 } })
    await item(page, 'add-card').click()
    await expect(page.getByTestId('palette')).toBeVisible()
  })

  test('two selected cards can be grouped from the menu and ungrouped again', async ({ page, request }) => {
    const flow = await makeFlow(request, [trigger(), script('s', 'echo hi')], [edge('t', 's')])
    await open(page, flow.id)
    await page.getByTestId('canvas').click({ button: 'right', position: { x: 700, y: 400 } })
    await item(page, 'select-all').click()
    await node(page, 's').click({ button: 'right' })
    await item(page, 'group').click()
    await expect(page.locator('[data-testid^="group-head-"]')).toHaveCount(1)
    await page.locator('[data-testid^="group-head-"]').click({ button: 'right' })
    await item(page, 'ungroup').click()
    await expect(page.locator('[data-testid^="group-head-"]')).toHaveCount(0)
  })

  test('a run row: Show and Delete; the chat: Copy message and Clear', async ({ page, request, context }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write'])
    const flow = await makeFlow(request, [card('c', 'trigger.chat', {}, 0, 0), card('r', 'chat.reply', { text: 'pong {{input.message}}' }, 280, 0)], [edge('c', 'r')])
    await request.post(`/api/flows/${flow.id}/runs`, { data: { input: 'x' } })
    await open(page, flow.id)
    const row = page.locator('[data-testid^="run-row-"]').first()
    await expect(row).toBeVisible()
    await row.click({ button: 'right' })
    await expect(item(page, 'show')).toBeVisible()
    await item(page, 'delete').click()
    await expect(page.locator('[data-testid^="run-row-"]')).toHaveCount(0)

    await page.goto(`/#/flows/${flow.id}/chat`)
    await page.getByTestId('chat-input').fill('ping')
    await page.getByTestId('chat-send').click()
    await expect(page.getByTestId('chat-msg-assistant')).toContainText('pong ping')
    await page.getByTestId('chat-msg-assistant').click({ button: 'right' })
    await item(page, 'copy-message').click()
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe('pong ping')
    await page.getByTestId('chat-messages').click({ button: 'right', position: { x: 5, y: 5 } })
    await item(page, 'clear-chat').click()
    await expect(page.getByTestId('confirm-dialog')).toBeVisible()
  })

  test('the browser menu never shows (blank area), but text fields keep their native cut / copy / paste', async ({ page }) => {
    await page.goto('/#/')
    await page.getByTestId('flows').waitFor()
    const prevented = await page.evaluate(() => {
      const fire = (el: Element) => {
        const ev = new MouseEvent('contextmenu', { bubbles: true, cancelable: true })
        el.dispatchEvent(ev)
        return ev.defaultPrevented
      }
      const input = document.createElement('input')
      input.type = 'text'
      document.body.append(input)
      const r = { blank: fire(document.body), field: fire(input) }
      input.remove()
      return r
    })
    expect(prevented).toEqual({ blank: true, field: false })
  })
})
