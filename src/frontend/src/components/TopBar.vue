<template>
  <header class="topbar">
    <div class="left">
      <button title="返回项目列表" @click="goBack">← 列表</button>
      <input
        v-model="nameDraft"
        class="name-input"
        maxlength="60"
        title="点击修改项目名"
        @change="commitName"
        @keyup.enter="($event.target as HTMLInputElement).blur()"
      />
      <span class="save-state" :class="project.saveState">{{ saveText }}</span>
    </div>
    <div class="mid">
      <button :disabled="history.past.length === 0" title="撤销 (Ctrl+Z)" @click="project.undo()">撤销</button>
      <button :disabled="history.future.length === 0" title="重做 (Ctrl+Shift+Z / Ctrl+Y)" @click="project.redo()">重做</button>
    </div>
    <div class="right">
      <a class="btn" :href="exportUrl" :download="exportFileName" title="下载当前工程 EDL 文件">导出工程</a>
      <button title="从 EDL 文件导入工程" @click="importInput?.click()">导入工程</button>
      <input ref="importInput" type="file" accept=".json,application/json" class="hidden-input" @change="onImportFile" />
      <button class="primary" @click="emit('export')">导出视频</button>
    </div>
  </header>
</template>

<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '../api/client'
import type { Edl } from '../types/edl'
import { useHistoryStore } from '../stores/history'
import { useProjectStore } from '../stores/project'
import { renameProject } from '../utils/clipOps'

const emit = defineEmits<{ (e: 'export'): void }>()

const router = useRouter()
const project = useProjectStore()
const history = useHistoryStore()
const nameDraft = ref('')
const importInput = ref<HTMLInputElement | null>(null)

watch(
  () => project.edl?.meta.name,
  (n) => {
    nameDraft.value = n ?? ''
  },
  { immediate: true }
)

const saveText = computed(() => {
  if (project.saveState === 'saved') return `已保存 v${project.version}`
  if (project.saveState === 'saving') return '保存中…'
  return '校验失败'
})

const exportUrl = computed(() => api.exportEdlUrl(project.projectId))
const exportFileName = computed(() => {
  const base = (project.edl?.meta.name ?? 'project').replace(/[\\/:*?"<>|]/g, '_')
  return `${base}.edl.json`
})

function goBack(): void {
  router.push('/')
}

function commitName(): void {
  const name = nameDraft.value.trim()
  if (!name || !project.edl || name === project.edl.meta.name) {
    nameDraft.value = project.edl?.meta.name ?? ''
    return
  }
  project.mutate((d) => renameProject(d, name))
}

async function onImportFile(e: Event): Promise<void> {
  const input = e.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file || !project.projectId) return
  try {
    const text = await file.text()
    const edl = JSON.parse(text) as Edl
    await api.importEdl(project.projectId, edl)
    await project.load(project.projectId)
    project.notify('工程已导入', 'info')
  } catch (err) {
    project.notify('导入工程失败：' + (err instanceof Error ? err.message : String(err)), 'error')
  }
}
</script>

<style scoped>
.topbar {
  height: 44px;
  flex: 0 0 44px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 0 10px;
  background: #0d1629;
  border-bottom: 1px solid #1e293b;
}
.left,
.mid,
.right {
  display: flex;
  align-items: center;
  gap: 8px;
}
.name-input {
  width: 200px;
  font-weight: 600;
  font-size: 14px;
}
.save-state {
  font-size: 12px;
  padding: 1px 6px;
  border-radius: 3px;
  color: #86efac;
}
.save-state.saving {
  color: #fde68a;
}
.save-state.error {
  color: #fca5a5;
}
.btn {
  display: inline-block;
  color: #e2e8f0;
  background: #1e293b;
  border: 1px solid #334155;
  border-radius: 4px;
  padding: 4px 10px;
  text-decoration: none;
  cursor: pointer;
}
.btn:hover {
  background: #273549;
}
.hidden-input {
  display: none;
}
</style>