// 前端公式自检（03-公式 同一组算例；失败 console.error，仅开发模式调用）
import type { Edl, SpeedSegment } from '../types/edl'
import * as M from './timelineMath'

function near(a: number, b: number, tol = 1e-6): boolean {
  return Math.abs(a - b) <= tol
}

export interface SelfTestResult {
  passed: number
  failed: string[]
}

export function runMathSelfTest(): SelfTestResult {
  const failed: string[] = []
  let passed = 0
  const check = (name: string, ok: boolean) => {
    if (ok) passed++
    else {
      failed.push(name)
      console.error('[selftest] FAIL', name)
    }
  }

  // F1
  check('F1 tickToMs 46100@64', near(M.tickToMs(46100, 64), 720312.5))
  check('F1 tickToMs 6400@64', near(M.tickToMs(6400, 64), 100000))
  check('F1 msToTick roundtrip', near(M.msToTick(720312.5, 64), 46100))

  // F2
  const s1: SpeedSegment = { msRange: [3000, 4000], rate: 0.25 }
  const s2: SpeedSegment = { msRange: [1000, 3000], rate: 1.0 }
  const s3: SpeedSegment = { msRange: [0, 6000], rate: 2.0 }
  const sd: SpeedSegment = { tickRange: [46000, 46300], rate: 0.2, recordFps: 300 }
  check('F2 [3000,4000]@0.25', near(M.segOutDur(s1), 4000))
  check('F2 [1000,3000]@1', near(M.segOutDur(s2), 2000))
  check('F2 [0,6000]@2', near(M.segOutDur(s3), 3000))
  check('F2 demo [46000,46300]@0.2', near(M.segOutDur(sd, 64), 23437.5))

  // 夹具等价 01 §5
  const edl: Edl = {
    version: 3,
    output: { width: 1920, height: 1080, fps: 60 },
    sources: [
      { id: 's-aaaa1111', type: 'mp4', path: 'D:/clips/a.mp4', durationMs: 10000, width: 1920, height: 1080, fps: 60, proxyPath: 'proxy/s-aaaa1111.mp4' },
      { id: 's-bbbb2222', type: 'mp4', path: 'D:/clips/b.mp4', durationMs: 8000, width: 1920, height: 1080, fps: 60, proxyPath: 'proxy/s-bbbb2222.mp4' },
    ],
    clips: [
      {
        id: 'c-cccc3333', sourceId: 's-aaaa1111', order: 0, msStart: 1000, msEnd: 7000, pov: null,
        speedSegments: [
          { msRange: [1000, 3000], rate: 1.0 },
          { msRange: [3000, 4000], rate: 0.25 },
          { msRange: [4000, 7000], rate: 1.0 },
        ],
        killEvents: [{ id: 'k-dddd4444', ms: 3500, label: '击杀' }],
        media: { status: 'ready', mediaPath: 'D:/clips/a.mp4', proxyPath: 'proxy/s-aaaa1111.mp4', audioPath: null, recordedEdlVersion: null },
      },
      {
        id: 'c-eeee5555', sourceId: 's-bbbb2222', order: 1, msStart: 0, msEnd: 6000, pov: null,
        speedSegments: [{ msRange: [0, 6000], rate: 1.0 }],
        killEvents: [],
        media: { status: 'ready', mediaPath: 'D:/clips/b.mp4', proxyPath: 'proxy/s-bbbb2222.mp4', audioPath: null, recordedEdlVersion: null },
      },
    ],
    transitions: [{ betweenClipIds: ['c-cccc3333', 'c-eeee5555'], type: 'fade', durationMs: 400 }],
    audio: { musicPath: 'audio/bgm.mp3', musicOffsetMs: 500, beats: [], gameVolume: 0.3, musicVolume: 0.9, ducking: true },
    overlays: [],
    meta: { name: '示例工程', createdAt: '2026-12-29T12:00:00+08:00', updatedAt: '2026-12-29T12:00:00+08:00' },
  }

  // F3
  check('F3 c1=9000', near(M.clipOutDur(edl, edl.clips[0]), 9000))
  check('F3 c2=6000', near(M.clipOutDur(edl, edl.clips[1]), 6000))

  // F4/F5
  const la = M.computeLayout([5000, 4000, 6000], [400, 600])
  check('F4 A start', la.start[0] === 0 && la.start[1] === 4600 && la.start[2] === 8000)
  check('F4 A total', near(la.total, 14000))
  check('F5 A offsets', near(la.xfadeOffsets[0], 4600) && near(la.xfadeOffsets[1], 8000))

  const lb = M.layout(edl)
  check('F4 B start[1]=8600', near(lb.start[1], 8600))
  check('F4 B total=14600', near(lb.total, 14600))
  check('F5 B offset=8600', near(lb.xfadeOffsets[0], 8600))

  const lc = M.computeLayout([9000, 6000], [0])
  check('F4 C total=15000', near(lc.total, 15000) && near(lc.start[1], 9000))

  // F6
  check('F6 A kill@3500 -> 4000', near(M.sourceToTimeline(edl, 0, 3500), 4000))

  // F8
  const p1 = M.timelineToSource(edl, 4000)
  check('F8 4000 -> 3500@0.25', !!p1 && p1.clipIndex === 0 && near(p1.sourceMs, 3500) && near(p1.rate, 0.25))
  const p2 = M.timelineToSource(edl, 9000)
  check('F8 9000 -> c2 400', !!p2 && p2.clipIndex === 1 && p2.clipId === 'c-eeee5555' && near(p2.sourceMs, 400))
  const p3 = M.timelineToSource(edl, 8700)
  check('F8 overlap 8700 -> c2 100', !!p3 && p3.clipIndex === 1 && near(p3.sourceMs, 100))

  // F7
  check('F7 0.25', M.atempoChain(0.25).join('|') === 'atempo=0.5|atempo=0.5')
  check('F7 0.1', M.atempoChain(0.1).join('|') === 'atempo=0.5|atempo=0.5|atempo=0.5|atempo=0.8')
  check('F7 4', M.atempoChain(4).join('|') === 'atempo=2|atempo=2')
  check('F7 1', M.atempoChain(1).join('|') === '')

  if (failed.length === 0) console.log(`[selftest] math passed: ${passed}`)
  return { passed, failed }
}