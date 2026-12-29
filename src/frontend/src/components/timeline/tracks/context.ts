// 轨道渲染共享上下文与坐标换算
import type { Edl } from '../../../types/edl'
import type { TimelineLayout } from '../../../utils/timelineMath'
import type { SelectionKind } from '../../../stores/selection'

export interface TrackRenderContext {
  edl: Edl
  layout: TimelineLayout
  pxPerSec: number
  selectionKind: SelectionKind | null
  selectionId: string | null
  playheadMs: number
}

export function msToX(ms: number, pxPerSec: number): number {
  return (ms * pxPerSec) / 1000
}

export function xToMs(x: number, pxPerSec: number): number {
  return (x * 1000) / pxPerSec
}

/** 吸附：候选毫秒值中与 valueMs 像素距离 ≤ SNAP_PX 的最近者 */
export function snapMs(valueMs: number, pxPerSec: number, candidates: number[], snapPx: number): number {
  let best = valueMs
  let bestDist = snapPx
  for (const c of candidates) {
    const d = Math.abs(msToX(c - valueMs, pxPerSec))
    if (d <= bestDist) {
      bestDist = d
      best = c
    }
  }
  return best
}