<template>
  <div class="card" @dblclick="emit('open')">
    <div class="name" :title="project.name">{{ project.name }}</div>
    <div class="meta">
      <span>{{ project.clipCount }} 个片段</span>
      <span>更新于 {{ formatTime(project.updatedAt) }}</span>
    </div>
    <div class="actions">
      <button class="primary" @click.stop="emit('open')">打开</button>
      <template v-if="!confirming">
        <button class="danger" @click.stop="confirming = true">删除</button>
      </template>
      <template v-else>
        <span class="confirm-text">确认删除？</span>
        <button class="danger" @click.stop="doDelete">确认</button>
        <button @click.stop="confirming = false">取消</button>
      </template>
    </div>
  </div>
</template>

<script setup lang="ts">
import { ref } from 'vue'
import type { ProjectSummary } from '../api/types'

const props = defineProps<{ project: ProjectSummary }>()
const emit = defineEmits<{ (e: 'open'): void; (e: 'delete', id: string): void }>()
const confirming = ref(false)

function doDelete(): void {
  confirming.value = false
  emit('delete', props.project.id)
}

function formatTime(iso: string): string {
  if (!iso) return '-'
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`
}
</script>

<style scoped>
.card {
  background: #111c33;
  border: 1px solid #1e293b;
  border-radius: 8px;
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  cursor: pointer;
}
.card:hover {
  border-color: #3b82f6;
}
.name {
  font-size: 15px;
  font-weight: 600;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.meta {
  display: flex;
  justify-content: space-between;
  color: #94a3b8;
  font-size: 12px;
}
.actions {
  display: flex;
  gap: 6px;
  align-items: center;
  flex-wrap: wrap;
}
.confirm-text {
  color: #fca5a5;
  font-size: 12px;
}
</style>