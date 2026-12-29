// 时间推导公式 TS 版（03-公式与算例；与后端 app/Edl/TimelineMath.cs 同逻辑）
import type { Edl, SpeedSegment, Clip, KillEvent } from '../types/edl'

export const EPS = 1e-6

export interface TimelineLayout {
  start: number[]
  total: number
  xfadeOffsets: number[]
  clipOutDurs: number[]
}

export interface TimelinePos {
  clipIndex: number
  clipId: string
  sourceMs: number
  rate: number
}

export function tickToMs(tick: number, tickrate: number): number {
  return (tick * 1000) / tickrate
}
export function msToTick(ms: number, tickrate: number): number {
  return (ms * tickrate) / 1000
}

export function segSourceRangeMs(seg: SpeedSegment, tickrate: number): [number, number] {
  if (seg.tickRange && seg.tickRange.length === 2) {
    return [tickToMs(seg.tickRange[0], tickrate), tickToMs(seg.tickRange[1], tickrate)]
  }
  if (seg.msRange && seg.msRange.length === 2) {
    return [seg.msRange[0], seg.msRange[1]]
  }
  return [0, 0]
}

export function segSourceDurMs(seg: SpeedSegment, tickrate: number): number {
  const [s, e] = segSourceRangeMs(seg, tickrate)
  return e - s
}

export function segOutDur(seg: SpeedSegment, tickrate = 64): number {
  if (seg.rate <= 0) return 0
  return segSourceDurMs(seg, tickrate) / seg.rate
}

export function clipOutDurRaw(clip: Clip, tickrate: number): number {
  return clip.speedSegments.reduce((acc, s) => acc + segOutDur(s, tickrate), 0)
}

export function tickrateOf(edl: Edl, clip: Clip): number {
  const src = edl.sources.find((s) => s.id === clip.sourceId)
  return src?.tickrate ?? 64
}

export function clipOutDur(edl: Edl, clip: Clip): number {
  return clipOutDurRaw(clip, tickrateOf(edl, clip))
}

export function orderedClips(edl: Edl): Clip[] {
  return [...edl.clips].sort((a, b) => a.order - b.order)
}

export function transitionDurs(edl: Edl): number[] {
  const clips = orderedClips(edl)
  const tr: number[] = []
  for (let k = 0; k < clips.length - 1; k++) {
    const a = clips[k].id
    const b = clips[k + 1].id
    const t = edl.transitions.find((x) => x.betweenClipIds[0] === a && x.betweenClipIds[1] === b)
    tr.push(t ? t.durationMs : 0)
  }
  return tr
}

export function computeLayout(clipDurs: number[], transDurs: number[]): TimelineLayout {
  const n = clipDurs.length
  if (n === 0) return { start: [], total: 0, xfadeOffsets: [], clipOutDurs: [] }
  const tr = (k: number) => (k < transDurs.length ? transDurs[k] : 0)

  const start: number[] = new Array(n).fill(0)
  for (let i = 1; i < n; i++) start[i] = start[i - 1] + clipDurs[i - 1] - tr(i - 1)

  const xfadeOffsets: number[] = []
  let acc = clipDurs[0]
  for (let k = 0; k < n - 1; k++) {
    xfadeOffsets.push(acc - tr(k))
    acc = acc + clipDurs[k + 1] - tr(k)
  }

  let total = 0
  for (let i = 0; i < n; i++) total += clipDurs[i]
  for (let k = 0; k < n - 1; k++) total -= tr(k)

  return { start, total, xfadeOffsets, clipOutDurs: [...clipDurs] }
}

export function layout(edl: Edl): TimelineLayout {
  const clips = orderedClips(edl)
  const durs = clips.map((c) => clipOutDur(edl, c))
  return computeLayout(durs, transitionDurs(edl))
}

export function sourceMsOfKill(k: KillEvent, tickrate: number): number {
  if (k.ms !== undefined && k.ms !== null) return k.ms
  if (k.tick !== undefined && k.tick !== null) return tickToMs(k.tick, tickrate)
  return 0
}

export function sourceToTimeline(edl: Edl, clipIndex: number, sourceMs: number): number {
  const clips = orderedClips(edl)
  const clip = clips[clipIndex]
  if (!clip) return 0
  const tickrate = tickrateOf(edl, clip)
  const l = layout(edl)
  let accOut = 0
  for (const seg of clip.speedSegments) {
    const [, e] = segSourceRangeMs(seg, tickrate)
    const outDur = segOutDur(seg, tickrate)
    if (sourceMs <= e + EPS) {
      accOut += (sourceMs - segSourceRangeMs(seg, tickrate)[0]) / seg.rate
      return l.start[clipIndex] + accOut
    }
    accOut += outDur
  }
  return l.start[clipIndex] + accOut
}

export function timelineToSource(edl: Edl, timelineMs: number): TimelinePos | null {
  const clips = orderedClips(edl)
  if (clips.length === 0) return null
  const l = layout(edl)
  let t = timelineMs < 0 ? 0 : timelineMs

  let idx = 0
  for (let i = 0; i < clips.length; i++) {
    if (l.start[i] <= t + EPS) idx = i
  }
  const clip = clips[idx]
  const tickrate = tickrateOf(edl, clip)
  const clipDur = l.clipOutDurs[idx]
  const local = Math.min(Math.max(t - l.start[idx], 0), clipDur)

  let accOut = 0
  for (let j = 0; j < clip.speedSegments.length; j++) {
    const seg = clip.speedSegments[j]
    const [s, e] = segSourceRangeMs(seg, tickrate)
    const outDur = segOutDur(seg, tickrate)
    if (local <= accOut + outDur + EPS || j === clip.speedSegments.length - 1) {
      let src = s + (local - accOut) * seg.rate
      src = Math.min(Math.max(src, s), e)
      return { clipIndex: idx, clipId: clip.id, sourceMs: src, rate: seg.rate }
    }
    accOut += outDur
  }
  return { clipIndex: idx, clipId: clip.id, sourceMs: 0, rate: 1 }
}

export function atempoChain(rate: number): string[] {
  const list: string[] = []
  if (Math.abs(rate - 1) < EPS) return list
  let r = rate
  while (r < 0.5 - 1e-12) {
    list.push('atempo=0.5')
    r /= 0.5
  }
  while (r > 2.0 + 1e-12) {
    list.push('atempo=2')
    r /= 2
  }
  if (Math.abs(r - 1) > 1e-9) list.push('atempo=' + Number(r.toFixed(4)))
  return list
}