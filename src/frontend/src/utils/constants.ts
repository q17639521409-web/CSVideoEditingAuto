// 时间线常量（05-前端规格 §3 写死，禁止自创布局数值）
export const TRACK_HEIGHT = { video: 64, speed: 28, transition: 24, music: 56 } as const
export const RULER_HEIGHT = 28
export const TRACK_Y = {
  video: RULER_HEIGHT,
  speed: RULER_HEIGHT + TRACK_HEIGHT.video,
  transition: RULER_HEIGHT + TRACK_HEIGHT.video + TRACK_HEIGHT.speed,
  music: RULER_HEIGHT + TRACK_HEIGHT.video + TRACK_HEIGHT.speed + TRACK_HEIGHT.transition
} as const
export const TIMELINE_CONTENT_HEIGHT =
  RULER_HEIGHT + TRACK_HEIGHT.video + TRACK_HEIGHT.speed + TRACK_HEIGHT.transition + TRACK_HEIGHT.music

export const DEFAULT_PX_PER_SEC = 40
export const MIN_PX_PER_SEC = 4
export const MAX_PX_PER_SEC = 400
export const SNAP_PX = 8
export const CLIP_RADIUS = 4
export const MIN_CLIP_MS = 200
export const DEFAULT_TRANSITION_MS = 400
export const MIN_TRANSITION_MS = 100
export const MAX_TRANSITION_MS = 2000
export const TIMELINE_PAD_LEFT = 0

export const COLORS = {
  clipReady: '#3b82f6',
  clipPending: '#93c5fd',
  clipFailed: '#ef4444',
  clipSelected: '#f59e0b',
  slowSegment: '#8b5cf6',
  kill: '#ef4444',
  transition: '#f59e0b',
  rulerBg: '#1e293b',
  trackBg: '#0f172a',
  trackAlt: '#111c33',
  playhead: '#f97316',
  text: '#e2e8f0',
  gridLine: '#334155'
} as const

export const RATE_OPTIONS = [0.1, 0.2, 0.25, 0.5, 1, 2, 4] as const

export const TRANSITION_TYPE_OPTIONS: { value: string; label: string }[] = [
  { value: 'fade', label: '淡化 fade' },
  { value: 'wipeleft', label: '左擦除 wipeleft' },
  { value: 'slideup', label: '上滑 slideup' },
  { value: 'circleopen', label: '圆形展开 circleopen' },
  { value: 'pixelize', label: '像素化 pixelize' },
  { value: 'fadewhite', label: '闪白 fadewhite' }
]