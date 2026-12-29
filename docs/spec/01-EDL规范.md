# 01 EDL 规范 v1（字段级契约，禁止增删改名）

EDL = 剪辑决策清单，全系统唯一核心数据。前端 TS 类型、后端 C# 类型、磁盘 JSON 三者必须与本文件一致。
JSON 序列化：camelCase；枚举一律小写字符串；ms 允许小数（double）。

## 1. TypeScript 类型（前端 src/frontend/src/types/edl.ts 照抄）

```ts
export type SourceType = "demo" | "mp4";
export type PovMode = "in-eye" | "victim" | "director";
export type ClipStatus = "needs_record" | "recording" | "ready" | "failed";
export type TransitionType = "fade" | "wipeleft" | "slideup" | "circleopen" | "pixelize" | "fadewhite";

export interface Player { steamid: string; name: string }

export interface Source {
  id: string; type: SourceType; path: string;
  // mp4 必填（导入时后端 ffprobe 回填）
  durationMs?: number; width?: number; height?: number; fps?: number;
  proxyPath?: string | null;
  // demo 专属（M2，M1 恒为 undefined）
  tickrate?: number; map?: string; players?: Player[];
}

export interface SpeedSegment {
  tickRange?: [number, number];   // demo 源用，与 msRange 二选一
  msRange?: [number, number];     // mp4 源用，与 tickRange 二选一
  rate: number;
  recordFps?: number;             // demo 专属：60|120|240|300，且 rate = 60/recordFps
}

export interface KillEvent {
  id: string;
  tick?: number; ms?: number;     // demo 用 tick，mp4 用 ms，二选一
  attackerSteamid?: string; victimSteamid?: string;
  weapon?: string; headshot?: boolean; noscope?: boolean; throughSmoke?: boolean;
  label?: string;                 // mp4 手动标记显示名，默认 "击杀"
}

export interface Pov { playerSteamid: string; mode: PovMode }

export interface ClipMedia {
  status: ClipStatus;
  mediaPath: string | null; proxyPath: string | null; audioPath: string | null;
  recordedEdlVersion: number | null;
}

export interface Clip {
  id: string; sourceId: string; order: number;   // order 从 0 起连续无空洞
  tickStart?: number; tickEnd?: number;           // demo 用
  msStart?: number; msEnd?: number;               // mp4 用
  pov?: Pov | null;                               // mp4 恒 null
  speedSegments: SpeedSegment[];
  killEvents: KillEvent[];
  media: ClipMedia;
}

export interface Transition {
  betweenClipIds: [string, string];               // 必须是 order 相邻的两片段
  type: TransitionType; durationMs: number;
}

export interface AudioSettings {
  musicPath: string | null; musicOffsetMs: number;
  beats: number[];                                // M1 恒 []
  gameVolume: number; musicVolume: number;        // [0,1]
  ducking: boolean;
}

export interface Overlay { type: "rain" | "lut" | "vignette"; clipId: string; intensity: number }

export interface Edl {
  version: number;
  output: { width: number; height: number; fps: number };
  sources: Source[]; clips: Clip[]; transitions: Transition[];
  audio: AudioSettings;
  overlays: Overlay[];                            // M1 恒 []
  meta: { name: string; createdAt: string; updatedAt: string };  // ISO8601
}
```

## 2. C# 类型（后端 app/Edl/EdlModels.cs 照抄）

```csharp
namespace CsVideoEditing.Edl;

public static class EdlConstants {
    public static readonly string[] SourceTypes = ["demo", "mp4"];
    public static readonly string[] PovModes = ["in-eye", "victim", "director"];
    public static readonly string[] ClipStatuses = ["needs_record", "recording", "ready", "failed"];
    public static readonly string[] TransitionTypes = ["fade", "wipeleft", "slideup", "circleopen", "pixelize", "fadewhite"];
    public static readonly int[] RecordFpsAllowed = [60, 120, 240, 300];
}

public record Player(string Steamid, string Name);

public record Source(string Id, string Type, string Path) {
    public double? DurationMs { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public double? Fps { get; init; }
    public string? ProxyPath { get; init; }
    public int? Tickrate { get; init; }
    public string? Map { get; init; }
    public List<Player>? Players { get; init; }
}

public record SpeedSegment(double Rate) {
    public long[]? TickRange { get; init; }
    public double[]? MsRange { get; init; }
    public int? RecordFps { get; init; }
}

public record KillEvent(string Id) {
    public long? Tick { get; init; }
    public double? Ms { get; init; }
    public string? AttackerSteamid { get; init; }
    public string? VictimSteamid { get; init; }
    public string? Weapon { get; init; }
    public bool? Headshot { get; init; }
    public bool? Noscope { get; init; }
}
```

（接上，同一文件继续）

```csharp
public record Pov(string PlayerSteamid, string Mode);

public record ClipMedia(string Status) {
    public string? MediaPath { get; init; }
    public string? ProxyPath { get; init; }
    public string? AudioPath { get; init; }
    public int? RecordedEdlVersion { get; init; }
}

public record Clip(string Id, string SourceId, int Order) {
    public long? TickStart { get; init; }
    public long? TickEnd { get; init; }
    public double? MsStart { get; init; }
    public double? MsEnd { get; init; }
    public Pov? Pov { get; init; }
    public List<SpeedSegment> SpeedSegments { get; init; } = [];
    public List<KillEvent> KillEvents { get; init; } = [];
    public ClipMedia Media { get; init; } = new("needs_record");
}

public record Transition(string Type, double DurationMs) {
    public string[] BetweenClipIds { get; init; } = [];
}

public record AudioSettings {
    public string? MusicPath { get; init; }
    public double MusicOffsetMs { get; init; }
    public List<double> Beats { get; init; } = [];
    public double GameVolume { get; init; } = 0.3;
    public double MusicVolume { get; init; } = 0.9;
    public bool Ducking { get; init; } = true;
}

public record Overlay(string Type, string ClipId, double Intensity);

public record OutputSettings(int Width, int Height, int Fps);

public record EdlMeta(string Name, string CreatedAt, string UpdatedAt);

public record EdlDoc(int Version, OutputSettings Output, EdlMeta Meta) {
    public List<Source> Sources { get; init; } = [];
    public List<Clip> Clips { get; init; } = [];
    public List<Transition> Transitions { get; init; } = [];
    public AudioSettings Audio { get; init; } = new();
    public List<Overlay> Overlays { get; init; } = [];
}
```

序列化配置（Program.cs）：
```csharp
builder.Services.ConfigureHttpJsonOptions(o => {
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.PropertyNameCaseInsensitive = true;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
```

## 3. 校验规则（PUT /edl 时逐条执行，全部错误一次性返回）

| 编号 | 规则 | 错误 path 示例 |
|---|---|---|
| V1 | id 全局唯一（sources/clips/killEvents 各自集合内） | clips[2].id |
| V2 | clip.sourceId 必须存在；order 从 0 连续无重复 | clips[1].order |
| V3 | demo 源 clip：tickStart/tickEnd 必填且 tickStart<tickEnd，msStart/msEnd 必为 null；mp4 源相反；msEnd ≤ source.durationMs | clips[0].msEnd |
| V4 | rate ∈ [0.1, 4.0]；demo 源 rate ≤ 1 且 recordFps ∈ {60,120,240,300} 且 rate=60/recordFps（误差<1e-6）；mp4 源 recordFps 必为 null | clips[0].speedSegments[1].rate |
| V5 | speedSegments 按源时间升序、首尾相接覆盖整个裁剪区间、不重叠不空洞；每段 range 类型与源类型匹配（demo=tickRange，mp4=msRange） | clips[0].speedSegments[2].msRange |
| V6 | killEvent：demo 用 tick、mp4 用 ms，且落在裁剪区间内 | clips[0].killEvents[0].ms |
| V7 | mp4 源 clip.pov 必为 null；demo 源 pov.mode ∈ PovModes | clips[0].pov |
| V8 | transition.betweenClipIds 恰为 order 相邻两片段（前,后）；同一对片段最多 1 个转场；type ∈ TransitionTypes | transitions[0].betweenClipIds |
| V9 | transition.durationMs ∈ (0, min(前片段输出时长, 后片段输出时长)/2]（输出时长见 03-公式 F3） | transitions[0].durationMs |
| V10 | audio.gameVolume/musicVolume ∈ [0,1]；musicOffsetMs ≥ 0；musicPath 非 null 时文件必须存在 | audio.musicPath |
| V11 | output：width/height ∈ [640,3840] 偶数；fps ∈ {30,60}（M1） | output.fps |
| V12 | M1 限制：sources 全部 type=mp4；overlays=[]；audio.beats=[] | sources[0].type |

校验失败 → HTTP 422 + 错误信封（见 02-API契约），details 数组含每条 `{path, rule:"V5", reason}`。

## 4. mp4 clip 的 media 约定（M1）

mp4 源不需要录制：创建 clip 时后端自动填
`media = { status:"ready", mediaPath: source.path, proxyPath: source.proxyPath, audioPath: null, recordedEdlVersion: null }`。
source.proxyPath 未就绪（代理任务进行中）时 clip.media.status 仍为 "ready"，但前端按 source.proxyPath 是否为 null 显示"代理生成中"。

## 5. 完整合法示例（tests 夹具 edl-valid-1.json 照抄）

两个 mp4 片段 + 1 个转场 + 音乐。源 s1 时长 10000ms、s2 时长 8000ms（ffprobe 值此处为假定）。

```json
{
  "version": 3,
  "output": { "width": 1920, "height": 1080, "fps": 60 },
  "sources": [
    { "id": "s-aaaa1111", "type": "mp4", "path": "D:/clips/a.mp4",
      "durationMs": 10000, "width": 1920, "height": 1080, "fps": 60,
      "proxyPath": "proxy/s-aaaa1111.mp4" },
    { "id": "s-bbbb2222", "type": "mp4", "path": "D:/clips/b.mp4",
      "durationMs": 8000, "width": 1920, "height": 1080, "fps": 60,
      "proxyPath": "proxy/s-bbbb2222.mp4" }
  ],
  "clips": [
    { "id": "c-cccc3333", "sourceId": "s-aaaa1111", "order": 0,
      "msStart": 1000, "msEnd": 7000, "pov": null,
      "speedSegments": [
        { "msRange": [1000, 3000], "rate": 1.0 },
        { "msRange": [3000, 4000], "rate": 0.25 },
        { "msRange": [4000, 7000], "rate": 1.0 }
      ],
      "killEvents": [ { "id": "k-dddd4444", "ms": 3500, "label": "击杀" } ],
      "media": { "status": "ready", "mediaPath": "D:/clips/a.mp4",
                 "proxyPath": "proxy/s-aaaa1111.mp4", "audioPath": null,
                 "recordedEdlVersion": null } },
    { "id": "c-eeee5555", "sourceId": "s-bbbb2222", "order": 1,
      "msStart": 0, "msEnd": 6000, "pov": null,
      "speedSegments": [ { "msRange": [0, 6000], "rate": 1.0 } ],
      "killEvents": [],
      "media": { "status": "ready", "mediaPath": "D:/clips/b.mp4",
                 "proxyPath": "proxy/s-bbbb2222.mp4", "audioPath": null,
                 "recordedEdlVersion": null } }
  ],
  "transitions": [
    { "betweenClipIds": ["c-cccc3333", "c-eeee5555"], "type": "fade", "durationMs": 400 }
  ],
  "audio": { "musicPath": "audio/bgm.mp3", "musicOffsetMs": 500, "beats": [],
             "gameVolume": 0.3, "musicVolume": 0.9, "ducking": true },
  "overlays": [],
  "meta": { "name": "示例工程", "createdAt": "2026-12-29T12:00:00+08:00",
            "updatedAt": "2026-12-29T12:00:00+08:00" }
}
```

本示例的输出时长（供测试断言，推导见 03-公式）：
- c1 输出 = 2000 + 1000/0.25 + 3000 = **9000ms**；c2 输出 = **6000ms**
- 总时长 = 9000 + 6000 − 400 = **14600ms**；c2 时间线起点 = **8600ms**
- k-dddd4444 输出位置 = 2000 + (3500−3000)/0.25 = **4000ms**