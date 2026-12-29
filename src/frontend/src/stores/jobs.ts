// 任务 store + SSE 连接（02 §2.14 / §3：原生 EventSource，断线重连后全量拉 jobs 兜底）
import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api } from '../api/client'
import type { EdlSavedPayload, JobEventPayload, JobInfo, SourceReadyPayload } from '../api/types'

export const useJobsStore = defineStore('jobs', () => {
  const jobs = ref<Record<string, JobInfo>>({})
  const connected = ref(false)
  const lastEdlSaved = ref<EdlSavedPayload | null>(null)
  const lastSourceReady = ref<SourceReadyPayload | null>(null)
  let es: EventSource | null = null

  function track(job: JobInfo): void {
    jobs.value[job.id] = job
  }

  function connect(): void {
    if (es) return
    es = new EventSource('/api/events')
    es.onopen = () => {
      connected.value = true
    }
    es.onerror = () => {
      connected.value = false
    }
    es.addEventListener('job', (ev) => {
      const p = JSON.parse((ev as MessageEvent).data) as JobEventPayload
      const prev = jobs.value[p.jobId]
      jobs.value[p.jobId] = {
        id: p.jobId,
        projectId: prev?.projectId ?? '',
        type: prev?.type ?? 'proxy',
        state: p.state,
        progress: p.progress,
        error: p.error,
        artifacts: p.artifacts ?? [],
        createdAt: prev?.createdAt ?? '',
        finishedAt: prev?.finishedAt ?? null
      }
    })
    es.addEventListener('edl.saved', (ev) => {
      lastEdlSaved.value = JSON.parse((ev as MessageEvent).data) as EdlSavedPayload
    })
    es.addEventListener('source.ready', (ev) => {
      lastSourceReady.value = JSON.parse((ev as MessageEvent).data) as SourceReadyPayload
    })
  }

  /** 断线重连/进入编辑器时全量拉一次 jobs 状态兜底 */
  async function refresh(projectId: string): Promise<void> {
    try {
      const list = await api.listJobs(projectId)
      for (const j of list) jobs.value[j.id] = { ...jobs.value[j.id], ...j }
    } catch {
      // 忽略：下次重连再拉
    }
  }

  /** 取某项目某类任务里最新的一个 */
  function latest(projectId: string, type: JobInfo['type']): JobInfo | null {
    const arr = Object.values(jobs.value)
      .filter((j) => j.projectId === projectId && j.type === type)
      .sort((a, b) => (b.createdAt > a.createdAt ? 1 : -1))
    return arr[0] ?? null
  }

  function disconnect(): void {
    es?.close()
    es = null
    connected.value = false
  }

  return { jobs, connected, lastEdlSaved, lastSourceReady, track, connect, refresh, latest, disconnect }
})