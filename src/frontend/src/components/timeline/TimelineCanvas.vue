<template>
  <div ref="rootRef" class="timeline" @wheel="onWheel" @dragover.prevent @drop="onDrop">
    <div ref="scrollRef" class="scroll">
      <div class="content" :style="{ width: contentWidth + 'px', height: TIMELINE_CONTENT_HEIGHT + 'px' }">
        <div ref="stageHostRef" class="stage-host"></div>
        <!-- 音乐轨 DOM 叠加层（wavesurfer 波形） -->
        <div
          class="music-layer"
          :style="{ top: TRACK_Y.music + 'px', height: TRACK_HEIGHT.music + 'px', width: contentWidth + 'px' }"
        >
          <template v-if="musicPath">
            <div
              class="music-block"
              :class="{ selected: selection.kind === 'music' }"
              :style="musicBlockStyle"
              title="点击选中音乐；左右拖动改变音乐起点 offset"
              @pointerdown="onMusicPointerDown"
            >
              <div ref="waveRef" class="wave-host"></div>
              <div class="music-label">{{ musicPath }}</div>
            </div>
          </template>
          <div v-else class="music-empty">未导入音乐（在左侧素材池点"导入音乐"）</div>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, toRaw, watch } from 'vue'
import Konva from 'konva'
import WaveSurfer from 'wavesurfer.js'
import { api } from '../../api/client'
import type { Edl } from '../../types/edl'
import { useJobsStore } from '../../stores/jobs'
import { usePlaybackStore } from '../../stores/playback'
import { useProjectStore } from '../../stores/project'
import { segmentSelectionId, transitionSelectionId, useSelectionStore } from '../../stores/selection'
import { useHistoryStore } from '../../stores/history'
import { addTransition, appendClipFromSource, reorderClip, trimClip, updateAudio } from '../../utils/clipOps'
import {
  COLORS, DEFAULT_PX_PER_SEC, MAX_PX_PER_SEC, MIN_PX_PER_SEC, RULER_HEIGHT, TIMELINE_CONTENT_HEIGHT,
  TRACK_HEIGHT, TRACK_Y
} from '../../utils/constants'
import { layout as computeTimelineLayout } from '../../utils/timelineMath'
import { msToX, xToMs, type TrackRenderContext } from './tracks/context'
import { createPlayhead, updatePlayheadX } from './tracks/Playhead'
import { renderSpeedTrack } from './tracks/SpeedTrack'
import { renderTransitionTrack } from './tracks/TransitionTrack'
import { renderVideoTrack, type VideoTrackHandlers } from './tracks/VideoTrack'

const project = useProjectStore()
const selection = useSelectionStore()
const playback = usePlaybackStore()
const jobs = useJobsStore()
const history = useHistoryStore()

const rootRef = ref<HTMLDivElement | null>(null)
const scrollRef = ref<HTMLDivElement | null>(null)
const stageHostRef = ref<HTMLDivElement | null>(null)
const waveRef = ref<HTMLDivElement | null>(null)

const pxPerSec = ref(DEFAULT_PX_PER_SEC)
const viewportWidth = ref(800)

let stage: Konva.Stage | null = null
let contentLayer: Konva.Layer | null = null
let playheadLayer: Konva.Layer | null = null
let playheadGroup: Konva.Group | null = null
let resizeObserver: ResizeObserver | null = null
let scrubbing = false

const layoutInfo = computed(() => (project.edl ? computeTimelineLayout(project.edl) : null))

const contentWidth = computed(() => {
  const total = layoutInfo.value?.total ?? 0
  return Math.max(viewportWidth.value, Math.ceil(msToX(total + 2000, pxPerSec.value)) + 40)
})

// ---------------- 音乐轨 ----------------

let ws: WaveSurfer | null = null
const musicDurationSec = ref(0)
const musicDragOffsetMs = ref<number | null>(null)
const musicPath = computed(() => project.edl?.audio.musicPath ?? null)
const musicOffsetShown = computed(() => musicDragOffsetMs.value ?? project.edl?.audio.musicOffsetMs ?? 0)

const musicBlockStyle = computed(() => {
  const widthSec = musicDurationSec.value > 0 ? musicDurationSec.value : 30
  return {
    left: msToX(musicOffsetShown.value, pxPerSec.value) + 'px',
    width: Math.max(20, widthSec * pxPerSec.value) + 'px'
  }
})

async function rebuildWave(): Promise<void> {
  ws?.destroy()
  ws = null
  musicDurationSec.value = 0
  if (!musicPath.value || !waveRef.value || !project.projectId) return
  try {
    const instance = WaveSurfer.create({
      container: waveRef.value,
      url: api.mediaUrl(project.projectId, musicPath.value),
      height: 40,
      waveColor: '#38bdf8',
      progressColor: '#0284c7',
      cursorWidth: 0,
      interact: false,
      normalize: true,
      barWidth: 2,
      barGap: 1,
      barRadius: 1
    })
    ws = instance
    instance.on('ready', () => {
      musicDurationSec.value = instance.getDuration()
    })
    instance.on('error', () => {
      // 波形加载失败（如音乐文件缺失）不阻断编辑
    })
  } catch {
    ws = null
  }
}

let musicDragBefore: Edl | null = null
let musicDragStartX = 0
let musicDragStartOffset = 0

function onMusicPointerDown(e: PointerEvent): void {
  selection.select('music', 'audio')
  if (!project.edl) return
  e.preventDefault()
  musicDragBefore = structuredClone(toRaw(project.edl))
  musicDragStartX = e.clientX
  musicDragStartOffset = project.edl.audio.musicOffsetMs
  musicDragOffsetMs.value = musicDragStartOffset
  window.addEventListener('pointermove', onMusicPointerMove)
  window.addEventListener('pointerup', onMusicPointerUp)
}

function onMusicPointerMove(e: PointerEvent): void {
  if (musicDragOffsetMs.value === null) return
  const dx = e.clientX - musicDragStartX
  musicDragOffsetMs.value = Math.max(0, Math.round(musicDragStartOffset + xToMs(dx, pxPerSec.value)))
}

function onMusicPointerUp(): void {
  window.removeEventListener('pointermove', onMusicPointerMove)
  window.removeEventListener('pointerup', onMusicPointerUp)
  const finalOffset = musicDragOffsetMs.value
  musicDragOffsetMs.value = null
  const before = musicDragBefore
  musicDragBefore = null
  if (finalOffset === null || !project.edl || !before) return
  if (finalOffset !== musicDragStartOffset) {
    history.push(before as Edl)
    const next = updateAudio(structuredClone(toRaw(project.edl)), { musicOffsetMs: finalOffset })
    project.applyWithoutHistory(next)
  }
}

// ---------------- Konva 绘制 ----------------

const videoHandlers: VideoTrackHandlers = {
  onSelectClip: (id) => selection.select('clip', id),
  onClearSelection: () => selection.clear(),
  onReorder: (clipId, newIndex) => project.mutate((d) => reorderClip(d, clipId, newIndex)),
  onTrim: (clipId, s, e) => project.mutate((d) => trimClip(d, clipId, s, e))
}

const speedHandlers = {
  onSelectSegment: (clipId: string, segIndex: number) => selection.select('segment', segmentSelectionId(clipId, segIndex)),
  onClearSelection: () => selection.clear()
}

const transitionHandlers = {
  onSelectTransition: (a: string, b: string) => selection.select('transition', transitionSelectionId(a, b)),
  onAddTransition: (a: string, b: string) => {
    project.mutate((d) => addTransition(d, a, b))
    selection.select('transition', transitionSelectionId(a, b))
  },
  onClearSelection: () => selection.clear()
}

function drawRuler(layer: Konva.Group, totalMs: number, w: number, pps: number): void {
  layer.add(new Konva.Rect({ x: 0, y: 0, width: w, height: RULER_HEIGHT, fill: COLORS.rulerBg, name: 'ruler-bg' }))
  const steps = [0.5, 1, 2, 5, 10, 30, 60, 120, 300]
  const step = steps.find((s) => s * pps >= 60) ?? 600
  const maxSec = Math.ceil(Math.max(totalMs / 1000, xToMs(w, pps) / 1000) / step) * step
  for (let s = 0; s <= maxSec; s += step) {
    const x = msToX(s * 1000, pps)
    layer.add(new Konva.Line({ points: [x, RULER_HEIGHT - 8, x, RULER_HEIGHT], stroke: COLORS.gridLine, strokeWidth: 1, listening: false }))
    const mm = Math.floor(s / 60)
    const ss = s % 60
    const label = mm > 0 ? `${mm}:${String(Math.round(ss)).padStart(2, '0')}` : `${Number(s.toFixed(1))}s`
    layer.add(new Konva.Text({ x: x + 3, y: 4, text: label, fontSize: 10, fill: '#94a3b8', listening: false }))
  }
  layer.add(new Konva.Line({ points: [0, RULER_HEIGHT, w, RULER_HEIGHT], stroke: COLORS.gridLine, strokeWidth: 1, listening: false }))
}

function drawContent(): void {
  const layer = contentLayer
  const edl = project.edl
  if (!layer || !edl) return
  const l = computeTimelineLayout(edl)
  layer.destroyChildren()
  const w = contentWidth.value
  const pps = pxPerSec.value
  const ctx: TrackRenderContext = {
    edl,
    layout: l,
    pxPerSec: pps,
    selectionKind: selection.kind,
    selectionId: selection.id,
    playheadMs: playback.timelineMs
  }
  drawRuler(layer, l.total, w, pps)
  const musicBg = new Konva.Rect({ x: 0, y: TRACK_Y.music, width: w, height: TRACK_HEIGHT.music, fill: COLORS.trackBg, name: 'track-bg' })
  musicBg.on('mousedown', () => selection.clear())
  layer.add(musicBg)
  renderVideoTrack(layer, ctx, videoHandlers)
  renderSpeedTrack(layer, ctx, speedHandlers)
  renderTransitionTrack(layer, ctx, transitionHandlers)
  layer.draw()
}

function updatePlayhead(ms: number): void {
  if (!playheadGroup || !playheadLayer) return
  updatePlayheadX(playheadGroup, msToX(ms, pxPerSec.value))
  playheadLayer.batchDraw()
}

function syncStageSize(): void {
  if (!stage) return
  stage.size({ width: contentWidth.value, height: TIMELINE_CONTENT_HEIGHT })
  stage.draw()
}

function seekAtX(x: number): void {
  const l = layoutInfo.value
  if (!l) return
  const ms = Math.max(0, Math.min(l.total, xToMs(x, pxPerSec.value)))
  playback.seek(ms)
}

function zoomAt(factor: number, anchorClientX?: number): void {
  const el = scrollRef.value
  if (!el) return
  const old = pxPerSec.value
  const next = Math.max(MIN_PX_PER_SEC, Math.min(MAX_PX_PER_SEC, old * factor))
  if (Math.abs(next - old) < 1e-9) return
  const rect = el.getBoundingClientRect()
  const offsetX = anchorClientX !== undefined ? anchorClientX - rect.left : el.clientWidth / 2
  const msAt = xToMs(el.scrollLeft + offsetX, old)
  pxPerSec.value = next
  void nextTick(() => {
    el.scrollLeft = Math.max(0, msToX(msAt, next) - offsetX)
  })
}

function onWheel(e: WheelEvent): void {
  if (!e.ctrlKey) return
  e.preventDefault()
  zoomAt(e.deltaY < 0 ? 1.15 : 1 / 1.15, e.clientX)
}

function onZoomEvent(e: Event): void {
  const dir = (e as CustomEvent<{ direction: number }>).detail?.direction ?? 0
  if (dir > 0) zoomAt(1.25)
  else if (dir < 0) zoomAt(0.8)
}

function onDrop(e: DragEvent): void {
  const sourceId = e.dataTransfer?.getData('application/x-source-id')
  if (!sourceId || !project.edl) return
  const src = project.edl.sources.find((s) => s.id === sourceId)
  if (!src) return
  project.mutate((d) => appendClipFromSource(d, src))
}

function onWindowPointerUp(): void {
  scrubbing = false
}

onMounted(() => {
  const host = stageHostRef.value
  if (!host) return
  viewportWidth.value = scrollRef.value?.clientWidth ?? 800
  stage = new Konva.Stage({ container: host, width: contentWidth.value, height: TIMELINE_CONTENT_HEIGHT })
  contentLayer = new Konva.Layer()
  playheadLayer = new Konva.Layer({ listening: false })
  stage.add(contentLayer)
  stage.add(playheadLayer)
  playheadGroup = createPlayhead(TIMELINE_CONTENT_HEIGHT)
  playheadLayer.add(playheadGroup)

  stage.on('mousedown touchstart', () => {
    const pos = stage?.getPointerPosition()
    if (!pos) return
    if (pos.y <= RULER_HEIGHT) {
      scrubbing = true
      seekAtX(pos.x)
    }
  })
  stage.on('mousemove touchmove', () => {
    if (!scrubbing) return
    const pos = stage?.getPointerPosition()
    if (pos) seekAtX(pos.x)
  })
  stage.on('mouseup touchend', () => {
    scrubbing = false
  })
  window.addEventListener('pointerup', onWindowPointerUp)
  window.addEventListener('timeline-zoom', onZoomEvent)

  resizeObserver = new ResizeObserver(() => {
    const w = scrollRef.value?.clientWidth ?? 800
    if (w !== viewportWidth.value) viewportWidth.value = w
  })
  resizeObserver.observe(rootRef.value!)

  drawContent()
  updatePlayhead(playback.timelineMs)
})

onUnmounted(() => {
  window.removeEventListener('pointerup', onWindowPointerUp)
  window.removeEventListener('timeline-zoom', onZoomEvent)
  window.removeEventListener('pointermove', onMusicPointerMove)
  window.removeEventListener('pointerup', onMusicPointerUp)
  resizeObserver?.disconnect()
  ws?.destroy()
  ws = null
  stage?.destroy()
  stage = null
})

watch(
  [() => project.edl, () => selection.kind, () => selection.id, pxPerSec, contentWidth, viewportWidth],
  () => {
    syncStageSize()
    drawContent()
  }
)
watch(
  () => playback.timelineMs,
  (ms) => updatePlayhead(ms)
)
watch(
  () => [pxPerSec.value, project.edl] as const,
  () => updatePlayhead(playback.timelineMs)
)
watch(
  musicPath,
  () => {
    void nextTick(() => rebuildWave())
  },
  { immediate: true }
)
// SSE：代理完成 / 后端存了新版本 → 静默刷新（拿到 proxyPath 等）
watch(
  () => jobs.lastSourceReady,
  (p) => {
    if (p && p.projectId === project.projectId) void project.refreshFromServer()
  }
)
</script>

<style scoped>
.timeline {
  position: relative;
  height: 100%;
  width: 100%;
  overflow: hidden;
  background: #0b1220;
}
.scroll {
  height: 100%;
  width: 100%;
  overflow-x: auto;
  overflow-y: hidden;
}
.content {
  position: relative;
}
.stage-host {
  position: absolute;
  left: 0;
  top: 0;
}
.music-layer {
  position: absolute;
  left: 0;
  pointer-events: none;
}
.music-block {
  position: absolute;
  top: 3px;
  height: 50px;
  background: rgba(56, 189, 248, 0.12);
  border: 1px solid #0ea5e9;
  border-radius: 4px;
  overflow: hidden;
  pointer-events: auto;
  cursor: grab;
  user-select: none;
}
.music-block.selected {
  border-color: #f59e0b;
  box-shadow: 0 0 0 1px #f59e0b;
}
.wave-host {
  position: absolute;
  inset: 0;
  pointer-events: none;
}
.music-label {
  position: absolute;
  left: 6px;
  top: 2px;
  font-size: 10px;
  color: #bae6fd;
  pointer-events: none;
  white-space: nowrap;
}
.music-empty {
  position: absolute;
  left: 10px;
  top: 18px;
  color: #475569;
  font-size: 12px;
}
</style>