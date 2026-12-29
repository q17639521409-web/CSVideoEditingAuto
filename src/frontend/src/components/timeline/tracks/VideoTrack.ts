// 视频轨（05 §3 常量 / §5 交互）：片段块、选中、拖拽换序、左右边缘裁剪
import Konva from 'konva'
import { CLIP_RADIUS, COLORS, MIN_CLIP_MS, SNAP_PX, TRACK_HEIGHT, TRACK_Y } from '../../../utils/constants'
import { orderedClips, timelineToSource } from '../../../utils/timelineMath'
import type { Clip, Edl } from '../../../types/edl'
import { msToX, snapMs, xToMs, type TrackRenderContext } from './context'

export interface VideoTrackHandlers {
  onSelectClip: (clipId: string) => void
  onReorder: (clipId: string, newIndex: number) => void
  onTrim: (clipId: string, msStart: number, msEnd: number) => void
  onClearSelection: () => void
}

function baseName(p: string): string {
  const parts = p.split(/[\\/]/)
  return parts[parts.length - 1] || p
}

/** 吸附候选：同源其它片段边界 + 本片段内播放头对应的源 ms */
function snapCandidates(edl: Edl, ordered: Clip[], clip: Clip, clipStartMs: number, clipDurMs: number, playheadMs: number): number[] {
  const out: number[] = []
  for (const c of ordered) {
    if (c.id === clip.id || c.sourceId !== clip.sourceId) continue
    if (c.msStart !== undefined) out.push(c.msStart)
    if (c.msEnd !== undefined) out.push(c.msEnd)
  }
  if (playheadMs >= clipStartMs - 1 && playheadMs <= clipStartMs + clipDurMs + 1) {
    const pos = timelineToSource(edl, playheadMs)
    if (pos && pos.clipId === clip.id) out.push(pos.sourceMs)
  }
  return out
}

export function renderVideoTrack(layer: Konva.Group, ctx: TrackRenderContext, h: VideoTrackHandlers): void {
  const { edl, layout, pxPerSec } = ctx
  const ordered = orderedClips(edl)
  const top = TRACK_Y.video
  const height = TRACK_HEIGHT.video

  const trackBg = new Konva.Rect({
    x: 0, y: top, width: Math.max(layer.getStage()?.width() ?? 0, 1), height,
    fill: COLORS.trackBg, name: 'track-bg'
  })
  trackBg.on('mousedown', () => h.onClearSelection())
  layer.add(trackBg)

  ordered.forEach((clip: Clip, i: number) => {
    const startMs = layout.start[i]
    const durMs = layout.clipOutDurs[i]
    const clipX = msToX(startMs, pxPerSec)
    const clipW = Math.max(2, msToX(durMs, pxPerSec))
    const source = edl.sources.find((s) => s.id === clip.sourceId)
    const failed = clip.media.status === 'failed'
    const pending = !failed && !source?.proxyPath
    const selected = ctx.selectionKind === 'clip' && ctx.selectionId === clip.id

    const group = new Konva.Group({ x: clipX, y: top })
    layer.add(group)

    // 斜纹底（代理生成中）
    if (pending) {
      const stripeGroup = new Konva.Group({
        clipFunc: (c) => {
          c.rect(0, 0, clipW, height)
          c.closePath()
        }
      })
      stripeGroup.add(new Konva.Rect({ x: 0, y: 0, width: clipW, height, fill: COLORS.clipPending }))
      for (let sx = -height; sx < clipW + height; sx += 12) {
        stripeGroup.add(new Konva.Line({ points: [sx, height, sx + height, 0], stroke: '#60a5fa', strokeWidth: 2 }))
      }
      group.add(stripeGroup)
    }

    // 片段主体（拖拽换序）
    const body = new Konva.Rect({
      x: 0, y: 0, width: clipW, height,
      fill: pending ? 'rgba(0,0,0,0.001)' : failed ? COLORS.clipFailed : COLORS.clipReady,
      cornerRadius: CLIP_RADIUS,
      stroke: selected ? COLORS.clipSelected : undefined,
      strokeWidth: selected ? 2 : 0,
      draggable: clipW > 16,
      name: 'clip-body'
    })
    body.dragBoundFunc((pos) => ({ x: pos.x, y: top }))
    body.on('mousedown', (e) => {
      e.cancelBubble = true
      h.onSelectClip(clip.id)
    })
    body.on('dragend', () => {
      const dx = body.x()
      body.x(0)
      if (Math.abs(dx) < 3) return
      // 中心点判定：越过相邻块中线即换位
      const myCenterMs = startMs + durMs / 2 + xToMs(dx, pxPerSec)
      let newIndex = 0
      ordered.forEach((_, k) => {
        if (k === i) return
        const cCenter = layout.start[k] + layout.clipOutDurs[k] / 2
        if (cCenter < myCenterMs) newIndex++
      })
      h.onReorder(clip.id, newIndex)
    })
    group.add(body)

    // 文本标签
    group.add(new Konva.Text({
      x: 6, y: height / 2 - 7, width: Math.max(0, clipW - 12), height: 14,
      text: source ? baseName(source.path) : clip.id,
      fontSize: 11, fill: '#ffffff', ellipsis: true, wrap: 'none', listening: false
    }))

    if (pending) {
      group.add(new Konva.Text({
        x: 6, y: 6, width: Math.max(0, clipW - 12), height: 14,
        text: '代理生成中…', fontSize: 10, fill: '#1e3a8a', listening: false, ellipsis: true, wrap: 'none'
      }))
    }

    // 左右裁剪手柄
    if (clip.msStart !== undefined && clip.msEnd !== undefined && clipW > 24) {
      const msStart = clip.msStart
      const msEnd = clip.msEnd
      const srcDur = source?.durationMs ?? msEnd
      const clipLenMs = msEnd - msStart
      const candidates = snapCandidates(edl, ordered, clip, startMs, durMs, ctx.playheadMs)

      const makeHandle = (side: 'left' | 'right') => {
        const x0 = side === 'left' ? 0 : clipW - 8
        const minDxPx = side === 'left' ? -msToX(msStart, pxPerSec) : msToX(MIN_CLIP_MS - clipLenMs, pxPerSec)
        const maxDxPx = side === 'left' ? msToX(clipLenMs - MIN_CLIP_MS, pxPerSec) : msToX(srcDur - msEnd, pxPerSec)
        const rect = new Konva.Rect({
          x: x0, y: 0, width: 8, height,
          fill: 'rgba(255,255,255,0.22)',
          cornerRadius: side === 'left' ? [CLIP_RADIUS, 0, 0, CLIP_RADIUS] : [0, CLIP_RADIUS, CLIP_RADIUS, 0],
          draggable: true,
          name: 'trim-handle'
        })
        rect.dragBoundFunc((pos) => {
          const lo = clipX + x0 + Math.min(minDxPx, maxDxPx)
          const hi = clipX + x0 + Math.max(minDxPx, maxDxPx)
          return { x: Math.max(lo, Math.min(hi, pos.x)), y: top }
        })
        rect.on('mousedown', (e) => {
          e.cancelBubble = true
          h.onSelectClip(clip.id)
        })
        rect.on('dragend', () => {
          const dx = rect.x() - x0
          rect.position({ x: x0, y: 0 })
          if (Math.abs(dx) < 2) return
          const deltaMs = xToMs(dx, pxPerSec)
          if (side === 'left') {
            let newStart = snapMs(msStart + deltaMs, pxPerSec, candidates, SNAP_PX)
            newStart = Math.max(0, Math.min(newStart, msEnd - MIN_CLIP_MS))
            newStart = Math.round(newStart)
            if (newStart !== msStart) h.onTrim(clip.id, newStart, msEnd)
          } else {
            let newEnd = snapMs(msEnd + deltaMs, pxPerSec, candidates, SNAP_PX)
            newEnd = Math.min(srcDur, Math.max(newEnd, msStart + MIN_CLIP_MS))
            newEnd = Math.round(newEnd)
            if (newEnd !== msEnd) h.onTrim(clip.id, msStart, newEnd)
          }
        })
        group.add(rect)
      }
      makeHandle('left')
      makeHandle('right')
    }
  })
}