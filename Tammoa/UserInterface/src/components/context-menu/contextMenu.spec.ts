import { describe, expect, it } from 'vitest'
import { clampMenu, firstIndex, lastIndex, nextIndex, shortcut, tidy, type MenuItem } from './contextMenu'
import { shouldActivate } from './enterActivate'
import { keepsNativeMenu } from './contextPolicy'

const item = (id: string, extra: Partial<MenuItem> = {}): MenuItem => ({ id, label: id, icon: 'x', run: () => {}, ...extra })
const el = (html: string) => {
  const host = document.createElement('div')
  host.innerHTML = html
  return host.firstElementChild!
}

describe('shortcut', () => {
  it('uses the command key on a Mac and Ctrl elsewhere', () => {
    expect(shortcut('D', true)).toBe('⌘D')
    expect(shortcut('D', false)).toBe('Ctrl+D')
    expect(shortcut('Shift+Z', true)).toBe('⌘⇧Z')
  })
})

describe('clampMenu', () => {
  it('opens at the pointer when there is room', () => expect(clampMenu(100, 80, 200, 150, 1000, 800)).toEqual({ left: 100, top: 80 }))
  it('flips to the other side of the pointer near the right/bottom edge', () => {
    expect(clampMenu(950, 80, 200, 150, 1000, 800)).toEqual({ left: 750, top: 80 })
    expect(clampMenu(100, 750, 200, 150, 1000, 800)).toEqual({ left: 100, top: 600 })
  })
  it('never leaves the window, even when the menu is bigger than it', () => {
    expect(clampMenu(10, 10, 2000, 2000, 500, 400)).toEqual({ left: 6, top: 6 })
  })
})

describe('nextIndex', () => {
  const items = [item('a'), item('b', { disabled: true }), item('c'), item('d', { disabled: true })]
  it('skips disabled items and wraps', () => {
    expect(nextIndex(items, 0, 1)).toBe(2)
    expect(nextIndex(items, 2, 1)).toBe(0)
    expect(nextIndex(items, 0, -1)).toBe(2)
    expect(nextIndex(items, -1, 1)).toBe(0)
    expect(nextIndex(items, -1, -1)).toBe(2)
  })
  it('first / last enabled; -1 when nothing can be chosen', () => {
    expect(firstIndex(items)).toBe(0)
    expect(lastIndex(items)).toBe(2)
    expect(nextIndex([item('a', { disabled: true })], -1, 1)).toBe(-1)
    expect(nextIndex([], -1, 1)).toBe(-1)
  })
})

describe('tidy', () => {
  it('drops falsy entries and a divider on the first item', () => {
    const list = tidy([false, item('a', { separatorBefore: true }), null, item('b', { separatorBefore: true })])
    expect(list.map((i) => i.id)).toEqual(['a', 'b'])
    expect(list.map((i) => !!i.separatorBefore)).toEqual([false, true])
  })
})

describe('shouldActivate (Enter = click)', () => {
  const enter = { key: 'Enter' }
  it('activates custom controls with a button-like role, a checkbox/radio, or data-activate', () => {
    expect(shouldActivate(el('<div role="button" tabindex="0"></div>'), enter)).toBe(true)
    expect(shouldActivate(el('<li role="tab"></li>'), enter)).toBe(true)
    expect(shouldActivate(el('<span role="switch"></span>'), enter)).toBe(true)
    expect(shouldActivate(el('<div data-activate></div>'), enter)).toBe(true)
    expect(shouldActivate(el('<input type="checkbox">'), enter)).toBe(true)
    expect(shouldActivate(el('<input type="radio">'), enter)).toBe(true)
    expect(shouldActivate(el('<a role="button"></a>'), enter)).toBe(true)
  })
  it('leaves alone what the browser already handles or what needs Enter', () => {
    expect(shouldActivate(el('<button></button>'), enter)).toBe(false)
    expect(shouldActivate(el('<a href="#x"></a>'), enter)).toBe(false)
    expect(shouldActivate(el('<textarea></textarea>'), enter)).toBe(false)
    expect(shouldActivate(el('<input type="text">'), enter)).toBe(false)
    expect(shouldActivate(el('<select></select>'), enter)).toBe(false)
    expect(shouldActivate(el('<div></div>'), enter)).toBe(false)
  })
  it('ignores other keys, modifiers, handled or composing events and disabled controls', () => {
    const b = el('<div role="button"></div>')
    expect(shouldActivate(b, { key: ' ' })).toBe(false)
    expect(shouldActivate(b, { key: 'Enter', ctrlKey: true })).toBe(false)
    expect(shouldActivate(b, { key: 'Enter', defaultPrevented: true })).toBe(false)
    expect(shouldActivate(b, { key: 'Enter', isComposing: true })).toBe(false)
    expect(shouldActivate(el('<div role="button" aria-disabled="true"></div>'), enter)).toBe(false)
    expect(shouldActivate(null, enter)).toBe(false)
  })
})

describe('keepsNativeMenu', () => {
  it('keeps the native menu for text fields, editors and a text selection only', () => {
    expect(keepsNativeMenu(el('<input type="text">'), false)).toBe(true)
    expect(keepsNativeMenu(el('<textarea></textarea>'), false)).toBe(true)
    expect(keepsNativeMenu(el('<div class="cm-content"></div>'), false)).toBe(true)
    expect(keepsNativeMenu(el('<div></div>'), true)).toBe(true)
    expect(keepsNativeMenu(el('<div></div>'), false)).toBe(false)
    expect(keepsNativeMenu(el('<input type="checkbox">'), false)).toBe(false)
  })
})
