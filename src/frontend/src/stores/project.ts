// 项目 store（05 §4）：一切 EDL 修改走 mutation action；防抖 800ms 保存；422 回滚
import { defineStore } from 'pinia'
import { ref, toRaw } from 'vue'
import { api, ApiError } from '../api/client'
import type { ProjectMeta } from '../api/types'
import type { Edl } from '../types/edl'
import { useHistoryStore } from './history'
import { useSelectionStore } from './selection'

export type SaveState = 'saved' | 'saving' | 'error'

export interface Notice {
  text: string
  at: number
  level: 'error' | 'info'
}

const SAVE_DEBOUNCE_MS = 800

export function lastVersionKey(projectId: string): string {
  return `csve:lastVersion:${projectId}`
}

export const useProjectStore = defineStore('project', () => {
  const projectId = ref('')
  const meta = ref<ProjectMeta | null>(null)
  const edl = ref<Edl | null>(null)
  const saveState = ref<SaveState>('saved')
  const version = ref(0)
  const notice = ref<Notice | null>(null)

  let saveTimer: ReturnType<typeof setTimeout> | null = null
  let lastServerEdl: Edl | null = null
  let saveSeq = 0

  function notify(text: string, level: 'error' | 'info' = 'info'): void {
    notice.value = { text, at: Date.now(), level }
  }

  function clearTimer(): void {
    if (saveTimer !== null) {
      clearTimeout(saveTimer)
      saveTimer = null
    }
  }

  async function load(id: string): Promise<void> {
    clearTimer()
    const history = useHistoryStore()
    const selection = useSelectionStore()
    history.clear()
    selection.clear()
    const detail = await api.getProject(id)
    projectId.value = id
    meta.value = detail.project
    edl.value = detail.edl
    version.value = detail.project.currentVersion
    lastServerEdl = structuredClone(detail.edl)
    saveState.value = 'saved'
    notice.value = null
  }

  /** 后台静默刷新（如代理完成后后端回填了 proxyPath）——不产生历史、不改脏状态 */
  async function refreshFromServer(): Promise<void> {
    const id = projectId.value
    if (!id) return
    const detail = await api.getProject(id)
    if (detail.project.currentVersion > version.value && saveTimer === null && saveState.value === 'saved') {
      version.value = detail.project.currentVersion
      meta.value = detail.project
      edl.value = detail.edl
      lastServerEdl = structuredClone(detail.edl)
      useSelectionStore().validate(detail.edl)
    }
  }

  function scheduleSave(): void {
    saveState.value = 'saving'
    clearTimer()
    saveTimer = setTimeout(() => {
      saveTimer = null
      void saveNow()
    }, SAVE_DEBOUNCE_MS)
  }

  /** 核心 mutation：先 history.push(变更前快照) 再改 → 防抖保存 */
  function mutate(fn: (draft: Edl) => Edl | void): void {
    if (!edl.value) return
    const history = useHistoryStore()
    history.push(toRaw(edl.value))
    const draft = structuredClone(toRaw(edl.value))
    const result = fn(draft)
    edl.value = result ?? draft
    scheduleSave()
  }

  /** 拖拽/连续手势：历史已在手势开始时 push 过，这里只应用新 EDL 并保存 */
  function applyWithoutHistory(next: Edl): void {
    edl.value = next
    scheduleSave()
  }

  /** 手势开始时手动压一份变更前快照 */
  function pushHistorySnapshot(): void {
    if (!edl.value) return
    useHistoryStore().push(toRaw(edl.value))
  }

  function rollback(): void {
    if (!lastServerEdl) return
    edl.value = structuredClone(lastServerEdl)
    version.value = lastServerEdl.version
    useSelectionStore().validate(edl.value)
  }

  async function saveNow(): Promise<void> {
    clearTimer()
    const id = projectId.value
    if (!id || !edl.value) return
    const snapshot = structuredClone(toRaw(edl.value))
    const seq = ++saveSeq
    saveState.value = 'saving'
    try {
      const res = await api.putEdl(id, snapshot)
      if (seq !== saveSeq) return
      version.value = res.version
      if (edl.value) edl.value = { ...edl.value, version: res.version }
      lastServerEdl = snapshot
      lastServerEdl.version = res.version
      if (meta.value) meta.value = { ...meta.value, currentVersion: res.version }
      saveState.value = 'saved'
      try {
        localStorage.setItem(lastVersionKey(id), JSON.stringify({ projectId: id, version: res.version }))
      } catch {
        // localStorage 不可用时忽略
      }
    } catch (e) {
      if (seq !== saveSeq) return
      saveState.value = 'error'
      if (e instanceof ApiError) {
        const detailText = e.details.map((d) => `${d.path} [${d.rule}] ${d.reason}`).join('；')
        notify(`${e.code}: ${e.message}${detailText ? ' —— ' + detailText : ''}`, 'error')
        if (e.status === 422) rollback()
      } else {
        notify(e instanceof Error ? e.message : String(e), 'error')
      }
    }
  }

  function undo(): void {
    if (!edl.value) return
    const history = useHistoryStore()
    const prev = history.undo(toRaw(edl.value))
    if (!prev) return
    edl.value = prev
    useSelectionStore().validate(prev)
    scheduleSave()
  }

  function redo(): void {
    if (!edl.value) return
    const history = useHistoryStore()
    const next = history.redo(toRaw(edl.value))
    if (!next) return
    edl.value = next
    useSelectionStore().validate(next)
    scheduleSave()
  }

  async function restoreVersion(v: number): Promise<void> {
    const id = projectId.value
    if (!id) return
    const res = await api.restoreVersion(id, v)
    await load(id)
    version.value = res.version
    notify(`已恢复到 v${v}（保存为新版本 v${res.version}）`, 'info')
  }

  return {
    projectId, meta, edl, saveState, version, notice,
    load, refreshFromServer, scheduleSave, saveNow, mutate, applyWithoutHistory, pushHistorySnapshot,
    rollback, undo, redo, restoreVersion, notify
  }
})