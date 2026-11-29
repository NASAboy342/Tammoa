import { shallowRef } from 'vue'
import type { MenuItem } from './contextMenu'

export interface OpenMenu {
  items: MenuItem[]
  x: number
  y: number
}

/** State for ONE `<ContextMenu>` per view: `menu.open($event, items)` from `@contextmenu`; render `<ContextMenu v-if="menu.state.value" v-bind="menu.state.value" @close="menu.close" />`. */
export function useContextMenu() {
  const state = shallowRef<OpenMenu | null>(null)

  /** Opens at the pointer; for the keyboard (ContextMenu key / Shift+F10) the browser sends no coordinates, so it opens at the element. */
  function open(e: MouseEvent, items: MenuItem[]) {
    e.preventDefault()
    e.stopPropagation()
    if (items.length === 0) return
    let { clientX: x, clientY: y } = e
    if (x === 0 && y === 0 && e.target instanceof Element) {
      const r = e.target.getBoundingClientRect()
      x = r.left + Math.min(r.width, 24)
      y = r.top + Math.min(r.height, 24)
    }
    state.value = { items, x, y }
  }

  const close = () => (state.value = null)

  return { state, open, close }
}
