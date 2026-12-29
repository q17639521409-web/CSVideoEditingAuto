# 04 FFmpeg 命令模板（渲染器/代理唯一权威，禁止自创滤镜写法）

所有命令经 `FfmpegRunner`（M1-07）执行：Process + ArgumentList（禁 shell 拼接）、RedirectStandardError、
取消时只杀该进程 PID、完整命令记入 ILogger。占位符 `{xxx}` 由编译器替换；秒数保留 3 位小数。

## 1. 探测（导入源时）

```
ffprobe -v quiet -print_format json -show_format -show_streams "{path}"
```
取值：durationMs = format.duration × 1000；width/height = 首个 video 流；
fps = avg_frame_rate 分数求值（"60/1"→60，"30000/1001"→29.97）。
无 video 流 → SOURCE_UNSUPPORTED；进程非 0 退出 → FFPROBE_FAILED。

## 2. 代理生成（proxy 任务）

```
ffmpeg -y -i "{src}" -an -vf "scale=1280:-2,fps={outputFps}" -c:v libx264 -g 1 -crf 20 -preset veryfast "{projDir}/proxy/{sourceId}.mp4"
```
`-g 1` 全 I 帧是帧精确 seek 的关键，禁止改。完成后回填 source.proxyPath（相对路径 `proxy/{sourceId}.mp4`）并推 SSE source.ready。

## 3. 渲染：EDL → 单条 ffmpeg 命令

输入顺序固定：`-i clip0源 -i clip1源 ... [-i 音乐]`（同一源文件被多片段引用时重复 -i，索引按片段序，简化实现）。
M1 不做硬件解码、不做 minterpolate（慢放靠帧复制，可接受）。

### 3.1 每片段视频链（i=片段序，j=速度段序，秒=ms/1000）

```
[{i}:v]trim=start={segStart}:end={segEnd},setpts=(PTS-STARTPTS)/{rate},fps={fps},scale={W}:{H}:force_original_aspect_ratio=decrease,pad={W}:{H}:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v{i}s{j}]
```
单段片段也要走同模板（j=0），然后：
```
[v{i}s0][v{i}s1]...concat=n={段数}:v=1:a=0[v{i}]
```

### 3.2 每片段音频链

```
[{i}:a]atrim=start={segStart}:end={segEnd},asetpts=PTS-STARTPTS{atempo链},volume={gameVolume}[a{i}s{j}]
```
atempo 链按 03-公式 F7 生成（rate=1 省略）。段拼接：
```
[a{i}s0][a{i}s1]...concat=n={段数}:v=0:a=1[ai{i}]
```
**源无音频流**时用静音替代整段（ffprobe 已知）：
```
anullsrc=sample_rate=48000:channel_layout=stereo,atrim=0:{clipOutDur秒},asetpts=PTS-STARTPTS[ai{i}]
```
全部片段游戏声拼接：`[ai0][ai1]...concat=n={片段数}:v=0:a=1[game]`

### 3.3 视频拼接

相邻有转场（tr>0）：`[v{k}][v{k+1}]xfade=transition={type}:duration={tr秒}:offset={F5 offset秒}[vx{k}]`，链式：上一条输出作为下一条左输入。
相邻无转场：参与最终 concat。实现简化：**M1 全链统一用 xfade 处理有转场的对，无转场的对用 concat**——混合时按顺序两两归并（左结合），中间标签命名 [vx0],[vx1]...，最终标签恒为 `[vout]`。
type 映射：EDL 的 6 种即 xfade 原生名（fadewhite 对应"闪白"）。

### 3.4 音乐与混音

有音乐：
```
[{m}:a]adelay={offMs}|{offMs},apad,atrim=0:{total秒},volume={musicVolume}[mus]
```
ducking=true：
```
[mus][game]sidechaincompress=threshold=0.05:ratio=8:attack=20:release=300[mduck]
[mduck][game]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]
```
ducking=false：`[mus][game]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]`
无音乐：`[game]anull[aout]`

### 3.5 输出参数

```
-map "[vout]" -map "[aout]" -r {fps} {编码器参数} -c:a aac -b:a 192k -movflags +faststart -y "{output}.mp4"
```

编码器参数表（探测顺序即降级顺序）：
| 编码器 | 参数 |
|---|---|
| h264_nvenc | `-c:v h264_nvenc -preset p5 -rc vbr -cq 19 -b:v 0` |
| h264_qsv | `-c:v h264_qsv -preset medium -global_quality 19` |
| h264_amf | `-c:v h264_amf -quality balanced -qp_i 18 -qp_p 20` |
| libx264 | `-c:v libx264 -preset medium -crf 18` |

探测：`ffmpeg -hide_banner -encoders` 含名字 → 试编 1 帧：
```
ffmpeg -v error -f lavfi -i color=black:size=320x240:rate=60:duration=0.1 -c:v {enc} {参数} -f null -
```
退出码 0 才可用；结果缓存到 /api/health。渲染中硬编失败 → 自动用 libx264 重跑一次并在 job.error 记警告。

### 3.6 进度

解析 stderr `time=00:00:12.34` → progress = 已编码秒 / total 秒（F4），节流 ≥500ms 推 SSE。

## 4. 黄金样例（单测夹具，对应 01-EDL规范 §5 的 EDL）

输入：`-i a.mp4 -i b.mp4 -i audio/bgm.mp3`；W=1920 H=1080 fps=60；total=14.6s；offset=8.6s。
完整 filter_complex（分号连接，换行仅为可读）：

```
[0:v]trim=start=1:end=3,setpts=(PTS-STARTPTS)/1,fps=60,scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v0s0];
[0:v]trim=start=3:end=4,setpts=(PTS-STARTPTS)/0.25,fps=60,scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v0s1];
[0:v]trim=start=4:end=7,setpts=(PTS-STARTPTS)/1,fps=60,scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v0s2];
[v0s0][v0s1][v0s2]concat=n=3:v=1:a=0[v0];
[1:v]trim=start=0:end=6,setpts=(PTS-STARTPTS)/1,fps=60,scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v1s0];
[v1s0]concat=n=1:v=1:a=0[v1];
[v0][v1]xfade=transition=fade:duration=0.4:offset=8.6[vout];
[0:a]atrim=start=1:end=3,asetpts=PTS-STARTPTS,volume=0.3[a0s0];
[0:a]atrim=start=3:end=4,asetpts=PTS-STARTPTS,atempo=0.5,atempo=0.5,volume=0.3[a0s1];
[0:a]atrim=start=4:end=7,asetpts=PTS-STARTPTS,volume=0.3[a0s2];
[a0s0][a0s1][a0s2]concat=n=3:v=0:a=1[ai0];
[1:a]atrim=start=0:end=6,asetpts=PTS-STARTPTS,volume=0.3[a1s0];
[a1s0]concat=n=1:v=0:a=1[ai1];
[ai0][ai1]concat=n=2:v=0:a=1[game];
[2:a]adelay=500|500,apad,atrim=0:14.6,volume=0.9[mus];
[mus][game]sidechaincompress=threshold=0.05:ratio=8:attack=20:release=300[mduck];
[mduck][game]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]
```

单测断言方式（不做全串相等，避免空白差异脆弱）：
1. 含 `xfade=transition=fade:duration=0.4:offset=8.6`
2. 含 `setpts=(PTS-STARTPTS)/0.25` 与 `atempo=0.5,atempo=0.5`
3. `concat=n=3:v=1:a=0` 与 `concat=n=2:v=0:a=1` 各出现 1 次
4. 含 `adelay=500|500` 与 `atrim=0:14.6`
5. 输入参数顺序为 a.mp4、b.mp4、bgm.mp3
6. 无音乐 EDL 变体：不含 sidechaincompress，含 `[game]anull[aout]`

## 5. 禁止事项

- 禁止 `-vf` 与 `-filter_complex` 混用在同一输出流。
- 禁止改 `-g 1`（代理）、`normalize=0`（混音）、xfade offset 公式。
- 禁止用 shell 字符串拼命令（路径带空格/中文会炸），必须 ArgumentList。
- 渲染失败重试仅 1 次（降级 libx264），再失败置 job failed，不得无限重试。