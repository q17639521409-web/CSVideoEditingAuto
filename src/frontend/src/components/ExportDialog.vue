<template>
  <div class="mask" @click.self="emit('close')">
    <div class="dialog">
      <h2>导出视频</h2>

      <template v-if="!liveJob">
        <label class="field">
          输出规格
          <select v-model="preset">
            <option value="1080p60">1080p · 60fps（1920×1080）</option>
            <option value="720p60">720p · 60fps（1280×720）</option>
          </select>
        </label>
        <div class="muted">
          当前时间线共 {{ clipCount }} 个片段，总时长 {{ (totalMs / 1000).toFixed(2) }} 秒。<br />
          导出为单条 FFmpeg 命令渲染（慢放/转场/音乐/ducking 全部生效）；硬件编码器不可用时自动降级 libx264 重试一次。
        </div>
        <div v-if="error" class="err">{{ error }}</div>
        <div class="actions">
          <button @click="emit('close')">取消</button>
          <button class="primary" :disabled="submitting" @click="submit">{{ submitting ? '提交中…' : '开始导出' }}</button>
        </div>
      </template>

      <template v-else>
        <div class="job-state">
          <span>状态：</span>
          <b>{{ stateText }}</b>
        </div>
        <div class="progress">
          <div class="bar" :style="{ width: Math.round(liveJob.progress * 100) + '%' }"></div>
        </div>
        <div class="muted">{{ Math.round(liveJob.progress * 100) }}%</div>

        <div v-if="liveJob.state === 'succeeded'" class="result">
          <div class="ok">导出完成</div>
          <div v-if="liveJob.error" class="warn">{{ liveJob.error }}</div>
          <div v-for="a in liveJob.artifacts" :key="a" class="artifact">{{ a }}</div>
          <video v-if="artifactUrl" class="result-video" :src="artifactUrl" controls></video>
          <button class="primary" :disabled="revealing" @click="reveal">{{ revealing ? '打开中…' : '打开输出目录' }}</button>
        </div>
        <div v-else-if="liveJob.state === 'failed'" class="err">导出失败：{{ liveJob.error }}</div>

        <div class="actions">
          <button @click="emit('close')">{{ liveJob.state === 'running' || liveJob.state === 'queued' ? '后台运行（关闭窗口）' : '关闭' }}</button>
        </div>
      </template>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api, ApiError } from '../api/client'
import type { JobInfo } from '../api/types'
import { useJobsStore } from '../stores/jobs'
import { useProjectStore } from '../stores/project'
import { layout } from '../utils/timelineMath'

const emit = defineEmits<{ (e: 'close'): void }>()

const project = useProjectStore()
const jobs = useJobsStore()

const preset = ref<'1080p60' | '720p60'>('1080p60')
const jobId = ref<string | null>(null)
const fallbackJob = ref<JobInfo | null>(null)
const submitting = ref(false)
const error = ref('')
const revealing = ref(false)
const dataRoot = ref('')

const clipCount = computed(() => project.edl?.clips.length ?? 0)
const totalMs = computed(() => (project.edl ? layout(project.edl).total : 0))

const liveJob = computed<JobInfo | null>(() => {
  if (!jobId.value) return null
  return jobs.jobs[jobId.value] ?? fallbackJob.value
})

const stateText = computed(() => {
  const s = liveJob.value?.state
  if (s === 'queued') return '排队中'
  if (s === 'running') return '渲染中'
  if (s === 'succeeded') return '已完成'
  if (s === 'failed') return '失败'
  return s ?? ''
})

const artifactUrl = computed(() => {
  const job = liveJob.value
  if (!job || job.artifacts.length === 0 || !project.projectId) return ''
  return api.mediaUrl(project.projectId, job.artifacts[0])
})

watch(
  () => liveJob.value?.state,
  (state) => {
    if (state === 'succeeded' || state === 'failed') void loadHealth()
  }
)

async function loadHealth(): Promise<void> {
  if (dataRoot.value) return
  try {
    const h = await api.health()
    dataRoot.value = h.dataRoot
  } catch {
    // 忽略
  }
}

async function submit(): Promise<void> {
  if (submitting.value || !project.projectId) return
  submitting.value = true
  error.value = ''
  try {
    await project.saveNow()
    if (project.saveState === 'error') {
      error.value = '工程保存失败（校验未通过），请先修正红色错误提示后再导出'
      return
    }
    const res = await api.render(project.projectId, preset.value)
    jobId.value = res.jobId
    try {
      const info = await api.getJob(res.jobId)
      fallbackJob.value = info
      jobs.track(info)
    } catch {
      // 交给 SSE 推送
    }
  } catch (e) {
    error.value = e instanceof ApiError ? `${e.code}: ${e.message}` : e instanceof Error ? e.message : String(e)
  } finally {
    submitting.value = false
  }
}

async function reveal(): Promise<void> {
  const job = liveJob.value
  if (!job || job.artifacts.length === 0 || revealing.value) return
  revealing.value = true
  try {
    await loadHealth()
    const root = dataRoot.value.replace(/\\/g, '/').replace(/\/+$/, '')
    const abs = `${root}/projects/${project.projectId}/${job.artifacts[0].replace(/\\/g, '/')}`
    await api.revealFile(abs)
  } catch (e) {
    project.notify('打开输出目录失败：' + (e instanceof Error ? e.message : String(e)), 'error')
  } finally {
    revealing.value = false
  }
}
</script>

<style scoped>
.mask {
  position: fixed;
  inset: 0;
  background: rgba(0, 0, 0, 0.6);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 200;
}
.dialog {
  width: 520px;
  max-width: 92vw;
  background: #111c33;
  border: 1px solid #334155;
  border-radius: 8px;
  padding: 18px 20px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}
.dialog h2 {
  margin: 0;
  font-size: 16px;
}
.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  color: #94a3b8;
}
.muted {
  color: #94a3b8;
  font-size: 12px;
}
.err {
  color: #fca5a5;
  background: #450a0a;
  border: 1px solid #ef4444;
  border-radius: 4px;
  padding: 6px 8px;
  white-space: pre-wrap;
}
.warn {
  color: #fde68a;
}
.ok {
  color: #86efac;
  font-weight: 600;
}
.job-state {
  display: flex;
  gap: 6px;
}
.progress {
  height: 10px;
  background: #0f172a;
  border-radius: 5px;
  overflow: hidden;
  border: 1px solid #334155;
}
.bar {
  height: 100%;
  background: #3b82f6;
  transition: width 0.2s;
}
.result {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.artifact {
  font-family: Consolas, monospace;
  font-size: 12px;
  color: #7dd3fc;
  word-break: break-all;
}
.result-video {
  width: 100%;
  max-height: 240px;
  background: #000;
  border-radius: 4px;
}
.actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>