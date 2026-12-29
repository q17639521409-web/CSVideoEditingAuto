<template>
  <aside class="media-pool">
    <div class="panel-title">素材池</div>
    <div class="actions">
      <button :disabled="busy" @click="importVideo">导入视频</button>
      <button :disabled="busy" @click="importAudio">导入音乐</button>
    </div>
    <div class="hint">拖素材到时间线（或双击）= 尾部追加片段</div>
    <div class="list">
      <div
        v-for="s in sources"
        :key="s.id"
        class="source"
        draggable="true"
        :title="s.path"
        @dragstart="onDragStart($event, s.id)"
        @dblclick="append(s.id)"
      >
        <div class="thumb">
          <video v-if="s.proxyPath" :src="mediaUrl(s.proxyPath)" muted preload="metadata" />
          <span v-else class="pending">代理生成中…</span>
        </div>
        <div class="info">
          <div class="name">{{ baseName(s.path) }}</div>
          <div class="meta">{{ fmtDur(s.durationMs) }} · {{ s.width }}×{{ s.height }}</div>
          <div class="meta">{{ s.fps ? Number(s.fps.toFixed(2)) + ' fps' : '' }} · {{ s.type }}</div>
        </div>
      </div>
      <div v-if="sources.length === 0" class="empty">还没有素材</div>
    </div>
    <div class="music-info">
      <div class="panel-title">音乐</div>
      <div class="music-path">{{ musicPath || '未导入' }}</div>
    </div>
  </aside>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import { api, ApiError } from '../api/client'
import { useJobsStore } from '../stores/jobs'
import { useProjectStore } from '../stores/project'
import type { Source } from '../types/edl'
import { appendClipFromSource } from '../utils/clipOps'

const project = useProjectStore()
const jobs = useJobsStore()
const busy = ref(false)

const sources = computed<Source[]>(() => project.edl?.sources ?? [])
const musicPath = computed(() => project.edl?.audio.musicPath ?? null)

function baseName(p: string): string {
  const parts = p.split(/[\\/]/)
  return parts[parts.length - 1] || p
}

function fmtDur(ms?: number): string {
  if (!ms) return '-'
  const s = ms / 1000
  const m = Math.floor(s / 60)
  const sec = (s - m * 60).toFixed(1)
  return m > 0 ? `${m}分${sec}秒` : `${sec}秒`
}

function mediaUrl(rel: string): string {
  return api.mediaUrl(project.projectId, rel)
}

function onDragStart(e: DragEvent, sourceId: string): void {
  e.dataTransfer?.setData('application/x-source-id', sourceId)
  if (e.dataTransfer) e.dataTransfer.effectAllowed = 'copy'
}

function append(sourceId: string): void {
  const src = project.edl?.sources.find((s) => s.id === sourceId)
  if (!src) return
  project.mutate((d) => appendClipFromSource(d, src))
}

async function importVideo(): Promise<void> {
  if (busy.value || !project.edl) return
  busy.value = true
  try {
    const picked = await api.pickFile('video')
    if (!picked.path) return
    await project.saveNow()
    const res = await api.addSource(project.projectId, picked.path)
    try {
      jobs.track(await api.getJob(res.jobId))
    } catch {
      // 任务信息拉取失败不影响导入
    }
    await project.refreshFromServer()
    project.notify(`已导入 ${baseName(picked.path)}，正在生成代理…`, 'info')
  } catch (e) {
    project.notify(e instanceof ApiError ? `${e.code}: ${e.message}` : e instanceof Error ? e.message : String(e), 'error')
  } finally {
    busy.value = false
  }
}

async function importAudio(): Promise<void> {
  if (busy.value || !project.edl) return
  busy.value = true
  try {
    const picked = await api.pickFile('audio')
    if (!picked.path) return
    await project.saveNow()
    const res = await api.addAudio(project.projectId, picked.path)
    await project.refreshFromServer()
    project.notify(`已导入音乐 ${res.musicPath}`, 'info')
  } catch (e) {
    project.notify(e instanceof ApiError ? `${e.code}: ${e.message}` : e instanceof Error ? e.message : String(e), 'error')
  } finally {
    busy.value = false
  }
}
</script>

<style scoped>
.media-pool {
  width: 260px;
  flex: 0 0 260px;
  background: #0d1629;
  border-right: 1px solid #1e293b;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}
.actions {
  display: flex;
  gap: 6px;
  padding: 4px 10px 6px;
}
.actions button {
  flex: 1;
}
.hint {
  color: #64748b;
  font-size: 11px;
  padding: 0 10px 6px;
}
.list {
  flex: 1;
  overflow-y: auto;
  padding: 0 8px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.source {
  display: flex;
  gap: 8px;
  background: #111c33;
  border: 1px solid #1e293b;
  border-radius: 6px;
  padding: 6px;
  cursor: grab;
}
.source:hover {
  border-color: #3b82f6;
}
.thumb {
  width: 84px;
  height: 48px;
  background: #020617;
  border-radius: 4px;
  overflow: hidden;
  flex: 0 0 84px;
  display: flex;
  align-items: center;
  justify-content: center;
}
.thumb video {
  width: 100%;
  height: 100%;
  object-fit: cover;
}
.pending {
  color: #60a5fa;
  font-size: 10px;
}
.info {
  min-width: 0;
  flex: 1;
}
.name {
  font-size: 12px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.meta {
  color: #94a3b8;
  font-size: 11px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.empty {
  color: #475569;
  padding: 12px 4px;
}
.music-info {
  border-top: 1px solid #1e293b;
  padding-bottom: 6px;
}
.music-path {
  padding: 0 10px;
  color: #7dd3fc;
  font-size: 12px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>