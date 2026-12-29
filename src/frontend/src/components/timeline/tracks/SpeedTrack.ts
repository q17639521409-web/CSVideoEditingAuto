// 速度轨 + 击杀标记（05 §3）：慢放段块 #8b5cf6 "{rate}x"；击杀红色倒三角 + 竖虚线贯穿视频轨
import Konva from 'konva'
import { COLORS, TRACK_HEIGHT, TRACK_Y } from '../../../utils/constants'
import { orderedClips, segOutDur, sourceMsOfKill, sourceToTimeline, tickrateOf } from '../../../utils/timelineMath'
import { segmentSelectionId } from '../../../stores/selection'
import { msToX, type TrackRenderContext } from './context'

export interface SpeedTrackHandlers {
  onSelectSegment: (clipId: string, segIndex: number) => void
  onClearSelection: () => void
}

export function renderSpeedTrack(layer: Konva.Group, ctx: TrackRenderContext, h: SpeedTrackHandlers): void {
  const { edl, layout, pxPerSec } = ctx
  const ordered = orderedClips(edl)
  const top = TRACK_Y.speed
  const height = TRACK_HEIGHT.speed

  const bg = new Konva.Rect({
    x: 0, y: top, width: Math.max(layer.getStage()?.width() ?? 0, 1), height,
    fill: COLORS.trackBg, name: 'track-bg'
  })
  bg.on('mousedown', () => h.onClearSelection())
  layer.add(bg)

  ordered.forEach((clip, i) => {
    const tickrate = tickrateOf(edl, clip)
    const clipStartMs = layout.start[i]
    let accOut = 0
    clip.speedSegments.forEach((seg, j) => {
      const outDur = segOutDur(seg, tickrate)
      const x = msToX(clipStartMs + accOut, pxPerSec)
      const w = Math.max(1, msToX(outDur, pxPerSec))
      const selected = ctx.selectionKind === 'segment' && ctx.selectionId === segmentSelectionId(clip.id, j)
      const isSpecial = Math.abs(seg.rate - 1) > 1e-6
      const rect = new Konva.Rect({
        x, y: top + 2, width: w, height: height - 4,
        fill: isSpecial ? COLORS.slowSegment : '#334155',
        stroke: selected ? COLORS.clipSelected : '#1e293b',
        strokeWidth: selected ? 2 : 1,
        cornerRadius: 3,
        name: 'segment-block'
      })
      rect.on('mousedown', (e) => {
        e.cancelBubble = true
        h.onSelectSegment(clip.id, j)
      })
      layer.add(rect)
      if (w > 22) {
        layer.add(new Konva.Text({
          x, y: top + 6, width: w, height: 14,
          text: `${Number(seg.rate.toFixed(4))}x`, fontSize: 11, fill: '#ffffff',
          align: 'center', listening: false, wrap: 'none', ellipsis: true
        }))
      }
      accOut += outDur
    })

    // 击杀标记：红色倒三角（速度轨上边缘）+ 竖虚线贯穿视频轨
    for (const k of clip.killEvents) {
      const srcMs = sourceMsOfKill(k, tickrate)
      const tlMs = sourceToTimeline(edl, i, srcMs)
      const x = msToX(tlMs, pxPerSec)
      const yVideoBottom = TRACK_Y.video + TRACK_HEIGHT.video
      const line = new Konva.Line({
        points: [x, TRACK_Y.video, x, yVideoBottom],
        stroke: COLORS.kill, strokeWidth: 1.5, dash: [4, 4], listening: false
      })
      layer.add(line)
      const tri = new Konva.Line({
        points: [x - 5, yVideoBottom - 10, x + 5, yVideoBottom - 10, x, yVideoBottom],
        fill: COLORS.kill, closed: true, listening: false
      })
      layer.add(tri)
    }
  })
}