// 历史栈 store（05 §4）：快照深拷贝，past/future 各上限 50
import { defineStore } from 'pinia'
import { ref } from 'vue'
import type { Edl } from '../types/edl'

const LIMIT = 50

export const useHistoryStore = defineStore('history', () => {
  const past = ref<Edl[]>([])
  const future = ref<Edl[]>([])

  function push(snapshot: Edl): void {
    past.value.push(structuredClone(snapshot))
    if (past.value.length > LIMIT) past.value.shift()
    future.value = []
  }

  function undo(current: Edl): Edl | null {
    const prev = past.value.pop()
    if (!prev) return null
    future.value.push(structuredClone(current))
    if (future.value.length > LIMIT) future.value.shift()
    return structuredClone(prev)
  }

  function redo(current: Edl): Edl | null {
    const next = future.value.pop()
    if (!next) return null
    past.value.push(structuredClone(current))
    if (past.value.length > LIMIT) past.value.shift()
    return structuredClone(next)
  }

  function clear(): void {
    past.value = []
    future.value = []
  }

  return { past, future, push, undo, redo, clear }
})