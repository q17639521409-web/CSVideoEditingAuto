// 纯函数剪辑操作（05-前端规格 §5/§6）：输入 EDL + 操作 → 输出新 EDL，不修改入参
import type { AudioSettings, Clip, Edl, KillEvent, Source, SpeedSegment, Transition, TransitionType } from '../types/edl'
import { EPS, clipOutDur, orderedClips } from './timelineMath'
import { MIN_CLIP_MS, DEFAULT_TRANSITION_MS, MIN_TRANSITION_MS } from './constants'

export function newId(prefix: string): string {
  let hex = ''
  for (let i = 0; i < 8; i++) hex += Math.floor(Math.random() * 16).toString(16)
  return `${prefix}-${hex}`
}

export function getClip(edl: Edl, clipId: string): Clip | undefined {
  return edl.clips.find((c) => c.id === clipId)
}

export function sourceOf(edl: Edl, clip: Clip): Source | undefined {
  return edl.sources.find((s) => s.id === clip.sourceId)
}

export function sourceDurationMs(edl: Edl, clip: Clip): number | undefined {
  return sourceOf(edl, clip)?.durationMs
}

/** V5 连续性自检：速度段首尾相接覆盖 [msStart, msEnd]（mp4 源） */
export function isSegmentsContiguous(segments: SpeedSegment[], msStart: number, msEnd: number): boolean {
  if (segments.length === 0) return false
  let expect = msStart
  for (let i = 0; i < segments.length; i++) {
    const r = segments[i].msRange
    if (!r) return false
    if (Math.abs(r[0] - expect) > 1e-4 || r[1] <= r[0]) return false
    expect = r[1]
  }
  return Math.abs(expect - msEnd) <= 0.01
}

/** 清理不合法/非相邻/超长的转场（V8/V9） */
export function sanitizeTransitions(edl: Edl): Transition[] {
  const ordered = orderedClips(edl)
  const idx = new Map<string, number>()
  ordered.forEach((c, i) => idx.set(c.id, i))
  const result: Transition[] = []
  const seen = new Set<string>()
  for (const t of edl.transitions) {
    const [a, b] = t.betweenClipIds
    const ia = idx.get(a)
    const ib = idx.get(b)
    if (ia === undefined || ib === undefined || ib !== ia + 1) continue
    const key = `${a}|${b}`
    if (seen.has(key)) continue
    const limit = Math.min(clipOutDur(edl, ordered[ia]), clipOutDur(edl, ordered[ib])) / 2
    let dur = Math.min(t.durationMs, Math.floor(limit))
    if (dur <= 0) continue
    if (limit < MIN_TRANSITION_MS) continue
    if (dur < MIN_TRANSITION_MS) dur = MIN_TRANSITION_MS
    seen.add(key)
    result.push({ ...t, betweenClipIds: [a, b], durationMs: dur })
  }
  return result
}

/** 拖拽换序：把 clipId 移到 newIndex（order 重排，失效转场清理） */
export function reorderClip(edl: Edl, clipId: string, newIndex: number): Edl {
  const ordered = orderedClips(edl)
  const from = ordered.findIndex((c) => c.id === clipId)
  if (from < 0) return edl
  const to = Math.max(0, Math.min(ordered.length - 1, newIndex))
  if (to === from) return edl
  const next = [...ordered]
  const [moved] = next.splice(from, 1)
  next.splice(to, 0, moved)
  const reordered = next.map((c, i) => ({ ...c, order: i }))
  const out: Edl = { ...edl, clips: reordered }
  return { ...out, transitions: sanitizeTransitions(out) }
}

function intersectSegment(seg: SpeedSegment, start: number, end: number): SpeedSegment | null {
  const r = seg.msRange
  if (!r) return null
  const ns = Math.max(r[0], start)
  const ne = Math.min(r[1], end)
  if (ne - ns <= EPS) return null
  return { ...seg, msRange: [ns, ne] }
}

/** 裁剪片段区间（05 §6）：速度段求交集、空段删除；区间外击杀删除；转场重新清理 */
export function trimClip(edl: Edl, clipId: string, newStartMs: number, newEndMs: number): Edl {
  const clip = getClip(edl, clipId)
  if (!clip || clip.msStart === undefined || clip.msEnd === undefined) return edl
  const srcDur = sourceDurationMs(edl, clip) ?? clip.msEnd
  let start = Math.max(0, Math.round(newStartMs))
  let end = Math.round(Math.min(newEndMs, srcDur))
  if (end - start < MIN_CLIP_MS) {
    if (newStartMs !== clip.msStart) start = Math.max(0, end - MIN_CLIP_MS)
    else end = Math.min(srcDur, start + MIN_CLIP_MS)
  }
  if (end - start < MIN_CLIP_MS) return edl

  const segments = clip.speedSegments
    .map((s) => intersectSegment(s, start, end))
    .filter((s): s is SpeedSegment => s !== null)
  if (!isSegmentsContiguous(segments, start, end)) return edl

  const killEvents = clip.killEvents.filter(
    (k) => k.ms !== undefined && k.ms >= start - EPS && k.ms <= end + EPS
  )
  const newClip: Clip = { ...clip, msStart: start, msEnd: end, speedSegments: segments, killEvents }
  const out: Edl = { ...edl, clips: edl.clips.map((c) => (c.id === clipId ? newClip : c)) }
  return { ...out, transitions: sanitizeTransitions(out) }
}

/** 在源时间点把片段一分为二（05 §6）：跨界速度段拆两段；击杀按源时间归属；转场保留在原衔接对 */
export function splitClipAtSource(edl: Edl, clipId: string, sourceMs: number): Edl {
  const clip = getClip(edl, clipId)
  if (!clip || clip.msStart === undefined || clip.msEnd === undefined) return edl
  if (sourceMs <= clip.msStart + EPS || sourceMs >= clip.msEnd - EPS) return edl

  const leftSegs: SpeedSegment[] = []
  const rightSegs: SpeedSegment[] = []
  for (const seg of clip.speedSegments) {
    const r = seg.msRange
    if (!r) continue
    if (r[1] <= sourceMs + EPS) leftSegs.push({ ...seg, msRange: [r[0], r[1]] })
    else if (r[0] >= sourceMs - EPS) rightSegs.push({ ...seg, msRange: [r[0], r[1]] })
    else {
      leftSegs.push({ ...seg, msRange: [r[0], sourceMs] })
      rightSegs.push({ ...seg, msRange: [sourceMs, r[1]] })
    }
  }
  if (leftSegs.length === 0 || rightSegs.length === 0) return edl

  const leftKills: KillEvent[] = []
  const rightKills: KillEvent[] = []
  for (const k of clip.killEvents) {
    if (k.ms !== undefined && k.ms <= sourceMs + EPS) leftKills.push(k)
    else rightKills.push(k)
  }

  const rightId = newId('c')
  const leftClip: Clip = { ...clip, msEnd: sourceMs, speedSegments: leftSegs, killEvents: leftKills }
  const rightClip: Clip = {
    ...clip,
    id: rightId,
    msStart: sourceMs,
    msEnd: clip.msEnd,
    speedSegments: rightSegs,
    killEvents: rightKills,
    order: clip.order + 1
  }

  const ordered = orderedClips(edl)
  const clips = ordered.map((c) => {
    if (c.id === clip.id) return leftClip
    if (c.order > clip.order) return { ...c, order: c.order + 1 }
    return c
  })
  clips.splice(clip.order + 1, 0, rightClip)

  const transitions = edl.transitions.map((t) => {
    const [a, b] = t.betweenClipIds
    let na = a
    let nb = b
    if (a === clip.id) na = rightId // 原 [clip, next] → [right, next]
    if (b === clip.id) nb = clip.id // 原 [prev, clip] → [prev, left]
    return { ...t, betweenClipIds: [na, nb] as [string, string] }
  })

  const out: Edl = { ...edl, clips, transitions }
  return { ...out, transitions: sanitizeTransitions(out) }
}

/** 在源时间点把所在速度段一分为二（rate 不变） */
export function splitSegment(edl: Edl, clipId: string, segIndex: number, sourceMs: number): Edl {
  const clip = getClip(edl, clipId)
  if (!clip) return edl
  const seg = clip.speedSegments[segIndex]
  if (!seg || !seg.msRange) return edl
  const [a, b] = seg.msRange
  if (sourceMs <= a + EPS || sourceMs >= b - EPS) return edl
  const segments = [...clip.speedSegments]
  segments.splice(segIndex, 1, { ...seg, msRange: [a, sourceMs] }, { ...seg, msRange: [sourceMs, b] })
  return { ...edl, clips: edl.clips.map((c) => (c.id === clipId ? { ...c, speedSegments: segments } : c)) }
}

export function setSegmentRate(edl: Edl, clipId: string, segIndex: number, rate: number): Edl {
  const clip = getClip(edl, clipId)
  if (!clip || !clip.speedSegments[segIndex]) return edl
  const segments = clip.speedSegments.map((s, i) => (i === segIndex ? { ...s, rate } : s))
  const out: Edl = { ...edl, clips: edl.clips.map((c) => (c.id === clipId ? { ...c, speedSegments: segments } : c)) }
  return { ...out, transitions: sanitizeTransitions(out) }
}

/** 波纹删除：移除片段、order 前移、相关转场删除 */
export function rippleDelete(edl: Edl, clipId: string): Edl {
  if (!edl.clips.some((c) => c.id === clipId)) return edl
  const ordered = orderedClips(edl).filter((c) => c.id !== clipId).map((c, i) => ({ ...c, order: i }))
  const out: Edl = {
    ...edl,
    clips: ordered,
    transitions: edl.transitions
      .filter((t) => t.betweenClipIds[0] !== clipId && t.betweenClipIds[1] !== clipId)
      .map((t) => ({ ...t }))
  }
  return { ...out, transitions: sanitizeTransitions(out) }
}

/** 追加 mp4 源为尾部片段（全区间 rate=1，media 按 01 §4） */
export function appendClipFromSource(edl: Edl, source: Source): Edl {
  if (source.type !== 'mp4') return edl
  const dur = source.durationMs ?? 0
  if (dur <= 0) return edl
  const order = edl.clips.length
  const clip: Clip = {
    id: newId('c'),
    sourceId: source.id,
    order,
    pov: null,
    msStart: 0,
    msEnd: dur,
    speedSegments: [{ msRange: [0, dur], rate: 1 }],
    killEvents: [],
    media: {
      status: 'ready',
      mediaPath: source.path,
      proxyPath: source.proxyPath ?? null,
      audioPath: null,
      recordedEdlVersion: null
    }
  }
  return { ...edl, clips: [...edl.clips, clip] }
}

/** 在源时间点添加击杀标记（label 默认"击杀"） */
export function addKillEventAtSource(edl: Edl, clipId: string, sourceMs: number): Edl {
  const clip = getClip(edl, clipId)
  if (!clip || clip.msStart === undefined || clip.msEnd === undefined) return edl
  if (sourceMs < clip.msStart - EPS || sourceMs > clip.msEnd + EPS) return edl
  const kill: KillEvent = { id: newId('k'), ms: Math.round(sourceMs * 100) / 100, label: '击杀' }
  return {
    ...edl,
    clips: edl.clips.map((c) => (c.id === clipId ? { ...c, killEvents: [...c.killEvents, kill] } : c))
  }
}

export function removeKillEvent(edl: Edl, clipId: string, killId: string): Edl {
  return {
    ...edl,
    clips: edl.clips.map((c) =>
      c.id === clipId ? { ...c, killEvents: c.killEvents.filter((k) => k.id !== killId) } : c
    )
  }
}

export function addTransition(edl: Edl, aId: string, bId: string, type: TransitionType = 'fade', durationMs = DEFAULT_TRANSITION_MS): Edl {
  if (edl.transitions.some((t) => t.betweenClipIds[0] === aId && t.betweenClipIds[1] === bId)) return edl
  const t: Transition = { betweenClipIds: [aId, bId], type, durationMs }
  const out: Edl = { ...edl, transitions: [...edl.transitions, t] }
  return { ...out, transitions: sanitizeTransitions(out) }
}

export function updateTransition(edl: Edl, aId: string, bId: string, patch: Partial<Pick<Transition, 'type' | 'durationMs'>>): Edl {
  const transitions = edl.transitions.map((t) =>
    t.betweenClipIds[0] === aId && t.betweenClipIds[1] === bId ? { ...t, ...patch } : t
  )
  const out: Edl = { ...edl, transitions }
  return { ...out, transitions: sanitizeTransitions(out) }
}

export function removeTransition(edl: Edl, aId: string, bId: string): Edl {
  return {
    ...edl,
    transitions: edl.transitions.filter((t) => !(t.betweenClipIds[0] === aId && t.betweenClipIds[1] === bId))
  }
}

export function updateAudio(edl: Edl, patch: Partial<AudioSettings>): Edl {
  return { ...edl, audio: { ...edl.audio, ...patch } }
}

export function renameProject(edl: Edl, name: string): Edl {
  return { ...edl, meta: { ...edl.meta, name } }
}

/** 转场时长合法上限：min(前片段输出时长, 后片段输出时长)/2（V9） */
export function transitionLimitMs(edl: Edl, aId: string, bId: string): number {
  const a = getClip(edl, aId)
  const b = getClip(edl, bId)
  if (!a || !b) return 0
  return Math.min(clipOutDur(edl, a), clipOutDur(edl, b)) / 2
}