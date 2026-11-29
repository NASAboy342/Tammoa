import { computed, ref } from 'vue'
import { defineStore } from 'pinia'
import { chatApi, type ChatMessage } from '@/services/chatApi'
import { useRunStore } from './runStore'

const message = (e: unknown) => (e instanceof Error ? e.message : String(e))

/** The chat of one flow at a time (the Chat page). The backend owns the conversation; this mirrors it and sends commands. */
export const useChatStore = defineStore('chat', () => {
  const runs = useRunStore()
  const flowId = ref<string | null>(null)
  const messages = ref<ChatMessage[]>([])
  const pendingRunId = ref<string | null>(null)
  const hasChatTrigger = ref(true)
  const loading = ref(false)
  const sending = ref(false)
  const error = ref<string | null>(null)

  const pendingRun = computed(() => (pendingRunId.value ? runs.runs[pendingRunId.value] : undefined))

  async function load(id: string) {
    const first = flowId.value !== id
    flowId.value = id
    if (first) {
      messages.value = []
      pendingRunId.value = null
      loading.value = true
    }
    try {
      const state = await chatApi.get(id)
      if (flowId.value !== id) return // the user moved to another chat meanwhile
      messages.value = state.messages
      pendingRunId.value = state.pendingRunId ?? null
      hasChatTrigger.value = state.hasChatTrigger
      error.value = null
      if (state.pendingRunId && !runs.runs[state.pendingRunId]) void runs.loadForFlow(id) // fetch the run's live state after a reload
    } catch (e) {
      error.value = message(e)
    } finally {
      if (flowId.value === id) loading.value = false
    }
  }

  async function send(text: string): Promise<boolean> {
    const id = flowId.value
    if (!id || sending.value) return false
    sending.value = true
    error.value = null
    try {
      const result = await chatApi.send(id, text)
      messages.value = [...messages.value, result.message]
      pendingRunId.value = result.runId
      void runs.loadForFlow(id)
      return true
    } catch (e) {
      error.value = message(e)
      await load(id) // the message may have been saved even though nothing started
      return false
    } finally {
      sending.value = false
    }
  }

  async function cancel() {
    if (!flowId.value) return
    try {
      await chatApi.cancel(flowId.value)
    } catch (e) {
      error.value = message(e)
    }
  }

  async function clear(): Promise<boolean> {
    if (!flowId.value) return false
    try {
      await chatApi.clear(flowId.value)
      messages.value = []
      error.value = null
      return true
    } catch (e) {
      error.value = message(e)
      return false
    }
  }

  return { flowId, messages, pendingRunId, pendingRun, hasChatTrigger, loading, sending, error, load, send, cancel, clear }
})
