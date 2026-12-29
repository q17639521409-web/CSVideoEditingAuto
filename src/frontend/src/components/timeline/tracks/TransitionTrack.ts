// 转场轨（05 §3/§5）：两片段衔接处菱形（宽度=durationMs 像素，最小 12px）；无转场显示 "+" 点击建 fade 400ms
import Konva from 'konva'
import { COLORS, TRACK_HEIGHT, TRACK_Y } from '../../../utils/constants'
import { orderedClips } from '../../../utils/timelineMath'
import { transitionSelectionId } from '../../../stores/selection'
import { msToX, type TrackRenderContext } from './context'

export interface TransitionTrackHandlers {
  onSelectTransition: (aId: string, bId: string) => void
  onAddTransition: (aId: string, bId: string) => void
  onClearSelection: () => void
}

export function renderTransitionTrack(layer: Konva.Group, ctx: TrackRenderContext, h: TransitionTrackHandlers): void {
  const { edl, layout, pxPerSec } = ctx
  const ordered = orderedClips(edl)
  const top = TRACK_Y.transition
  const height = TRACK_HEIGHT.transition
  const cy = top + height / 2

  const bg = new Konva.Rect({
    x: 0, y: top, width: Math.max(layer.getStage()?.width() ?? 0, 1), height,
    fill: COLORS.trackBg, name: 'track-bg'
  })
  bg.on('mousedown', () => h.onClearSelection())
  layer.add(bg)

  for (let k = 0; k < ordered.length - 1; k++) {
    const a = ordered[k]
    const b = ordered[k + 1]
    // 衔接点：前片段在时间线上的结束位置
    const boundaryMs = layout.start[k] + layout.clipOutDurs[k]
    const x = msToX(boundaryMs, pxPerSec)
    const tr = edl.transitions.find((t) => t.betweenClipIds[0] === a.id && t.betweenClipIds[1] === b.id)

    if (tr) {
      const selId = transitionSelectionId(a.id, b.id)
      const selected = ctx.selectionKind === 'transition' && ctx.selectionId === selId
      const w = Math.max(12, msToX(tr.durationMs, pxPerSec))
      const halfW = w / 2
      const halfH = height / 2 - 2
      const diamond = new Konva.Line({
        points: [x, cy - halfH, x + halfW, cy, x, cy + halfH, x - halfW, cy],
        closed: true,
        fill: COLORS.transition,
        stroke: selected ? '#ffffff' : '#92400e',
        strokeWidth: selected ? 2 : 1,
        name: 'transition-diamond'
      })
      diamond.on('mousedown', (e) => {
        e.cancelBubble = true
        h.onSelectTransition(a.id, b.id)
      })
      layer.add(diamond)
    } else {
      const circle = new Konva.Circle({
        x, y: cy, radius: 8,
        fill: '#1e293b', stroke: '#64748b', strokeWidth: 1,
        name: 'transition-add'
      })
      circle.on('mousedown', (e) => {
        e.cancelBubble = true
        h.onAddTransition(a.id, b.id)
      })
      layer.add(circle)
      layer.add(new Konva.Text({
        x: x - 8, y: cy - 7, width: 16, height: 14, text: '+', fontSize: 13,
        fill: '#cbd5e1', align: 'center', listening: false
      }))
    }
  }
}