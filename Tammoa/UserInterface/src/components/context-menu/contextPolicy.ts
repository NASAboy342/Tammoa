/**
 * Standard: the browser's own right-click menu ("Back", "Reload", "Inspect") must never show in a desktop app.
 * Our menus call preventDefault themselves. For everything else this stops the default, EXCEPT where the native menu is useful:
 * text fields and code editors (cut / copy / paste / spell check) and a text selection (Copy). Install once in main.ts.
 */
export const EDITABLE = 'input:not([type=checkbox]):not([type=radio]):not([type=button]), textarea, select, [contenteditable=""], [contenteditable="true"], .cm-content'

export function keepsNativeMenu(target: Element | null, hasSelection: boolean): boolean {
  return hasSelection || !!target?.closest(EDITABLE)
}

export function installContextMenuPolicy(doc: Document = document): () => void {
  const onMenu = (e: MouseEvent) => {
    if (e.defaultPrevented) return // a component showed its own menu
    const selected = (doc.defaultView?.getSelection()?.toString() ?? '') !== ''
    if (!keepsNativeMenu(e.target as Element | null, selected)) e.preventDefault()
  }
  doc.addEventListener('contextmenu', onMenu)
  return () => doc.removeEventListener('contextmenu', onMenu)
}
