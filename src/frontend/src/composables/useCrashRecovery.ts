// 崩溃恢复（05 §9）：保存成功时 localStorage 记 {projectId, version}；进入编辑器时若服务端版本 < 本地记录 → 提示恢复
import { ref } from 'vue'
import { lastVersionKey } from '../stores/project'

export interface PendingRecovery {
  projectId: string
  version: number
}

export function useCrashRecovery() {
  const pending = ref<PendingRecovery | null>(null)

  function check(projectId: string, serverVersion: number): void {
    pending.value = null
    try {
      const raw = localStorage.getItem(lastVersionKey(projectId))
      if (!raw) return
      const data = JSON.parse(raw) as { projectId?: string; version?: number }
      if (data && data.projectId === projectId && typeof data.version === 'number' && data.version > serverVersion) {
        pending.value = { projectId, version: data.version }
      }
    } catch {
      // localStorage 损坏时忽略
    }
  }

  function dismiss(): void {
    pending.value = null
  }

  return { pending, check, dismiss }
}