<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import AppIcon from '@/components/icons/AppIcon.vue'
import ConfirmDialog from '@/components/ConfirmDialog.vue'
import ContextMenu from '@/components/context-menu/ContextMenu.vue'
import { useContextMenu } from '@/components/context-menu/useContextMenu'
import { tidy, type MenuItem } from '@/components/context-menu/contextMenu'
import { flowApi } from '@/services/flowApi'
import type { ChatRole } from '@/services/chatApi'
import { useChatStore } from '@/stores/chatStore'
import { useRunStore } from '@/stores/runStore'
import { atBottom, liveAnswer, progressLine, sendsOnKey } from '@/helpers/chat'
import { formatWhen } from '@/helpers/flowHelpers'
import type { IconName } from '@/components/icons/icons'

const route = useRoute()
const id = String(route.params.id)
const chat = useChatStore()
const runs = useRunStore()

const flowName = ref('')
const cardNames = ref<Record<string, string>>({})
const draft = ref('')
const list = ref<HTMLElement | null>(null)
const box = ref<HTMLTextAreaElement | null>(null)
const menu = useContextMenu()
const copy = (text: string) => void navigator.clipboard?.writeText(text).catch(() => {})
function messageMenu(text: string): MenuItem[] {
  return [{ id: 'copy-message', label: 'Copy message', icon: 'copy', run: () => copy(text) }, ...chatMenu()]
}
function chatMenu(): MenuItem[] {
  return tidy([{ id: 'clear-chat', label: 'Clear the conversation…', icon: 'trash', danger: true, separatorBefore: true, disabled: pending.value || chat.messages.length === 0, run: () => { clearError.value = null; clearing.value = true } }])
}
const clearing = ref(false)
const clearError = ref<string | null>(null)

const pending = computed(() => chat.pendingRunId !== null)
const live = computed(() => liveAnswer(chat.pendingRun))
const status = computed(() => progressLine(chat.pendingRun, cardNames.value))
const canSend = computed(() => draft.value.trim().length > 0 && !pending.value && !chat.sending && chat.hasChatTrigger)

const ROLE: Record<ChatRole, { icon: IconName; label: string }> = {
  user: { icon: 'user', label: 'You' },
  assistant: { icon: 'bot', label: 'Reply' },
  error: { icon: 'alert', label: 'No reply' },
}

onMounted(async () => {
  await chat.load(id)
  try {
    const flow = await flowApi.get(id)
    flowName.value = flow.name
    cardNames.value = Object.fromEntries((flow.definition.nodes as { id: string; name?: string }[] | undefined ?? []).map((n) => [n.id, n.name ?? n.id]))
  } catch {
    /* the chat itself reports its own errors; the name is only decoration */
  }
  scrollEnd(true)
  box.value?.focus()
})

// the backend says the conversation changed (a reply arrived, the chat was cleared elsewhere)
watch(
  () => runs.chatVersion[id],
  () => void chat.load(id),
)

// keep the end in view while new text arrives, but only if the reader has not scrolled up
function scrollEnd(force = false) {
  void nextTick(() => {
    const el = list.value
    if (el && (force || atBottom(el, 120))) el.scrollTop = el.scrollHeight
  })
}
watch(() => [chat.messages.length, pending.value, live.value.text, live.value.thinking], () => scrollEnd())

async function send() {
  if (!canSend.value) return
  const text = draft.value
  draft.value = ''
  if (await chat.send(text)) scrollEnd(true)
  else draft.value = text // keep what was typed when it could not be sent
  void nextTick(() => box.value?.focus())
}

function onKey(e: KeyboardEvent) {
  if (sendsOnKey(e)) {
    e.preventDefault()
    void send()
  }
}

async function confirmClear() {
  clearError.value = null
  if (await chat.clear()) clearing.value = false
  else clearError.value = chat.error
}

const btn = 'inline-flex min-h-9 items-center gap-2 rounded-control border border-line-strong px-3 text-xs font-semibold hover:bg-surface-hover disabled:opacity-40'
</script>

<template>
  <section class="mx-auto flex h-full max-w-3xl flex-col px-4" data-testid="chat">
    <header class="flex flex-wrap items-center gap-2 border-b border-line py-2.5">
      <RouterLink :to="{ name: 'flows' }" class="inline-flex min-h-9 items-center gap-1.5 text-xs font-semibold text-ink-soft hover:text-ink" data-testid="chat-back">
        <AppIcon name="arrow-left" :size="14" /> Flows
      </RouterLink>
      <h1 class="flex min-w-0 flex-1 items-center gap-2 text-lg font-bold tracking-tight">
        <AppIcon name="message-circle" :size="20" class="shrink-0" />
        <span class="truncate" :title="flowName" data-testid="chat-title">{{ flowName || 'Chat' }}</span>
      </h1>
      <RouterLink :to="{ name: 'flow-edit', params: { id } }" :class="btn" title="Open the flow to change how it answers" data-testid="chat-open-flow">
        <AppIcon name="git-branch" :size="14" /> Flow
      </RouterLink>
      <button type="button" :class="btn" :disabled="pending || chat.messages.length === 0" title="Clear the conversation" aria-label="Clear the conversation" data-testid="chat-clear" @click="clearError = null; clearing = true">
        <AppIcon name="trash" :size="14" /> Clear
      </button>
    </header>

    <p v-if="chat.error" class="mt-3 flex items-start gap-1.5 rounded-control border-2 border-dashed border-ink p-2.5 text-xs font-semibold" data-testid="chat-error">
      <AppIcon name="alert" :size="14" class="mt-0.5 shrink-0" /> {{ chat.error }}
    </p>

    <p v-if="chat.loading" class="flex items-center gap-2 py-6 text-muted" data-testid="chat-loading"><AppIcon name="loader" :size="15" class="animate-spin" /> Loading</p>

    <div v-else-if="!chat.hasChatTrigger" class="my-6 rounded-card border border-dashed border-line-strong p-6 text-center" data-testid="chat-no-trigger">
      <AppIcon name="message-circle" :size="36" class="mx-auto text-muted" />
      <p class="mt-2 font-bold">This flow has no Chat trigger</p>
      <p class="mx-auto mt-1 max-w-sm text-xs text-ink-soft">Add a <strong>Chat trigger</strong> card to the flow, connect it to your AI card and end with a <strong>Chat reply</strong> card. Then this page becomes its chat room.</p>
      <RouterLink :to="{ name: 'flow-edit', params: { id } }" :class="[btn, 'mt-4']" data-testid="chat-no-trigger-open"><AppIcon name="git-branch" :size="14" /> Open the flow</RouterLink>
    </div>

    <template v-else>
      <div ref="list" class="min-h-0 flex-1 space-y-3 overflow-y-auto py-4" data-testid="chat-messages" aria-live="polite" @contextmenu="menu.open($event, chatMenu())">
        <div v-if="chat.messages.length === 0 && !pending" class="mt-10 text-center text-xs text-ink-soft" data-testid="chat-empty">
          <AppIcon name="message-circle" :size="36" class="mx-auto text-muted" />
          <p class="mt-2 font-semibold">Say something</p>
          <p class="mt-1">Each message starts the flow; the answer of its Chat reply card shows up here.</p>
        </div>

        <article
          v-for="m in chat.messages"
          :key="m.id"
          class="flex gap-2"
          :class="m.role === 'user' ? 'flex-row-reverse' : ''"
          :data-testid="`chat-msg-${m.role}`"
          @contextmenu.stop="menu.open($event, messageMenu(m.text))"
        >
          <AppIcon :name="ROLE[m.role].icon" :size="16" class="mt-2 shrink-0 text-muted" />
          <div
            class="max-w-[85%] rounded-card px-3 py-2"
            :class="m.role === 'user' ? 'border-2 border-ink' : m.role === 'error' ? 'border-2 border-dashed border-ink' : 'border border-line-strong'"
          >
            <p class="whitespace-pre-wrap break-words text-sm" data-testid="chat-msg-text">{{ m.text }}</p>
            <p class="mt-1 flex items-center gap-1 text-[11px] text-muted"><AppIcon name="clock" :size="10" /> {{ formatWhen(m.createdAt) }}</p>
          </div>
        </article>

        <article v-if="pending" class="flex gap-2" data-testid="chat-pending">
          <AppIcon name="bot" :size="16" class="mt-2 shrink-0 text-muted" />
          <div class="max-w-[85%] rounded-card border border-dashed border-line-strong px-3 py-2">
            <p v-if="live.text" class="whitespace-pre-wrap break-words text-sm" data-testid="chat-live-text">{{ live.text }}</p>
            <p class="flex items-center gap-1.5 text-xs text-ink-soft" :class="live.text ? 'mt-1' : ''" data-testid="chat-status">
              <AppIcon name="loader" :size="12" class="animate-spin" /> {{ status }}<template v-if="live.thinking && !live.text"> · thinking</template>
            </p>
          </div>
        </article>
      </div>

      <form class="flex items-end gap-2 border-t border-line py-3" @submit.prevent="send">
        <span class="relative block flex-1">
          <AppIcon name="message-circle" :size="15" class="pointer-events-none absolute left-3 top-3 text-muted" />
          <textarea
            ref="box"
            v-model="draft"
            rows="2"
            maxlength="20000"
            aria-label="Message"
            placeholder="Write a message (Enter sends, Shift+Enter for a new line)"
            class="block max-h-40 min-h-[3.25rem] w-full resize-y rounded-control border border-line-strong bg-surface py-2 pl-9 pr-3 text-sm focus:border-ink focus:outline-none"
            data-testid="chat-input"
            @keydown="onKey"
          />
        </span>
        <button v-if="pending" type="button" class="inline-flex min-h-9 items-center gap-2 rounded-control border-2 border-ink px-3.5 text-xs font-semibold hover:bg-surface-hover" title="Stop the reply" data-testid="chat-stop" @click="chat.cancel()">
          <AppIcon name="stop" :size="15" /> Stop
        </button>
        <button v-else type="submit" :disabled="!canSend" class="inline-flex min-h-9 items-center gap-2 rounded-control border border-ink bg-ink px-3.5 text-xs font-semibold text-on-ink hover:opacity-90 disabled:opacity-40" data-testid="chat-send">
          <AppIcon :name="chat.sending ? 'loader' : 'send'" :size="15" :class="chat.sending ? 'animate-spin' : ''" /> Send
        </button>
      </form>
    </template>

    <ContextMenu v-if="menu.state.value" v-bind="menu.state.value" label="Chat actions" @close="menu.close" />
    <ConfirmDialog
      v-if="clearing"
      title="Clear the conversation?"
      message="Every message of this chat is deleted. The flow itself is not changed."
      confirm-label="Clear"
      confirm-icon="trash"
      danger
      :error="clearError"
      @confirm="confirmClear"
      @cancel="clearing = false"
    />
  </section>
</template>
