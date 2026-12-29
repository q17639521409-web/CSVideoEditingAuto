<template>
  <div class="page">
    <header class="header">
      <h1>CS2 集锦剪辑工具</h1>
      <button class="primary" @click="showCreate = true">+ 新建项目</button>
    </header>

    <div v-if="error" class="error-box">{{ error }}</div>

    <div v-if="loading" class="hint">加载中…</div>
    <div v-else-if="projects.length === 0" class="hint">还没有项目，点击右上角"新建项目"开始。</div>
    <div v-else class="grid">
      <ProjectCard
        v-for="p in projects"
        :key="p.id"
        :project="p"
        @open="openProject(p.id)"
        @delete="removeProject"
      />
    </div>

    <div v-if="showCreate" class="modal-mask" @click.self="showCreate = false">
      <div class="modal">
        <h2>新建项目</h2>
        <label>
          项目名称
          <input v-model="newName" placeholder="例如：我的集锦" maxlength="60" @keyup.enter="createProject" />
        </label>
        <label>
          输出分辨率
          <select v-model="resolution">
            <option value="1920x1080">1920 × 1080（1080p）</option>
            <option value="1280x720">1280 × 720（720p）</option>
          </select>
        </label>
        <div class="row">帧率固定 60 fps</div>
        <div class="modal-actions">
          <button @click="showCreate = false">取消</button>
          <button class="primary" :disabled="creating || !newName.trim()" @click="createProject">创建</button>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { api, ApiError } from '../api/client'
import type { ProjectSummary } from '../api/types'
import ProjectCard from '../components/ProjectCard.vue'

const router = useRouter()
const projects = ref<ProjectSummary[]>([])
const loading = ref(true)
const error = ref('')
const showCreate = ref(false)
const newName = ref('')
const resolution = ref('1920x1080')
const creating = ref(false)

async function reload(): Promise<void> {
  loading.value = true
  error.value = ''
  try {
    projects.value = await api.listProjects()
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    loading.value = false
  }
}

async function createProject(): Promise<void> {
  const name = newName.value.trim()
  if (!name || creating.value) return
  creating.value = true
  try {
    const [w, h] = resolution.value.split('x').map(Number)
    const meta = await api.createProject(name, { width: w, height: h, fps: 60 })
    showCreate.value = false
    newName.value = ''
    router.push(`/editor/${meta.id}`)
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    creating.value = false
  }
}

function openProject(id: string): void {
  router.push(`/editor/${id}`)
}

async function removeProject(id: string): Promise<void> {
  error.value = ''
  try {
    await api.deleteProject(id)
    await reload()
  } catch (e) {
    error.value = e instanceof ApiError ? `${e.code}: ${e.message}` : String(e)
  }
}

onMounted(reload)
</script>

<style scoped>
.page {
  height: 100%;
  overflow: auto;
  padding: 24px 32px;
}
.header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 20px;
}
.header h1 {
  font-size: 20px;
  margin: 0;
}
.grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
  gap: 14px;
}
.hint {
  color: #94a3b8;
  padding: 24px 0;
}
.error-box {
  background: #450a0a;
  border: 1px solid #ef4444;
  color: #fecaca;
  border-radius: 6px;
  padding: 8px 12px;
  margin-bottom: 14px;
  white-space: pre-wrap;
}
.modal-mask {
  position: fixed;
  inset: 0;
  background: rgba(0, 0, 0, 0.6);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 100;
}
.modal {
  background: #111c33;
  border: 1px solid #334155;
  border-radius: 8px;
  padding: 18px 20px;
  width: 360px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}
.modal h2 {
  margin: 0;
  font-size: 16px;
}
.modal label {
  display: flex;
  flex-direction: column;
  gap: 4px;
  color: #94a3b8;
}
.row {
  color: #64748b;
  font-size: 12px;
}
.modal-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>