# 02 API 契约（M1，路径/字段/错误码一个字母都不能差）

Base：`http://127.0.0.1:19310`。请求/响应均 `application/json; charset=utf-8`（媒体流除外）。

## 1. 统一错误信封

```json
{ "error": { "code": "EDL_VALIDATION", "message": "EDL 校验失败：2 处错误",
  "details": [ { "path": "clips[0].speedSegments[1].rate", "rule": "V4", "reason": "rate 必须在 [0.1,4.0]" } ] } }
```
details 无内容时为 `[]`。HTTP 状态码与 code 对照：

| code | HTTP | 场景 |
|---|---|---|
| PROJECT_NOT_FOUND | 404 | 项目 id 不存在 |
| JOB_NOT_FOUND | 404 | 任务 id 不存在 |
| EDL_VALIDATION | 422 | 校验失败（details 必填） |
| FILE_NOT_FOUND | 400 | 传入路径不存在 |
| SOURCE_UNSUPPORTED | 400 | 非 mp4/无法解析的视频 |
| FFPROBE_FAILED | 400 | ffprobe 报错（message 带 stderr 摘要） |
| FFMPEG_MISSING | 500 | 找不到 ffmpeg/ffprobe |
| RENDER_FAILED | 500 | 渲染任务失败（任务详情里也有） |
| BAD_REQUEST | 400 | 其他参数错误 |

## 2. 接口清单

### 2.1 GET /api/health
响应 200：
```json
{ "status": "ok", "version": "0.1.0",
  "ffmpeg": { "found": true, "path": "D:/ffmpeg/bin/ffmpeg.exe", "encoders": ["h264_nvenc", "libx264"] },
  "dataRoot": "C:/.../data" }
```

### 2.2 POST /api/projects
请求：`{ "name": "我的集锦", "output": { "width": 1920, "height": 1080, "fps": 60 } }`（output 可省略，用此默认值）
响应 201：`{ "id": "p-1a2b3c4d", "name": "我的集锦", "createdAt": "...", "currentVersion": 1 }`
行为：建目录、写 project.json、写 edl/v0001.json（空 EDL：sources/clips/transitions/overlays=[]，audio 默认值，meta.name=项目名）。

### 2.3 GET /api/projects
响应 200：`[ { "id": "p-1a2b3c4d", "name": "我的集锦", "updatedAt": "...", "clipCount": 2 } ]`（按 updatedAt 降序）

### 2.4 GET /api/projects/{id}
响应 200：`{ "project": { "id": "...", "name": "...", "createdAt": "...", "updatedAt": "...", "currentVersion": 3 }, "edl": { ...完整 EDL... } }`

### 2.5 DELETE /api/projects/{id}
响应 204。行为：整个项目目录移入 `data/.trash/{id}-{时间戳}/`（**不直接删除**，回收站策略）。

### 2.6 PUT /api/projects/{id}/edl
请求：完整 EDL 对象（version 字段忽略，由后端自增）。
响应 200：`{ "version": 4, "validation": { "ok": true } }`
失败 422：错误信封（V1~V12 全部错误一次性返回）。
行为：校验 → 通过后 version=当前+1 → 写 edl/v0004.json → 更新 project.json → 删除超出 50 个的旧版本 → SSE 推 `edl.saved`。

### 2.7 GET /api/projects/{id}/edl/versions
响应 200：`[ { "version": 4, "savedAt": "..." }, ... ]`（降序）

### 2.8 POST /api/projects/{id}/edl/restore
请求：`{ "version": 2 }` → 响应 200：`{ "version": 5, "restoredFrom": 2 }`（恢复=以旧内容存为新版本，不覆盖历史）

### 2.9 POST /api/files/pick
请求：`{ "kind": "video" }`（kind: video|audio；video 过滤器 `*.mp4;*.mov;*.mkv`，audio `*.mp3;*.wav;*.m4a;*.flac`）
响应 200：`{ "path": "D:/clips/a.mp4" }`；用户取消 → `{ "path": null }`。
实现：WinForms OpenFileDialog，必须在 STA 线程执行（`Thread.SetApartmentState(ApartmentState.STA)`）。

### 2.10 POST /api/projects/{id}/sources
请求：`{ "path": "D:/clips/a.mp4" }`
响应 201：`{ "source": { ...Source 对象，proxyPath 为 null... }, "jobId": "j-xxxx" }`
行为：ffprobe 探测（见 04-FFmpeg模板 §1）→ 填 durationMs/width/height/fps → 加入 EDL.sources 并存新版本 → 建代理任务（M1-07）。
失败：FILE_NOT_FOUND / SOURCE_UNSUPPORTED / FFPROBE_FAILED。

### 2.11 POST /api/projects/{id}/audio
请求：`{ "path": "D:/music/bgm.mp3" }`
响应 200：`{ "musicPath": "audio/bgm.mp3" }`
行为：拷贝文件到项目 audio/（重名加序号）→ 更新 EDL.audio.musicPath → 存新版本。

### 2.12 POST /api/projects/{id}/jobs/render
请求：`{ "preset": "1080p60" }`（M1 仅支持 "1080p60" 与 "720p60"；preset 决定输出分辨率，fps 恒 60）
响应 202：`{ "jobId": "j-xxxx" }`
前置：EDL 至少 1 个 clip 且全部 media.status=ready，否则 400 BAD_REQUEST（message 说明缺什么）。
行为：入渲染队列（串行执行，同时只跑 1 个渲染），产物 `output/{项目名}-{yyyyMMdd-HHmmss}.mp4`。

### 2.13 GET /api/jobs/{id}
响应 200：
```json
{ "id": "j-xxxx", "projectId": "p-...", "type": "proxy",
  "state": "running", "progress": 0.42, "error": null,
  "artifacts": [ "proxy/s-aaaa1111.mp4" ], "createdAt": "...", "finishedAt": null }
```
type: proxy|render；state: queued|running|succeeded|failed；progress ∈ [0,1]；error 失败时为字符串。

### 2.14 GET /api/events（SSE）
`Content-Type: text/event-stream`。事件格式：
```
event: job
data: {"jobId":"j-xxxx","state":"running","progress":0.42,"error":null,"artifacts":[]}

event: edl.saved
data: {"projectId":"p-...","version":4}

event: source.ready
data: {"projectId":"p-...","sourceId":"s-aaaa1111","proxyPath":"proxy/s-aaaa1111.mp4"}
```
每 15s 发一行注释心跳 `: ping`。job 事件在状态/进度变化时推送（进度节流 ≥500ms 一次）。

### 2.15 GET /api/media/{projectId}/{**relativePath}
流式返回项目目录内文件（proxy/、audio/、output/、media/），**必须支持 Range 请求**（206 + Content-Range），否则 video 标签 seek 失效。
路径校验：禁止 `..` 与绝对路径穿越，越界 → 400。
Content-Type 按扩展名：mp4→video/mp4，mp3→audio/mpeg，wav→audio/wav，m4a→audio/mp4。
实现提示：Minimal API 用 `Results.File(stream, contentType, enableRangeProcessing: true)` 即可。

### 2.16 POST /api/projects/{id}/export-edl
响应 200：当前 EDL 的 JSON 文件下载（Content-Disposition attachment）。

### 2.17 POST /api/projects/{id}/import-edl
请求：完整 EDL → 校验（同 2.6，但 V10 的 musicPath 文件存在性改为警告不阻断）→ 存新版本。
响应 200：`{ "version": 6 }`。

## 3. 前端 API 客户端约定

- 统一 fetch 封装 `src/api/client.ts`：非 2xx 时解析错误信封抛 `ApiError{code,message,details}`。
- SSE 用原生 EventSource，断线自动重连（EventSource 自带），重连后全量拉一次 jobs 状态兜底。
- 所有 EDL 修改：前端本地先改 store → 防抖 800ms PUT → 成功后用返回 version 更新 store；422 时回滚到上次服务端版本并 toast 显示 details。