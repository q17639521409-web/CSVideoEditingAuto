// 选区 store（05 §4）：选中不进历史
import { defineStore } from 'pinia'
import { ref } from 'vue'
import type { Edl } from '../types/edl'

export type SelectionKind = 'clip' | 'segment' | 'transition' | 'music'

export const SEGMENT_SEP = '#'
export const TRANSITION_SEP = '|'

export function segmentSelectionId(clipId: string, segIndex: number): string {
  return `${clipId}${SEGMENT_SEP}${segIndex}`
}
export function parseSegmentSelectionId(id: string): { clipId: string; segIndex: number } | null {
  const i = id.lastIndexOf(SEGMENT_SEP)
  if (i <= 0) return null
  const segIndex = Number(id.slice(i + 1))
  if (!Number.isInteger(segIndex)) return null
  return { clipId: id.slice(0, i), segIndex }
}
export function transitionSelectionId(a: string, b: string): string {
  return `${a}${TRANSITION_SEP}${b}`
}
export function parseTransitionSelectionId(id: string): { a: string; b: string } | null {
  const i = id.indexOf(TRANSITION_SEP)
  if (i <= 0) return null
  return { a: id.slice(0, i), b: id.slice(i + 1) }
}

export const useSelectionStore = defineStore('selection', () => {
  const kind = ref<SelectionKind | null>(null)
  const id = ref<string | null>(null)

  function select(k: SelectionKind, i: string): void {
    kind.value = k
    id.value = i
  }

  function clear(): void {
    kind.value = null
    id.value = null
  }

  /** 替换 EDL 后校验选区是否仍存在，消失则 clear */
  function validate(edl: Edl): void {
    if (!kind.value || !id.value) return
    if (kind.value === 'clip') {
      if (!edl.clips.some((c) => c.id === id.value)) clear()
    } else if (kind.value === 'segment') {
      const p = parseSegmentSelectionId(id.value)
      const clip = p ? edl.clips.find((c) => c.id === p.clipId) : undefined
      if (!p || !clip || p.segIndex >= clip.speedSegments.length) clear()
    } else if (kind.value === 'transition') {
      const p = parseTransitionSelectionId(id.value)
      if (!p || !edl.transitions.some((t) => t.betweenClipIds[0] === p.a && t.betweenClipIds[1] === p.b)) clear()
    } else if (kind.value === 'music') {
      if (!edl.audio.musicPath) clear()
    }
  }

  return { kind, id, select, clear, validate }
})