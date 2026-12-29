// 统一 fetch 封装（02-API契约 §3）：非 2xx 解析错误信封抛 ApiError
import type { Edl } from '../types/edl'
import type {
  ErrorEnvelope, ErrorDetail, HealthInfo, JobInfo, ProjectDetail, ProjectMeta, ProjectSummary,
  SourceImportResult, VersionInfo
} from './types'

export class ApiError extends Error {
  code: string
  status: number
  details: ErrorDetail[]

  constructor(status: number, code: string, message: string, details: ErrorDetail[] = []) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.code = code
    this.details = details
  }
}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  const init: RequestInit = { method, headers: {} }
  if (body !== undefined) {
    init.headers = { 'Content-Type': 'application/json' }
    init.body = JSON.stringify(body)
  }
  let res: Response
  try {
    res = await fetch(url, init)
  } catch (e) {
    throw new ApiError(0, 'NETWORK_ERROR', '无法连接后端服务（请确认后端已启动）: ' + (e instanceof Error ? e.message : String(e)))
  }
  if (res.status === 204) return undefined as T
  const text = await res.text()
  let data: unknown = null
  if (text) {
    try {
      data = JSON.parse(text)
    } catch {
      data = null
    }
  }
  if (!res.ok) {
    const env = data as ErrorEnvelope | null
    if (env && env.error && typeof env.error.code === 'string') {
      throw new ApiError(res.status, env.error.code, env.error.message, env.error.details ?? [])
    }
    throw new ApiError(res.status, 'HTTP_' + res.status, text || res.statusText)
  }
  return data as T
}

export const api = {
  health: () => request<HealthInfo>('GET', '/api/health'),

  listProjects: () => request<ProjectSummary[]>('GET', '/api/projects'),
  createProject: (name: string, output: { width: number; height: number; fps: number }) =>
    request<ProjectMeta>('POST', '/api/projects', { name, output }),
  getProject: (id: string) => request<ProjectDetail>('GET', `/api/projects/${encodeURIComponent(id)}`),
  deleteProject: (id: string) => request<void>('DELETE', `/api/projects/${encodeURIComponent(id)}`),

  putEdl: (id: string, edl: Edl) =>
    request<{ version: number; validation: { ok: boolean } }>('PUT', `/api/projects/${encodeURIComponent(id)}/edl`, edl),
  listVersions: (id: string) => request<VersionInfo[]>('GET', `/api/projects/${encodeURIComponent(id)}/edl/versions`),
  restoreVersion: (id: string, version: number) =>
    request<{ version: number; restoredFrom: number }>('POST', `/api/projects/${encodeURIComponent(id)}/edl/restore`, { version }),
  exportEdlUrl: (id: string) => `/api/projects/${encodeURIComponent(id)}/export-edl`,
  importEdl: (id: string, edl: Edl) => request<{ version: number }>('POST', `/api/projects/${encodeURIComponent(id)}/import-edl`, edl),

  pickFile: (kind: 'video' | 'audio') => request<{ path: string | null }>('POST', '/api/files/pick', { kind }),
  revealFile: (path: string) => request<{ ok: boolean }>('POST', '/api/files/reveal', { path }),

  addSource: (projectId: string, path: string) =>
    request<SourceImportResult>('POST', `/api/projects/${encodeURIComponent(projectId)}/sources`, { path }),
  addAudio: (projectId: string, path: string) =>
    request<{ musicPath: string }>('POST', `/api/projects/${encodeURIComponent(projectId)}/audio`, { path }),

  render: (projectId: string, preset: '1080p60' | '720p60') =>
    request<{ jobId: string }>('POST', `/api/projects/${encodeURIComponent(projectId)}/jobs/render`, { preset }),
  getJob: (jobId: string) => request<JobInfo>('GET', `/api/jobs/${encodeURIComponent(jobId)}`),
  listJobs: (projectId: string) => request<JobInfo[]>('GET', `/api/projects/${encodeURIComponent(projectId)}/jobs`),

  mediaUrl: (projectId: string, relativePath: string) =>
    `/api/media/${encodeURIComponent(projectId)}/${relativePath.split('\\').map(encodeURIComponent).join('/')}`
}