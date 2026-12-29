// 播放头（05 §3）：竖线贯穿全部轨道 + 顶部手柄
import Konva from 'konva'
import { COLORS, RULER_HEIGHT } from '../../../utils/constants'

export function createPlayhead(height: number): Konva.Group {
  const group = new Konva.Group({ x: 0, y: 0, listening: false, name: 'playhead' })
  group.add(new Konva.Line({
    points: [0, 0, 0, height], stroke: COLORS.playhead, strokeWidth: 2, listening: false
  }))
  group.add(new Konva.Line({
    points: [-7, 0, 7, 0, 0, 12], fill: COLORS.playhead, closed: true, listening: false
  }))
  group.add(new Konva.Rect({
    x: -7, y: 0, width: 14, height: RULER_HEIGHT, fill: 'rgba(249,115,22,0.18)', listening: false
  }))
  return group
}

export function updatePlayheadX(group: Konva.Group, x: number): void {
  group.x(x)
}