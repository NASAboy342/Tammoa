<script setup lang="ts">
/**
 * The right-click menu. Presentational: items in, `close` out. Opened by `useContextMenu`.
 * Keyboard: Up/Down/Home/End move, Enter or Space choose, Esc closes (focus returns to where it was), Tab closes.
 * Closes on outside click, scroll, resize and when the window loses focus.
 */
import { nextTick, onMounted, onUnmounted, ref } from 'vue'
import AppIcon from '@/components/icons/AppIcon.vue'
import type { IconName } from '@/components/icons/icons'
import { clampMenu, firstIndex, lastIndex, nextIndex, type MenuItem } from './contextMenu'

const props = defineProps<{ items: MenuItem[]; x: number; y: number; label?: string }>()
const emit = defineEmits<{ close: [] }>()

const root = ref<HTMLElement | null>(null)
const pos = ref({ left: props.x, top: props.y })
const buttons = () => Array.from(root.value?.querySelectorAll<HTMLButtonElement>('[role=menuitem]') ?? [])
let returnTo: HTMLElement | null = null

function focusAt(i: number) {
  if (i >= 0) buttons()[i]?.focus()
}
const current = () => buttons().indexOf(document.activeElement as HTMLButtonElement)

function onKey(e: KeyboardEvent) {
  const k = e.key
  if (k === 'Escape') return stop(e, () => emit('close'))
  if (k === 'Tab') return emit('close')
  const move = k === 'ArrowDown' ? nextIndex(props.items, current(), 1) : k === 'ArrowUp' ? nextIndex(props.items, current(), -1) : k === 'Home' ? firstIndex(props.items) : k === 'End' ? lastIndex(props.items) : null
  if (move !== null) return stop(e, () => focusAt(move))
}
function stop(e: Event, fn: () => void) {
  e.preventDefault()
  e.stopPropagation()
  fn()
}

function onOutside(e: Event) {
  if (root.value && !root.value.contains(e.target as Node)) emit('close')
}
const onAway = () => emit('close')

function choose(it: MenuItem) {
  if (it.disabled) return
  emit('close')
  it.run()
}

onMounted(async () => {
  returnTo = document.activeElement instanceof HTMLElement ? document.activeElement : null
  await nextTick()
  const r = root.value!.getBoundingClientRect()
  pos.value = clampMenu(props.x, props.y, r.width, r.height, window.innerWidth, window.innerHeight)
  focusAt(firstIndex(props.items))
  document.addEventListener('pointerdown', onOutside, true)
  document.addEventListener('contextmenu', onOutside, true)
  window.addEventListener('blur', onAway)
  window.addEventListener('resize', onAway)
  window.addEventListener('scroll', onAway, true)
})
onUnmounted(() => {
  document.removeEventListener('pointerdown', onOutside, true)
  document.removeEventListener('contextmenu', onOutside, true)
  window.removeEventListener('blur', onAway)
  window.removeEventListener('resize', onAway)
  window.removeEventListener('scroll', onAway, true)
  if (returnTo?.isConnected) returnTo.focus({ preventScroll: true })
})
</script>

<template>
  <Teleport to="body">
    <div
      ref="root"
      role="menu"
      :aria-label="label ?? 'Actions'"
      class="fixed z-[60] min-w-48 max-w-72 rounded-control border-2 border-ink bg-surface p-1 shadow-lg"
      :style="{ left: `${pos.left}px`, top: `${pos.top}px` }"
      data-testid="context-menu"
      @keydown="onKey"
      @contextmenu.prevent
    >
      <template v-for="it in items" :key="it.id">
        <div v-if="it.separatorBefore" role="separator" class="my-1 border-t border-line" />
        <button
          type="button"
          role="menuitem"
          :disabled="it.disabled"
          tabindex="-1"
          class="flex w-full items-center gap-2.5 rounded-control border border-transparent px-2.5 py-1.5 text-left text-xs font-semibold hover:bg-surface-hover focus:bg-surface-hover focus:outline-none focus-visible:border-ink disabled:opacity-40"
          :class="it.danger ? 'border-dashed !border-line-strong' : ''"
          :data-testid="`menu-${it.id}`"
          @click="choose(it)"
        >
          <AppIcon :name="it.icon as IconName" :size="14" class="shrink-0" />
          <span class="min-w-0 flex-1 truncate">{{ it.label }}</span>
          <span v-if="it.shortcut" class="shrink-0 text-[11px] font-normal text-muted">{{ it.shortcut }}</span>
        </button>
      </template>
    </div>
  </Teleport>
</template>
