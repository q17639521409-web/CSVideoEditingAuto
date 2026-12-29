// clipOps 纯函数自检（不引入测试框架；仅 DEV 在 main.ts 调用，失败 console.error）
import type { Edl } from '../types/edl'
import {
  addTransition, appendClipFromSource, isSegmentsContiguous, reorderClip, rippleDelete, splitClipAtSource,
  splitSegment, trimClip, transitionLimitMs
} from './clipOps'
import { clipOutDur, layout } from './timelineMath'

function makeSampleEdl(): Edl {
  return {
    version: 3,
    output: { width: 1920, height: 1080, fps: 60 },
    sources: [
      { id: 's1', type: 'mp4', path: 'D:/clips/a.mp4', durationMs: 10000, proxyPath: 'proxy/s1.mp4' },
      { id: 's2', type: 'mp4', path: 'D:/clips/b.mp4', durationMs: 8000, proxyPath: 'proxy/s2.mp4' }
    ],
    clips: [
      {
        id: 'c1', sourceId: 's1', order: 0, msStart: 1000, msEnd: 7000, pov: null,
        speedSegments: [
          { msRange: [1000, 3000], rate: 1.0 },
          { msRange: [3000, 4000], rate: 0.25 },
          { msRange: [4000, 7000], rate: 1.0 }
        ],
        killEvents: [{ id: 'k1', ms: 3500, label: '击杀' }],
        media: { status: 'ready', mediaPath: 'D:/clips/a.mp4', proxyPath: 'proxy/s1.mp4', audioPath: null, recordedEdlVersion: null }
      },
      {
        id: 'c2', sourceId: 's2', order: 1, msStart: 0, msEnd: 6000, pov: null,
        speedSegments: [{ msRange: [0, 6000], rate: 1.0 }],
        killEvents: [],
        media: { status: 'ready', mediaPath: 'D:/clips/b.mp4', proxyPath: 'proxy/s2.mp4', audioPath: null, recordedEdlVersion: null }
      }
    ],
    transitions: [{ betweenClipIds: ['c1', 'c2'], type: 'fade', durationMs: 400 }],
    audio: { musicPath: null, musicOffsetMs: 0, beats: [], gameVolume: 0.3, musicVolume: 0.9, ducking: true },
    overlays: [],
    meta: { name: '示例', createdAt: '', updatedAt: '' }
  }
}

export function runClipOpsSelfTest(): void {
  const errs: string[] = []
  const ok = (cond: boolean, msg: string) => {
    if (!cond) errs.push(msg)
  }

  // 基线：夹具总时长 14600
  const base = makeSampleEdl()
  ok(Math.abs(layout(base).total - 14600) < 1e-6, `基线总时长应为 14600，实际 ${layout(base).total}`)

  // 1. 裁剪 [1500,5000]：三段截断、击杀保留、连续覆盖
  const t1 = trimClip(base, 'c1', 1500, 5000)
  const c1a = t1.clips.find((c) => c.id === 'c1')!
  ok(c1a.msStart === 1500 && c1a.msEnd === 5000, '裁剪后 msStart/msEnd 应为 1500/5000')
  ok(
    c1a.speedSegments.length === 3 &&
      c1a.speedSegments[0].msRange![0] === 1500 && c1a.speedSegments[0].msRange![1] === 3000 &&
      c1a.speedSegments[2].msRange![0] === 4000 && c1a.speedSegments[2].msRange![1] === 5000,
    '裁剪后速度段应截断为 [1500,3000],[3000,4000],[4000,5000]'
  )
  ok(isSegmentsContiguous(c1a.speedSegments, 1500, 5000), '裁剪后速度段必须连续覆盖（V5）')
  ok(c1a.killEvents.length === 1, '裁剪到 5000 后 3500 击杀应保留')

  // 2. 裁剪 [4000,7000]：前两段空交集删除，击杀丢失
  const t2 = trimClip(base, 'c1', 4000, 7000)
  const c1b = t2.clips.find((c) => c.id === 'c1')!
  ok(c1b.speedSegments.length === 1 && c1b.speedSegments[0].rate === 1, '裁剪 [4000,7000] 后应只剩 1 段 rate=1')
  ok(c1b.killEvents.length === 0, '裁剪 [4000,7000] 后击杀 3500 应被删除')
  ok(isSegmentsContiguous(c1b.speedSegments, 4000, 7000), '裁剪后速度段必须连续覆盖（V5）')

  // 3. 分割 sourceMs=3500：跨界慢放段拆分；击杀 3500 归左；右片段 order=1，c2 order=2；转场 [右,c2]
  const sp = splitClipAtSource(base, 'c1', 3500)
  const left = sp.clips.find((c) => c.id === 'c1')!
  const right = sp.clips.find((c) => c.order === 1 && c.id !== 'c1')!
  const c2 = sp.clips.find((c) => c.id === 'c2')!
  ok(left.msStart === 1000 && left.msEnd === 3500, '分割后左片段应为 [1000,3500]')
  ok(right.msStart === 3500 && right.msEnd === 7000, '右片段应为 [3500,7000]')
  ok(left.speedSegments.length === 2 && left.speedSegments[1].msRange![1] === 3500 && left.speedSegments[1].rate === 0.25, '左片段慢放段应截断至 3500')
  ok(right.speedSegments.length === 2 && right.speedSegments[0].msRange![0] === 3500 && right.speedSegments[0].rate === 0.25, '右片段慢放段应从 3500 开始')
  ok(isSegmentsContiguous(left.speedSegments, 1000, 3500) && isSegmentsContiguous(right.speedSegments, 3500, 7000), '分割后两侧速度段必须连续（V5）')
  ok(left.killEvents.length === 1, '击杀 3500 应归属左片段')
  ok(right.killEvents.length === 0, '右片段不应有击杀')
  ok(c2.order === 2, '原 c2 order 应变为 2')
  ok(sp.transitions.length === 1 && sp.transitions[0].betweenClipIds[0] === right.id && sp.transitions[0].betweenClipIds[1] === 'c2', '转场应变为 [右片段, c2]')
  ok(Math.abs(layout(sp).total - layout(base).total) < 1e-6, '分割不应改变总时长')

  // 4. 波纹删除 c1：c2 order=0；涉及转场删除
  const del = rippleDelete(base, 'c1')
  ok(del.clips.length === 1 && del.clips[0].order === 0 && del.clips[0].id === 'c2', '波纹删除后 c2 应为唯一片段 order=0')
  ok(del.transitions.length === 0, '波纹删除后涉及转场应被删除')
  ok(Math.abs(layout(del).total - 6000) < 1e-6, '删除后总时长应为 6000')

  // 5. 速度段分割：在 2500 切第一段
  const ss = splitSegment(base, 'c1', 0, 2500)
  const segs = ss.clips.find((c) => c.id === 'c1')!.speedSegments
  ok(segs.length === 4 && segs[0].msRange![1] === 2500 && segs[1].msRange![0] === 2500 && segs[1].rate === 1, '速度段分割应为 4 段且 rate 不变')
  ok(isSegmentsContiguous(segs, 1000, 7000), '速度段分割后必须连续（V5）')

  // 6. 换序：c1 移到 index 1 → 转场清理（不再相邻）
  const ro = reorderClip(base, 'c1', 1)
  ok(ro.clips.find((c) => c.id === 'c1')!.order === 1 && ro.clips.find((c) => c.id === 'c2')!.order === 0, '换序后 order 应正确')
  ok(ro.transitions.length === 0, '换序后原相接对不再相邻，转场应被清理')

  // 7. 追加源 + 转场上限
  const ap = appendClipFromSource(base, base.sources[1])
  ok(ap.clips.length === 3 && ap.clips[2].order === 2 && ap.clips[2].media.status === 'ready', '追加源应生成 ready 片段')
  ok(Math.abs(transitionLimitMs(base, 'c1', 'c2') - 3000) < 1e-6, '转场上限应为 min(9000,6000)/2=3000')
  const tr = addTransition(base, 'c1', 'c2', 'fade', 400)
  ok(tr.transitions.length === 1, '重复添加同一对转场应忽略')
  const trBig = addTransition(base, 'c1', 'c2', 'fade', 99999)
  ok(!trBig.transitions.some((t) => t.durationMs > 3000), '超长转场应被 clamp 到上限')
  ok(Math.abs(clipOutDur(base, base.clips[0]) - 9000) < 1e-6, 'c1 输出时长应为 9000')

  if (errs.length > 0) {
    console.error('[selftest:clipOps] 失败:\n' + errs.join('\n'))
  } else {
    console.info('[selftest:clipOps] 全部通过')
  }
}