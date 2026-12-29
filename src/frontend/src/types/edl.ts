// EDL 类型（01-EDL规范 §1 照抄，禁止增删改名）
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