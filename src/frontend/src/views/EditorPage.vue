<template>
  <div class="editor">
    <TopBar @export="showExport = true" />

    <div class="middle">
      <MediaPool />
      <PreviewPanel />
      <PropertyPanel />
    </div>

    <div class="resizer" title="拖动调整时间线高度（240~480）" @pointerdown="startResize"></div>
    <div class="timeline-area" :style="{ height: timelineHeight + 'px' }">
      <TimelineCanvas />
    </div>

    <div v-if="toastVisible && project.notice" class="toast" :class="project.notice.level">{{ project.notice.text }}</div>

    <div v-if="recovery.pending.value" class="modal-mask">
      <div class="modal">
        <h3>检测到工程异常丢失</h3>
        <p>
          本地记录上次已保存到 <b>v{{ recovery.pending.value.version }}</b>，但服务端当前版本更低。<br />
          是否恢复到 v{{ recovery.pending.value.version }}？（恢复会生成一个新版本，不覆盖历史）
        </p>
        <div class="modal-actions">
          <button @click="recovery.dismiss()">忽略</button>
          <button class="primary" @click="doRecover">恢复到 v{{ recovery.pending.value.version }}</button>
        </div>
      </div>
    </div>

    <ExportDialog v-if="showExport" @close="showExport = false" />
  </div>
</template>

<script setup lang="ts">
import { onMounted, onUnmounted, ref, watch } from 'vue'
import ExportDialog from '../components/ExportDialog.vue'
import MediaPool from '../components/MediaPool.vue'
import PreviewPanel from '../components/PreviewPanel.vue'
import PropertyPanel from '../components/PropertyPanel.vue'
import TopBar from '../components/TopBar.vue'
import TimelineCanvas from '../components/timeline/TimelineCanvas.vue'
import { useCrashRecovery } from '../composables/useCrashRecovery'
import { useShortcuts } from '../composables/useShortcuts'
import { useJobsStore } from '../stores/jobs'
import { usePlaybackStore } from '../stores/playback'
import { useProjectStore } from '../stores/project'
import { parseTransitionSelectionId, useSelectionStore } from '../stores/selection'
import { removeTransition, rippleDelete, splitClipAtSource } from '../utils/clipOps'
import { timelineToSource } from '../utils/timelineMath'

const props = defineProps<{ id: string }>()

const project = useProjectStore()
const selection = useSelectionStore()
const playback = usePlaybackStore()
const jobs = useJobsStore()
const recovery = useCrashRecovery()

const timelineHeight = ref(320)
const showExport = ref(false)
const toastVisible = ref(false)
let toastTimer: number | null = null

async function init(id: string): Promise<void> {
  try {
    await project.load(id)
  } catch (e) {
    project.notify('加载工程失败：' + (e instanceof Error ? e.message : String(e)), 'error')
    return
  }
  await jobs.refresh(id)
  recovery.check(id, project.version)
  if (import.meta.env.DEV) {
    ;(window as unknown as Record<string, unknown>).__csve = { project, playback, selection, jobs }
  }
}

onMounted(async () => {
  jobs.connect()
  await init(props.id)
})

watch(
  () => props.id,
  (id) => {
    if (id) void init(id)
  }
)

watch(
  () => jobs.connected,
  (c) => {
    if (c && props.id) void jobs.refresh(props.id)
  }
)

watch(
  () => project.notice,
  (n) => {
    if (!n) return
    toastVisible.value = true
    if (toastTimer !== null) clearTimeout(toastTimer)
    toastTimer = window.setTimeout(() => {
      toastVisible.value = false
    }, 4500)
  }
)

onUnmounted(() => {
  if (toastTimer !== null) clearTimeout(toastTimer)
  jobs.disconnect()
})

// ---------------- 时间线高度拖拽（240~480） ----------------
let resizeStartY = 0
let resizeStartH = 0
function onResizeMove(e: PointerEvent): void {
  timelineHeight.value = Math.max(240, Math.min(480, resizeStartH - (e.clientY - resizeStartY)))
}
function onResizeEnd(): void {
  window.removeEventListener('pointermove', onResizeMove)
  window.removeEventListener('pointerup', onResizeEnd)
}
function startResize(e: PointerEvent): void {
  e.preventDefault()
  resizeStartY = e.clientY
  resizeStartH = timelineHeight.value
  window.addEventListener('pointermove', onResizeMove)
  window.addEventListener('pointerup', onResizeEnd)
}

// ---------------- 快捷键行为 ----------------
function splitAtPlayhead(): void {
  const edl = project.edl
  if (!edl) return
  const pos = timelineToSource(edl, playback.timelineMs)
  if (!pos) return
  const clip = edl.clips.find((c) => c.id === pos.clipId)
  if (!clip) return
  const sourceMs = Math.round(pos.sourceMs)
  if (clip.msStart !== undefined && clip.msEnd !== undefined) {
    if (sourceMs <= clip.msStart + 1 || sourceMs >= clip.msEnd - 1) {
      project.notify('播放头需位于片段内部（离两端至少 1ms）才能分割', 'error')
      return
    }
  }
  project.mutate((d) => splitClipAtSource(d, pos.clipId, sourceMs))
  selection.clear()
}

function deleteSelected(): void {
  const edl = project.edl
  if (!edl || !selection.kind || !selection.id) return
  if (selection.kind === 'clip') {
    const id = selection.id
    project.mutate((d) => rippleDelete(d, id))
    selection.clear()
  } else if (selection.kind === 'transition') {
    const p = parseTransitionSelectionId(selection.id)
    if (p) {
      project.mutate((d) => removeTransition(d, p.a, p.b))
      selection.clear()
    }
  }
}

useShortcuts({
  togglePlay: () => playback.toggle(),
  split: splitAtPlayhead,
  deleteSelected,
  undo: () => project.undo(),
  redo: () => project.redo(),
  save: () => void project.saveNow(),
  zoom: (dir) => window.dispatchEvent(new CustomEvent('timeline-zoom', { detail: { direction: dir } }))
})

async function doRecover(): Promise<void> {
  const p = recovery.pending.value
  if (!p) return
  try {
    await project.restoreVersion(p.version)
    recovery.dismiss()
  } catch (e) {
    project.notify('恢复失败：' + (e instanceof Error ? e.message : String(e)), 'error')
  }
}
</script>

<style scoped>
.editor {
  height: 100%;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}
.middle {
  flex: 1;
  min-height: 0;
  display: flex;
  overflow: hidden;
}
.resizer {
  height: 5px;
  flex: 0 0 5px;
  background: #1e293b;
  cursor: row-resize;
}
.resizer:hover {
  background: #3b82f6;
}
.timeline-area {
  flex: 0 0 auto;
  min-height: 240px;
  border-top: 1px solid #1e293b;
  overflow: hidden;
}
.modal-mask {
  position: fixed;
  inset: 0;
  background: rgba(0, 0, 0, 0.6);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 300;
}
.modal {
  width: 420px;
  background: #111c33;
  border: 1px solid #334155;
  border-radius: 8px;
  padding: 18px 20px;
}
.modal h3 {
  margin: 0 0 8px;
  font-size: 15px;
}
.modal p {
  color: #cbd5e1;
  margin: 0 0 14px;
}
.modal-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>