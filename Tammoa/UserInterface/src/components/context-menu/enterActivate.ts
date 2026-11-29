/**
 * Standard: a focused control is activated by Enter, like a click.
 * Real <button>/<a href> already do it. This covers what the browser does NOT: role="button|tab|radio|menuitem|checkbox|switch|option|link"
 * on a non-button element, native checkboxes/radios (Enter does nothing in a browser), and anything marked `data-activate`.
 * Install once: `installEnterActivation()` in main.ts. Prefer a real <button> for new code; this is the safety net.
 */
const ROLES = new Set(['button', 'tab', 'radio', 'menuitem', 'menuitemcheckbox', 'menuitemradio', 'checkbox', 'switch', 'option', 'link', 'treeitem'])
const NATIVE_ENTER = new Set(['BUTTON', 'TEXTAREA', 'SELECT', 'SUMMARY', 'OPTION'])

export interface KeyLike {
  key: string
  defaultPrevented?: boolean
  isComposing?: boolean
  ctrlKey?: boolean
  metaKey?: boolean
  altKey?: boolean
}

/** Whether Enter on `el` should be turned into `el.click()`. */
export function shouldActivate(el: Element | null, e: KeyLike): boolean {
  if (!el || e.key !== 'Enter' || e.defaultPrevented || e.isComposing || e.ctrlKey || e.metaKey || e.altKey) return false
  if ((el as HTMLElement).isContentEditable) return false
  if (el.hasAttribute('disabled') || el.getAttribute('aria-disabled') === 'true') return false
  if (NATIVE_ENTER.has(el.tagName)) return false // the browser already clicks a button, and Enter belongs to text areas
  if (el.tagName === 'A') return !el.hasAttribute('href') && (ROLES.has(el.getAttribute('role') ?? '') || el.hasAttribute('data-activate'))
  if (el.tagName === 'INPUT') {
    const type = (el as HTMLInputElement).type
    return type === 'checkbox' || type === 'radio' // Enter submits a form from other inputs: leave those alone
  }
  return ROLES.has(el.getAttribute('role') ?? '') || el.hasAttribute('data-activate')
}

export function installEnterActivation(doc: Document = document): () => void {
  const onKey = (e: KeyboardEvent) => {
    const el = doc.activeElement
    if (!shouldActivate(el, e)) return
    e.preventDefault()
    ;(el as HTMLElement).click()
  }
  doc.addEventListener('keydown', onKey)
  return () => doc.removeEventListener('keydown', onKey)
}
