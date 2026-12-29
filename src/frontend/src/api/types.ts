// API 契约类型（对应 docs/spec/02-API契约.md）
import type { Edl } from '../types/edl'

export interface HealthInfo {
  status: string
  version: string
  ffmpeg: { found: boolean; path: string | null; encoders: string[] }
  dataRoot: string
}

export interface ProjectMeta {
  id: string
  name: string
  createdAt: string
  updatedAt: string
  currentVersion: number
}

export interface ProjectSummary {
  id: string
  name: string
  updatedAt: string
  clipCount: number
}

export interface ProjectDetail {
  project: ProjectMeta
  edl: Edl
}

export interface VersionInfo {
  version: number
  savedAt: string
}

export interface JobInfo {
  id: string
  projectId: string
  type: 'proxy' | 'render'
  state: 'queued' | 'running' | 'succeeded' | 'failed'
  progress: number
  error: string | null
  artifacts: string[]
  createdAt: string
  finishedAt: string | null
}

export interface JobEventPayload {
  jobId: string
  state: JobInfo['state']
  progress: number
  error: string | null
  artifacts: string[]
}

export interface EdlSavedPayload {
  projectId: string
  version: number
}

export interface SourceReadyPayload {
  projectId: string
  sourceId: string
  proxyPath: string
}

export interface SourceImportResult {
  source: import('../types/edl').Source
  jobId: string
}

export interface ErrorDetail {
  path: string
  rule: string
  reason: string
}

export interface ErrorEnvelope {
  error: { code: string; message: string; details: ErrorDetail[] }
}