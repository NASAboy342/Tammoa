import { ref } from 'vue'
import { defineStore } from 'pinia'
import { scheduleApi, type ScheduleInfo } from '@/services/scheduleApi'

/** The Schedule triggers of every flow with their next run time (the backend's scheduler owns them; this only displays). */
export const useScheduleStore = defineStore('schedules', () => {
  const schedules = ref<ScheduleInfo[]>([])
  /** Moves every time the list is refreshed, so a "in 5 min" text can recompute. */
  const stamp = ref(Date.now())

  async function load() {
    try {
      schedules.value = await scheduleApi.list()
      stamp.value = Date.now()
    } catch {
      /* decoration: the flow list and editor work without it */
    }
  }

  const forFlow = (flowId: string) => schedules.value.filter((s) => s.flowId === flowId)

  return { schedules, stamp, load, forFlow }
})
