// 播放状态 store（05 §4）：播放头/播放态不进历史
import { defineStore } from 'pinia'
import { ref } from 'vue'

export const usePlaybackStore = defineStore('playback', () => {
  const playing = ref(false)
  const timelineMs = ref(0)
  /** seek 令牌：外部跳转时 +1，PreviewPanel 监听它强制同步 video */
  const seekToken = ref(0)
  const activeClipId = ref<string | null>(null)

  function play(): void {
    playing.value = true
  }
  function pause(): void {
    playing.value = false
  }
  function toggle(): void {
    playing.value = !playing.value
  }
  function seek(ms: number): void {
    timelineMs.value = Math.max(0, ms)
    seekToken.value++
  }
  /** 播放循环回写当前时间（不触发 seek 同步） */
  function setTimeline(ms: number): void {
    timelineMs.value = Math.max(0, ms)
  }
  function setActiveClip(id: string | null): void {
    activeClipId.value = id
  }

  return { playing, timelineMs, seekToken, activeClipId, play, pause, toggle, seek, setTimeline, setActiveClip }
})