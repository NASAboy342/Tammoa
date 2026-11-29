import { describe, expect, it } from 'vitest'
import { atBottom, hasTriggerType, liveAnswer, nextRunText, progressLine, scheduleLine, sendsOnKey } from '../chat'
import { paramShown } from '../toolCalls'
import type { FlowRun, NodeRun } from '@/services/runApi'
import type { ScheduleInfo } from '@/services/scheduleApi'

const run = (nodes: Partial<NodeRun>[]): FlowRun => ({ id: 'r', flowId: 'f', flowName: 'F', status: 'running', startedAt: '2026-01-01T00:00:00Z', revision: 1, nodes: nodes.map((n) => ({ status: 'pending', nodeId: 'x', ...n })) as NodeRun[] })
const sched = (p: Partial<ScheduleInfo> = {}): ScheduleInfo => ({ flowId: 'f', flowName: 'F', nodeId: 's', nodeName: 'S', enabled: true, summary: 'Every 5 minutes', ...p })

describe('liveAnswer', () => {
  it('is empty without a run or while nothing streams', () => {
    expect(liveAnswer(undefined)).toEqual({ text: '', thinking: '' })
    expect(liveAnswer(run([{ nodeId: 'a', status: 'running' }]))).toEqual({ text: '', thinking: '' })
  })
  it('takes the newest running card that is writing, ignores finished ones', () => {
    const r = run([
      { nodeId: 'a', status: 'running', live: { text: 'first' } },
      { nodeId: 'b', status: 'running', live: { text: 'second', thinking: 'hmm' } },
      { nodeId: 'c', status: 'succeeded', live: { text: 'stale' } },
    ])
    expect(liveAnswer(r)).toEqual({ text: 'second', thinking: 'hmm' })
  })
})

describe('progressLine', () => {
  it('names the running cards, falls back to plain words', () => {
    expect(progressLine(undefined, {})).toBe('Starting')
    expect(progressLine(run([{ nodeId: 'a', status: 'succeeded' }]), {})).toBe('Working')
    expect(progressLine(run([{ nodeId: 'a', status: 'running' }, { nodeId: 'b', status: 'running' }]), { a: 'Ask' })).toBe('Running Ask, a card')
  })
})

describe('keys and scrolling', () => {
  it('Enter sends, Shift+Enter and composing do not', () => {
    expect(sendsOnKey({ key: 'Enter', shiftKey: false })).toBe(true)
    expect(sendsOnKey({ key: 'Enter', shiftKey: true })).toBe(false)
    expect(sendsOnKey({ key: 'Enter', shiftKey: false, isComposing: true })).toBe(false)
    expect(sendsOnKey({ key: 'a', shiftKey: false })).toBe(false)
  })
  it('atBottom allows a little slack', () => {
    expect(atBottom({ scrollTop: 500, clientHeight: 300, scrollHeight: 800 })).toBe(true)
    expect(atBottom({ scrollTop: 470, clientHeight: 300, scrollHeight: 800 })).toBe(true)
    expect(atBottom({ scrollTop: 100, clientHeight: 300, scrollHeight: 800 })).toBe(false)
  })
})

describe('schedule text', () => {
  const now = Date.parse('2026-01-05T12:00:00Z')
  it('nextRunText is short and relative', () => {
    expect(nextRunText(undefined, now)).toBe('')
    expect(nextRunText('nope', now)).toBe('')
    expect(nextRunText('2026-01-05T11:59:00Z', now)).toBe('now')
    expect(nextRunText('2026-01-05T12:00:30Z', now)).toBe('in 30 s')
    expect(nextRunText('2026-01-05T12:05:00Z', now)).toBe('in 5 min')
    expect(nextRunText('2026-01-05T14:00:00Z', now)).toBe('in 2 h')
  })
  it('scheduleLine: none, paused (disabled), problem, or the earliest next run', () => {
    expect(scheduleLine([])).toBeNull()
    expect(scheduleLine([sched({ enabled: false })])).toMatchObject({ text: 'Schedule paused', paused: true, error: false })
    expect(scheduleLine([sched({ error: 'Time is wrong' })])).toMatchObject({ text: 'Schedule problem', title: 'Time is wrong', error: true })
    const l = scheduleLine([sched({ nextRunAt: '2099-01-02T00:00:00Z' }), sched({ nodeId: 't', nextRunAt: '2099-01-01T00:00:00Z' })])!
    expect(l.paused).toBe(false)
    expect(l.text).toMatch(/^Next run /)
    expect(l.title).toContain('Every 5 minutes')
  })
})

describe('hasTriggerType', () => {
  it('finds a trigger type in a list that may be missing', () => {
    expect(hasTriggerType(['trigger.chat'], 'trigger.chat')).toBe(true)
    expect(hasTriggerType(['trigger.manual'], 'trigger.chat')).toBe(false)
    expect(hasTriggerType(undefined, 'trigger.chat')).toBe(false)
  })
})

describe('paramShown (visibleWhen)', () => {
  const time = { key: 'time', visibleWhen: { param: 'mode', values: ['daily', 'weekly'] } }
  it('follows the other setting', () => {
    expect(paramShown(time, { mode: 'interval' })).toBe(false)
    expect(paramShown(time, { mode: 'daily' })).toBe(true)
    expect(paramShown(time, {})).toBe(false)
  })
  it('a param without a rule is shown (the old tool rules still apply)', () => {
    expect(paramShown({ key: 'prompt' }, {})).toBe(true)
    expect(paramShown({ key: 'toolRoot' }, {})).toBe(false)
  })
})
