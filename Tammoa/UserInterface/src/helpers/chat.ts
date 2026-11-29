import type { FlowRun } from '@/services/runApi'
import type { ScheduleInfo } from '@/services/scheduleApi'

export const CHAT_TRIGGER = 'trigger.chat'
export const SCHEDULE_TRIGGER = 'trigger.schedule'

/** What the model is writing right now: the live answer of the card that is running (the newest one that has any). */
export function liveAnswer(run: FlowRun | undefined): { text: string; thinking: string } {
  const live = [...(run?.nodes ?? [])].reverse().find((n) => n.status === 'running' && (n.live?.text || n.live?.thinking))?.live
  return { text: live?.text ?? '', thinking: live?.thinking ?? '' }
}

/** One short line about what the flow is doing ("Running Summarize"), from the run and the card names of the flow. */
export function progressLine(run: FlowRun | undefined, names: Record<string, string>): string {
  if (!run) return 'Starting'
  const running = run.nodes.filter((n) => n.status === 'running')
  if (running.length === 0) return 'Working'
  return `Running ${running.map((n) => names[n.nodeId] ?? 'a card').join(', ')}`
}

/** Enter sends, Shift+Enter makes a new line (and Enter while an input method is composing is left alone). */
export function sendsOnKey(e: { key: string; shiftKey: boolean; isComposing?: boolean }): boolean {
  return e.key === 'Enter' && !e.shiftKey && !e.isComposing
}

/** Whether the list is scrolled to (near) the end, so new text may keep it there. */
export function atBottom(el: { scrollTop: number; clientHeight: number; scrollHeight: number }, slack = 40): boolean {
  return el.scrollHeight - el.scrollTop - el.clientHeight <= slack
}

/** "in 5 min", "in 2 h", "tomorrow 09:00"-style short text for the next run; the exact time goes in the tooltip. */
export function nextRunText(iso: string | undefined, now: number = Date.now()): string {
  if (!iso) return ''
  const t = new Date(iso).getTime()
  if (Number.isNaN(t)) return ''
  const s = Math.round((t - now) / 1000)
  if (s <= 0) return 'now'
  if (s < 60) return `in ${s} s`
  if (s < 3600) return `in ${Math.round(s / 60)} min`
  if (s < 86400) return `in ${Math.round(s / 3600)} h`
  return new Date(t).toLocaleString(undefined, { weekday: 'short', hour: '2-digit', minute: '2-digit' })
}

/** The line a flow shows for its schedules: the earliest next run, or why there is none. */
export function scheduleLine(schedules: ScheduleInfo[]): { text: string; title: string; paused: boolean; error: boolean } | null {
  if (schedules.length === 0) return null
  const bad = schedules.find((s) => s.error)
  if (bad) return { text: 'Schedule problem', title: bad.error ?? '', paused: false, error: true }
  const upcoming = schedules.filter((s) => s.nextRunAt).sort((a, b) => a.nextRunAt!.localeCompare(b.nextRunAt!))[0]
  const summary = schedules.map((s) => s.summary).join('; ')
  if (!upcoming) return { text: 'Schedule paused', title: `${summary}. Switch the flow to Enabled to start it.`, paused: true, error: false }
  return { text: `Next run ${nextRunText(upcoming.nextRunAt)}`, title: `${summary}. Next: ${new Date(upcoming.nextRunAt!).toLocaleString()}`, paused: false, error: false }
}

export const hasTriggerType = (triggers: string[] | undefined, type: string) => !!triggers?.includes(type)
