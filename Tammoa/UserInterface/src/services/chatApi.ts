import { requestJson } from './httpClient'

export type ChatRole = 'user' | 'assistant' | 'error'

export interface ChatMessage {
  id: string
  flowId: string
  role: ChatRole
  text: string
  /** The run that produced this message (replies and errors). */
  runId?: string
  createdAt: string
}

export interface ChatState {
  messages: ChatMessage[]
  /** Set while the flow is still working on a reply. */
  pendingRunId?: string
  hasChatTrigger: boolean
}

const base = (flowId: string) => `/api/flows/${flowId}/chat`

export const chatApi = {
  get: (flowId: string) => requestJson<ChatState>(base(flowId)),
  send: (flowId: string, text: string) =>
    requestJson<{ message: ChatMessage; runId: string }>(`${base(flowId)}/messages`, { method: 'POST', body: JSON.stringify({ text }) }),
  cancel: (flowId: string) => requestJson<void>(`${base(flowId)}/cancel`, { method: 'POST' }),
  clear: (flowId: string) => requestJson<void>(base(flowId), { method: 'DELETE' }),
}
