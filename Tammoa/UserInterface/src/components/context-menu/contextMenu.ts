/** Pure logic of the right-click menu (no DOM, so it is unit-tested). */
export interface MenuItem {
  id: string
  label: string
  /** An icon name of the shared AppIcon set (hard rule 7: every clickable has an icon). */
  icon: string
  /** The keyboard shortcut that does the same thing, shown at the right (use `shortcut('D')`). */
  shortcut?: string
  disabled?: boolean
  /** Destructive action (delete, remove): drawn with a heavy outline. */
  danger?: boolean
  /** Draw a divider above this item. */
  separatorBefore?: boolean
  run: () => void
}

export const isMac = (platform: string = typeof navigator === 'undefined' ? '' : navigator.platform): boolean => /mac|iphone|ipad/i.test(platform)

/** "⌘D" on macOS, "Ctrl+D" elsewhere. Pass `Shift+D`-style text for combinations. */
export const shortcut = (key: string, mac: boolean = isMac()): string => (mac ? `⌘${key.replace('Shift+', '⇧')}` : `Ctrl+${key}`)

/** Keeps a menu of `w` x `h` fully inside the window, preferring to open at the click point (flipping to the other side of it when it would overflow). */
export function clampMenu(x: number, y: number, w: number, h: number, vw: number, vh: number, margin = 6): { left: number; top: number } {
  const left = x + w + margin > vw ? Math.max(margin, x - w) : x
  const top = y + h + margin > vh ? Math.max(margin, y - h) : y
  return { left: Math.min(Math.max(margin, left), Math.max(margin, vw - w - margin)), top: Math.min(Math.max(margin, top), Math.max(margin, vh - h - margin)) }
}

const usable = (it: MenuItem | undefined): boolean => !!it && !it.disabled

/** The next enabled item in a direction (wraps around); -1 when nothing can be chosen. `from` -1 = nothing focused yet. */
export function nextIndex(items: MenuItem[], from: number, dir: 1 | -1): number {
  const n = items.length
  if (n === 0 || !items.some(usable)) return -1
  let i = from
  for (let step = 0; step < n; step++) {
    i = i < 0 ? (dir === 1 ? 0 : n - 1) : (i + dir + n) % n
    if (usable(items[i])) return i
  }
  return -1
}

export const firstIndex = (items: MenuItem[]): number => nextIndex(items, -1, 1)
export const lastIndex = (items: MenuItem[]): number => nextIndex(items, -1, -1)

/** Drops items that have nothing to offer and a leading/duplicate divider, so a menu never starts or ends with a line. */
export function tidy(items: (MenuItem | false | null | undefined)[]): MenuItem[] {
  const list = items.filter((i): i is MenuItem => !!i)
  return list.map((it, idx) => (idx === 0 && it.separatorBefore ? { ...it, separatorBefore: false } : it))
}
