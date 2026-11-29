import { requestJson } from './httpClient'

export interface ScheduleInfo {
  flowId: string
  flowName: string
  nodeId: string
  nodeName: string
  enabled: boolean
  /** In words: "Every 5 minutes", "Every day at 09:00". */
  summary: string
  /** When it runs next; absent while the flow is disabled or the schedule is invalid. */
  nextRunAt?: string
  lastRunAt?: string
  lastRunId?: string
  error?: string
}

export const scheduleApi = {
  list: () => requestJson<ScheduleInfo[]>('/api/schedules'),
}
