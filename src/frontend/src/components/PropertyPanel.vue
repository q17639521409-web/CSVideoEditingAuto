<template>
  <aside class="prop-panel">
    <div class="panel-title">属性面板</div>

    <!-- ============ 片段 ============ -->
    <div v-if="selection.kind === 'clip' && clipSel" class="body">
      <div class="section-title">片段</div>
      <div class="row"><span>片段</span><b>{{ clipSel.clip.id }}</b></div>
      <div class="row"><span>来源</span><span class="ellipsis" :title="clipSel.source?.path">{{ clipSel.source?.path ?? '-' }}</span></div>
      <div class="row"><span>顺序</span><span>第 {{ clipSel.clip.order + 1 }} 个</span></div>
      <div class="row"><span>输出时长</span><span>{{ clipSel.outDur.toFixed(1) }} ms</span></div>
      <label class="field">
        入点 msStart
        <input type="number" step="10" :value="clipSel.clip.msStart" @change="onTrimInput('start', $event)" />
      </label>
      <label class="field">
        出点 msEnd
        <input type="number" step="10" :value="clipSel.clip.msEnd" @change="onTrimInput('end', $event)" />
      </label>
      <div class="row"><span>速度段数</span><span>{{ clipSel.clip.speedSegments.length }}</span></div>
      <button @click="splitSegmentAtPlayhead(clipSel.clip.id)">在播放头分割速度段</button>
      <button class="danger" @click="deleteClip(clipSel.clip.id)">波纹删除片段（Del）</button>

      <div class="section-title">击杀标记（{{ clipSel.clip.killEvents.length }}）</div>
      <div v-for="k in clipSel.clip.killEvents" :key="k.id" class="kill-row">
        <span>{{ k.label || '击杀' }} @ {{ k.ms }} ms</span>
        <button @click="removeKill(clipSel.clip.id, k.id)">删</button>
      </div>
      <div v-if="clipSel.clip.killEvents.length === 0" class="muted">暂无，点预览区"标记击杀"</div>
    </div>

    <!-- ============ 速度段 ============ -->
    <div v-else-if="selection.kind === 'segment' && segSel" class="body">
      <div class="section-title">速度段</div>
      <div class="row"><span>所属片段</span><b>{{ segSel.clipId }}</b></div>
      <div class="row"><span>源区间</span><span>{{ segSel.range[0] }} ~ {{ segSel.range[1] }} ms</span></div>
      <div class="row"><span>输出时长</span><span>{{ segSel.outDur.toFixed(1) }} ms</span></div>
      <label class="field">
        倍速 rate
        <select :value="segSel.seg.rate" @change="onRateChange($event)">
          <option v-for="r in rateOptions" :key="r" :value="r">{{ r }}x</option>
        </select>
      </label>
      <div class="muted">0.25x = 4 倍慢放（setpts + atempo 链，导出时生效）</div>
      <button @click="splitSegmentAtPlayhead(segSel.clipId)">在播放头分割速度段</button>
    </div>

    <!-- ============ 转场 ============ -->
    <div v-else-if="selection.kind === 'transition' && trSel" class="body">
      <div class="section-title">转场</div>
      <div class="row"><span>衔接</span><span class="ellipsis">{{ trSel.a }} → {{ trSel.b }}</span></div>
      <label class="field">
        类型
        <select :value="trSel.tr.type" @change="onTransitionTypeChange($event)">
          <option v-for="opt in transitionTypes" :key="opt.value" :value="opt.value">{{ opt.label }}</option>
        </select>
      </label>
      <label class="field">
        时长 ms（{{ minTransitionMs }}~{{ maxTransitionMs }}）
        <input type="number" step="50" :value="trSel.tr.durationMs" @change="onTransitionDurationChange($event)" />
      </label>
      <div class="muted">转场会"吃掉"总时长，预览为硬切，仅导出可见。</div>
      <button class="danger" @click="deleteTransition">删除转场</button>
    </div>

    <!-- ============ 音乐 ============ -->
    <div v-else-if="selection.kind === 'music' && audio" class="body">
      <div class="section-title">音乐与混音</div>
      <div class="row"><span>音乐</span><span class="ellipsis" :title="audio.musicPath ?? ''">{{ audio.musicPath ?? '无' }}</span></div>
      <label class="field">
        游戏音量 gameVolume：{{ audio.gameVolume.toFixed(2) }}
        <input type="range" min="0" max="1" step="0.01" :value="audio.gameVolume" @change="onAudioNumber('gameVolume', $event)" />
      </label>
      <label class="field">
        音乐音量 musicVolume：{{ audio.musicVolume.toFixed(2) }}
        <input type="range" min="0" max="1" step="0.01" :value="audio.musicVolume" @change="onAudioNumber('musicVolume', $event)" />
      </label>
      <label class="field">
        音乐起点 musicOffsetMs
        <input type="number" min="0" step="50" :value="audio.musicOffsetMs" @change="onAudioNumber('musicOffsetMs', $event)" />
      </label>
      <label class="check">
        <input type="checkbox" :checked="audio.ducking" @change="onAudioDucking($event)" />
        游戏声出现时自动压低音乐（ducking）
      </label>
      <div class="muted">也可在时间线音乐轨上左右拖动蓝色音乐块改 offset。</div>
    </div>

    <!-- ============ 未选中 ============ -->
    <div v-else class="body">
      <div class="muted">
        点击时间线上的片段 / 速度段 / 转场菱形 / 音乐块查看与修改属性。<br /><br />
        快捷键：Space 播放/暂停，S 分割片段，Delete 波纹删除，Ctrl+Z 撤销，Ctrl+Shift+Z 重做，Ctrl+S 保存，+/- 缩放。
      </div>
      <div class="section-title">全局混音</div>
      <div v-if="audio" class="row"><span>游戏音量</span><span>{{ audio.gameVolume.toFixed(2) }}</span></div>
      <div v-if="audio" class="row"><span>音乐音量</span><span>{{ audio.musicVolume.toFixed(2) }}</span></div>
      <div v-if="audio" class="row"><span>ducking</span><span>{{ audio.ducking ? '开' : '关' }}</span></div>
      <div v-if="audio" class="muted">点击音乐块可编辑混音属性。</div>
    </div>
  </aside>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { usePlaybackStore } from '../stores/playback'
import { useProjectStore } from '../stores/project'
import {
  parseSegmentSelectionId, parseTransitionSelectionId, segmentSelectionId, useSelectionStore
} from '../stores/selection'
import {
  removeKillEvent, removeTransition, rippleDelete, setSegmentRate, splitSegment, transitionLimitMs,
  trimClip, updateAudio, updateTransition
} from '../utils/clipOps'
import {
  MAX_TRANSITION_MS, MIN_TRANSITION_MS, RATE_OPTIONS, TRANSITION_TYPE_OPTIONS
} from '../utils/constants'
import { clipOutDur, segOutDur, segSourceRangeMs, tickrateOf, timelineToSource } from '../utils/timelineMath'
import type { AudioSettings, TransitionType } from '../types/edl'

const project = useProjectStore()
const selection = useSelectionStore()
const playback = usePlaybackStore()

const rateOptions = RATE_OPTIONS
const transitionTypes = TRANSITION_TYPE_OPTIONS
const audio = computed<AudioSettings | null>(() => project.edl?.audio ?? null)

const clipSel = computed(() => {
  const edl = project.edl
  if (!edl || selection.kind !== 'clip' || !selection.id) return null
  const clip = edl.clips.find((c) => c.id === selection.id)
  if (!clip) return null
  return {
    clip,
    source: edl.sources.find((s) => s.id === clip.sourceId),
    outDur: clipOutDur(edl, clip)
  }
})

const segSel = computed(() => {
  const edl = project.edl
  if (!edl || selection.kind !== 'segment' || !selection.id) return null
  const p = parseSegmentSelectionId(selection.id)
  if (!p) return null
  const clip = edl.clips.find((c) => c.id === p.clipId)
  const seg = clip?.speedSegments[p.segIndex]
  if (!clip || !seg) return null
  const tickrate = tickrateOf(edl, clip)
  return {
    clipId: p.clipId,
    segIndex: p.segIndex,
    seg,
    range: segSourceRangeMs(seg, tickrate),
    outDur: segOutDur(seg, tickrate)
  }
})

const trSel = computed(() => {
  const edl = project.edl
  if (!edl || selection.kind !== 'transition' || !selection.id) return null
  const p = parseTransitionSelectionId(selection.id)
  if (!p) return null
  const tr = edl.transitions.find((t) => t.betweenClipIds[0] === p.a && t.betweenClipIds[1] === p.b)
  if (!tr) return null
  return { a: p.a, b: p.b, tr }
})

const minTransitionMs = computed(() => MIN_TRANSITION_MS)
const maxTransitionMs = computed(() => {
  if (!project.edl || !trSel.value) return MAX_TRANSITION_MS
  const limit = Math.floor(transitionLimitMs(project.edl, trSel.value.a, trSel.value.b))
  return Math.min(MAX_TRANSITION_MS, limit)
})

function num(e: Event): number {
  return Number((e.target as HTMLInputElement).value)
}

function onTrimInput(which: 'start' | 'end', e: Event): void {
  const sel = clipSel.value
  if (!sel || !project.edl) return
  const clip = sel.clip
  if (clip.msStart === undefined || clip.msEnd === undefined) return
  const v = num(e)
  const start = which === 'start' ? v : clip.msStart
  const end = which === 'end' ? v : clip.msEnd
  project.mutate((d) => trimClip(d, clip.id, start, end))
}

function onRateChange(e: Event): void {
  const sel = segSel.value
  if (!sel) return
  const rate = num(e)
  project.mutate((d) => setSegmentRate(d, sel.clipId, sel.segIndex, rate))
}

function splitSegmentAtPlayhead(clipId: string): void {
  const edl = project.edl
  if (!edl) return
  const pos = timelineToSource(edl, playback.timelineMs)
  if (!pos || pos.clipId !== clipId) {
    project.notify('播放头不在该片段内，无法分割速度段', 'error')
    return
  }
  const clip = edl.clips.find((c) => c.id === clipId)
  if (!clip) return
  const tickrate = tickrateOf(edl, clip)
  for (let j = 0; j < clip.speedSegments.length; j++) {
    const [a, b] = segSourceRangeMs(clip.speedSegments[j], tickrate)
    if (pos.sourceMs > a + 1 && pos.sourceMs < b - 1) {
      const cutMs = Math.round(pos.sourceMs)
      project.mutate((d) => splitSegment(d, clipId, j, cutMs))
      selection.select('segment', segmentSelectionId(clipId, j))
      return
    }
  }
  project.notify('播放头位于速度段边界，无法分割速度段（先把播放头移到段内部）', 'error')
}

function deleteClip(clipId: string): void {
  project.mutate((d) => rippleDelete(d, clipId))
  selection.clear()
}

function removeKill(clipId: string, killId: string): void {
  project.mutate((d) => removeKillEvent(d, clipId, killId))
}

function onTransitionTypeChange(e: Event): void {
  const sel = trSel.value
  if (!sel) return
  const type = (e.target as HTMLSelectElement).value as TransitionType
  project.mutate((d) => updateTransition(d, sel.a, sel.b, { type }))
}

function onTransitionDurationChange(e: Event): void {
  const sel = trSel.value
  const input = e.target as HTMLInputElement
  if (!sel || !project.edl) return
  const v = Math.round(num(e))
  const limit = Math.floor(transitionLimitMs(project.edl, sel.a, sel.b))
  const hi = Math.min(MAX_TRANSITION_MS, limit)
  if (!Number.isFinite(v) || v < MIN_TRANSITION_MS || v > hi) {
    project.notify(`转场时长必须在 ${MIN_TRANSITION_MS}~${hi} ms 之间（不能超过相邻片段输出时长的一半）`, 'error')
    input.value = String(sel.tr.durationMs)
    return
  }
  project.mutate((d) => updateTransition(d, sel.a, sel.b, { durationMs: v }))
}

function deleteTransition(): void {
  const sel = trSel.value
  if (!sel) return
  project.mutate((d) => removeTransition(d, sel.a, sel.b))
  selection.clear()
}

function onAudioNumber(key: 'gameVolume' | 'musicVolume' | 'musicOffsetMs', e: Event): void {
  const v = num(e)
  if (!Number.isFinite(v)) return
  if (key === 'musicOffsetMs') {
    project.mutate((d) => updateAudio(d, { musicOffsetMs: Math.max(0, Math.round(v)) }))
  } else {
    project.mutate((d) => updateAudio(d, { [key]: Math.max(0, Math.min(1, v)) }))
  }
}

function onAudioDucking(e: Event): void {
  const checked = (e.target as HTMLInputElement).checked
  project.mutate((d) => updateAudio(d, { ducking: checked }))
}
</script>

<style scoped>
.prop-panel {
  width: 300px;
  flex: 0 0 300px;
  background: #0d1629;
  border-left: 1px solid #1e293b;
  overflow-y: auto;
}
.body {
  padding: 4px 10px 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.section-title {
  color: #cbd5e1;
  font-weight: 600;
  margin-top: 6px;
  border-bottom: 1px solid #1e293b;
  padding-bottom: 3px;
}
.row {
  display: flex;
  justify-content: space-between;
  gap: 8px;
  color: #94a3b8;
}
.row b,
.row span:last-child {
  color: #e2e8f0;
}
.ellipsis {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  max-width: 170px;
  display: inline-block;
}
.field {
  display: flex;
  flex-direction: column;
  gap: 3px;
  color: #94a3b8;
}
.check {
  display: flex;
  align-items: center;
  gap: 6px;
  color: #cbd5e1;
}
.muted {
  color: #64748b;
  font-size: 11px;
}
.kill-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  background: #1e1b2e;
  border: 1px solid #3f1d2e;
  border-radius: 4px;
  padding: 2px 6px;
  font-size: 12px;
}
</style>