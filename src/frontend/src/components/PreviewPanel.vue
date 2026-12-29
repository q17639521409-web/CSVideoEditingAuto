<template>
  <section class="preview">
    <div class="video-wrap">
      <video
        v-show="!overlayText"
        ref="videoRef"
        class="video"
        muted
        playsinline
        @ended="onEnded"
        @error="onVideoError"
      ></video>
      <div v-if="overlayText" class="placeholder">{{ overlayText }}</div>
    </div>
    <div class="controls">
      <button class="primary" @click="playback.toggle()">{{ playback.playing ? '暂停' : '播放' }}</button>
      <span class="time">{{ fmt(playback.timelineMs) }} / {{ fmt(totalMs) }}</span>
      <button :disabled="!canMarkKill" title="在当前播放头处给所在片段添加击杀标记" @click="markKill">标记击杀</button>
      <span class="hint">转场仅导出可见（预览为硬切）；变速为浏览器实时变速</span>
    </div>
  </section>
</template>

<script setup lang="ts">
import { computed, onUnmounted, ref, watch } from 'vue'
import { api } from '../api/client'
import { usePlaybackStore } from '../stores/playback'
import { useProjectStore } from '../stores/project'
import { addKillEventAtSource } from '../utils/clipOps'
import {
  EPS, layout, orderedClips, segOutDur, segSourceRangeMs, tickrateOf, timelineToSource
} from '../utils/timelineMath'

const project = useProjectStore()
const playback = usePlaybackStore()
const videoRef = ref<HTMLVideoElement | null>(null)

let loadedClipId: string | null = null
let loadedUrl = ''
let rafId = 0

const layoutInfo = computed(() => (project.edl ? layout(project.edl) : null))
const totalMs = computed(() => layoutInfo.value?.total ?? 0)
const ordered = computed(() => (project.edl ? orderedClips(project.edl) : []))
const pos = computed(() => (project.edl ? timelineToSource(project.edl, playback.timelineMs) : null))
const currentClip = computed(() => {
  const p = pos.value
  if (!p) return null
  return ordered.value[p.clipIndex] ?? null
})
const currentSource = computed(() => {
  const c = currentClip.value
  if (!c || !project.edl) return null
  return project.edl.sources.find((s) => s.id === c.sourceId) ?? null
})
const proxyRel = computed(() => currentSource.value?.proxyPath ?? null)

const overlayText = computed(() => {
  if (!project.edl) return '加载中…'
  if (ordered.value.length === 0) return '时间线为空：请从左侧拖入视频素材'
  if (!currentClip.value) return '时间线为空：请从左侧拖入视频素材'
  if (!proxyRel.value) return '代理生成中…（完成后可预览）'
  return ''
})

const canMarkKill = computed(() => {
  const p = pos.value
  const c = currentClip.value
  if (!p || !c) return false
  return p.sourceMs >= (c.msStart ?? 0) - EPS && p.sourceMs <= (c.msEnd ?? 0) + EPS
})

function fmt(ms: number): string {
  const t = Math.max(0, ms)
  const m = Math.floor(t / 60000)
  const s = Math.floor((t % 60000) / 1000)
  const cs = Math.floor((t % 1000) / 10)
  return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}.${String(cs).padStart(2, '0')}`
}

/** 将 video 同步到当前播放头位置（F8 反向映射） */
function syncVideo(autoplay: boolean): void {
  const v = videoRef.value
  if (!v) return
  const p = pos.value
  const clip = currentClip.value
  const rel = proxyRel.value
  if (!p || !clip || !rel || !project.projectId) {
    if (loadedClipId !== null) {
      loadedClipId = null
      loadedUrl = ''
      v.removeAttribute('src')
      v.load()
    }
    playback.setActiveClip(null)
    return
  }
  const url = api.mediaUrl(project.projectId, rel)
  playback.setActiveClip(clip.id)
  if (loadedClipId !== clip.id || loadedUrl !== url) {
    loadedClipId = clip.id
    loadedUrl = url
    const targetSec = p.sourceMs / 1000
    const rate = p.rate
    const onMeta = () => {
      const dur = Number.isFinite(v.duration) && v.duration > 0 ? v.duration : targetSec
      v.currentTime = Math.min(Math.max(0, targetSec), Math.max(0, dur - 0.001))
      v.playbackRate = rate
      if (autoplay && playback.playing) void v.play().catch(() => undefined)
    }
    v.addEventListener('loadedmetadata', onMeta, { once: true })
    v.src = url
    v.load()
  } else {
    v.currentTime = p.sourceMs / 1000
    v.playbackRate = p.rate
    if (autoplay && playback.playing) void v.play().catch(() => undefined)
  }
}

/** 播放循环：video.currentTime → 时间线位置（F8 正向） */
function loop(): void {
  if (!playback.playing) return
  const v = videoRef.value
  const e = project.edl
  if (!v || !e) {
    playback.pause()
    return
  }
  const l = layout(e)
  const clips = orderedClips(e)
  const p = timelineToSource(e, playback.timelineMs)
  if (!p) {
    playback.pause()
    return
  }
  const clip = clips[p.clipIndex]
  const rel = e.sources.find((s) => s.id === clip.sourceId)?.proxyPath
  if (!rel) {
    // 代理未就绪：跳过该段
    const clipEnd = l.start[p.clipIndex] + l.clipOutDurs[p.clipIndex]
    if (p.clipIndex + 1 < clips.length) {
      playback.setTimeline(l.start[p.clipIndex + 1])
    } else {
      void clipEnd
      playback.setTimeline(l.total)
      playback.pause()
      return
    }
  } else if (loadedClipId !== clip.id) {
    syncVideo(true)
  } else {
    const tickrate = tickrateOf(e, clip)
    const srcMs = v.currentTime * 1000
    let acc = 0
    let local = 0
    let found = false
    for (const seg of clip.speedSegments) {
      const [s, en] = segSourceRangeMs(seg, tickrate)
      const outDur = segOutDur(seg, tickrate)
      if (srcMs <= en + EPS) {
        local = acc + Math.max(0, (srcMs - s) / seg.rate)
        found = true
        break
      }
      acc += outDur
    }
    if (!found) local = acc
    const clipDur = l.clipOutDurs[p.clipIndex]
    if (local >= clipDur - 8 || v.ended) {
      advanceClip(p.clipIndex)
      if (!playback.playing) return
    } else {
      playback.setTimeline(Math.min(l.total, l.start[p.clipIndex] + local))
    }
  }
  rafId = requestAnimationFrame(loop)
}

function advanceClip(clipIndex: number): void {
  const l = layoutInfo.value
  const clips = ordered.value
  if (!l) return
  if (clipIndex + 1 < clips.length) {
    playback.setTimeline(Math.min(l.total, l.start[clipIndex + 1]))
  } else {
    playback.setTimeline(l.total)
    playback.pause()
  }
}

function onEnded(): void {
  if (!playback.playing) return
  const p = pos.value
  if (!p) {
    playback.pause()
    return
  }
  advanceClip(p.clipIndex)
}

function onVideoError(): void {
  // 代理文件可能被移动/删除：忽略错误，由 overlayText 提示
}

function markKill(): void {
  const p = pos.value
  const clip = currentClip.value
  if (!p || !clip) return
  const clipId = clip.id
  const sourceMs = p.sourceMs
  project.mutate((d) => addKillEventAtSource(d, clipId, sourceMs))
}

watch(
  () => playback.playing,
  (playing) => {
    if (playing) {
      const l = layoutInfo.value
      if (l && playback.timelineMs >= l.total - 1) playback.seek(0)
      syncVideo(true)
      cancelAnimationFrame(rafId)
      rafId = requestAnimationFrame(loop)
    } else {
      cancelAnimationFrame(rafId)
      videoRef.value?.pause()
    }
  }
)

watch(
  () => playback.seekToken,
  () => {
    syncVideo(playback.playing)
  }
)

// EDL 变化（编辑/撤销/刷新）后，非播放态重新对齐预览画面
watch(
  () => project.edl,
  () => {
    if (!playback.playing) syncVideo(false)
  }
)

// 代理就绪（source.ready 触发刷新后）重新同步
watch(proxyRel, () => {
  if (!playback.playing) syncVideo(false)
})

onUnmounted(() => {
  cancelAnimationFrame(rafId)
  videoRef.value?.pause()
})
</script>

<style scoped>
.preview {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  background: #050a14;
  overflow: hidden;
}
.video-wrap {
  flex: 1;
  min-height: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  position: relative;
  background: #000;
}
.video {
  max-width: 100%;
  max-height: 100%;
  outline: none;
}
.placeholder {
  color: #64748b;
  font-size: 14px;
}
.controls {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 12px;
  background: #0d1629;
  border-top: 1px solid #1e293b;
}
.time {
  font-variant-numeric: tabular-nums;
  color: #cbd5e1;
  min-width: 170px;
}
.hint {
  color: #64748b;
  font-size: 11px;
  margin-left: auto;
}
</style>