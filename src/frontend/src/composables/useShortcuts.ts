// 全局快捷键（05 §8）：输入框聚焦时禁用
import { onMounted, onUnmounted } from 'vue'

export interface ShortcutHandlers {
  togglePlay: () => void
  split: () => void
  deleteSelected: () => void
  undo: () => void
  redo: () => void
  save: () => void
  zoom: (direction: 1 | -1) => void
}

function isEditingTarget(target: EventTarget | null): boolean {
  const el = target as HTMLElement | null
  if (!el || !el.tagName) return false
  const tag = el.tagName
  return tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || el.isContentEditable
}

export function useShortcuts(handlers: ShortcutHandlers): void {
  function onKey(e: KeyboardEvent): void {
    if (isEditingTarget(e.target)) return
    const ctrl = e.ctrlKey || e.metaKey
    const key = e.key

    if (ctrl && (key === 'z' || key === 'Z')) {
      e.preventDefault()
      if (e.shiftKey) handlers.redo()
      else handlers.undo()
      return
    }
    if (ctrl && (key === 'y' || key === 'Y')) {
      e.preventDefault()
      handlers.redo()
      return
    }
    if (ctrl && (key === 's' || key === 'S')) {
      e.preventDefault()
      handlers.save()
      return
    }
    if (ctrl || e.altKey) return

    if (key === ' ') {
      e.preventDefault()
      handlers.togglePlay()
      return
    }
    if (key === 's' || key === 'S') {
      e.preventDefault()
      handlers.split()
      return
    }
    if (key === 'Delete' || key === 'Backspace') {
      e.preventDefault()
      handlers.deleteSelected()
      return
    }
    if (key === '+' || key === '=') {
      handlers.zoom(1)
      return
    }
    if (key === '-' || key === '_') {
      handlers.zoom(-1)
    }
  }

  onMounted(() => window.addEventListener('keydown', onKey))
  onUnmounted(() => window.removeEventListener('keydown', onKey))
}