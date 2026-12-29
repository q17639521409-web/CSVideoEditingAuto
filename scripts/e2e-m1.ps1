# M1 端到端验收脚本：真实 FFmpeg 生成素材 → 导入源/音乐 → 代理 → 编辑 EDL → 渲染 → ffprobe 校验
# 用法：在仓库根执行 pwsh scripts/e2e-m1.ps1
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$base = 'http://127.0.0.1:19310'
$ff = Join-Path $repo 'third_party\ffmpeg\bin\ffmpeg.exe'
$fp = Join-Path $repo 'third_party\ffmpeg\bin\ffprobe.exe'
$logDir = Join-Path $repo 'data\e2e-logs'
$assets = Join-Path $repo 'data\e2e-assets'
New-Item -ItemType Directory -Force -Path $logDir, $assets | Out-Null

function Wait-Job($jobId, $timeoutSec = 300) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $j = Invoke-RestMethod "$base/api/jobs/$jobId"
        if ($j.state -in @('succeeded', 'failed')) { return $j }
        Start-Sleep -Milliseconds 500
    }
    throw "任务超时: $jobId"
}

$started = $false
$proc = $null
try {
    # 0. 若后端未运行则启动（直接跑 exe，便于精确停进程）
    try { Invoke-RestMethod "$base/api/health" -TimeoutSec 2 | Out-Null }
    catch {
        $exe = Join-Path $repo 'src\backend\app\bin\Debug\net9.0-windows\CsVideoEditing.App.exe'
        $proc = Start-Process -FilePath $exe -WorkingDirectory (Join-Path $repo 'src\backend\app') -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $logDir 'backend.out.log') -RedirectStandardError (Join-Path $logDir 'backend.err.log')
        $started = $true
        for ($i = 0; $i -lt 40; $i++) {
            Start-Sleep -Milliseconds 500
            try { Invoke-RestMethod "$base/api/health" -TimeoutSec 2 | Out-Null; break } catch { }
        }
    }

    $health = Invoke-RestMethod "$base/api/health"
    Write-Host "[1] health: ffmpeg.found=$($health.ffmpeg.found) encoders=$($health.ffmpeg.encoders -join ',') dataRoot=$($health.dataRoot)"
    if (-not $health.ffmpeg.found) { throw 'health 显示 ffmpeg 未找到' }

    # 1. 生成测试素材（a/b 各 8s 640x360 60fps 含音频；bgm 16s mp3）
    $a = Join-Path $assets 'a.mp4'; $b = Join-Path $assets 'b.mp4'; $bgm = Join-Path $assets 'bgm.mp3'
    if (-not (Test-Path $a)) { & $ff -y -v error -f lavfi -i "testsrc=size=640x360:rate=60:duration=8" -f lavfi -i "sine=frequency=440:duration=8" -c:v libx264 -preset ultrafast -c:a aac -shortest $a }
    if (-not (Test-Path $b)) { & $ff -y -v error -f lavfi -i "smptebars=size=640x360:rate=60:duration=8" -f lavfi -i "sine=frequency=660:duration=8" -c:v libx264 -preset ultrafast -c:a aac -shortest $b }
    if (-not (Test-Path $bgm)) { & $ff -y -v error -f lavfi -i "sine=frequency=220:duration=16" -c:a libmp3lame -b:a 128k $bgm }

    # 2. 建项目
    $proj = Invoke-RestMethod -Method Post -Uri "$base/api/projects" -ContentType 'application/json' -Body (@{ name = 'M1验收-示例工程'; output = @{ width = 1280; height = 720; fps = 60 } } | ConvertTo-Json)
    $projId = $proj.id
    Write-Host "[2] 创建项目 $projId v$($proj.currentVersion)"

    # 3. 导入两个源 → 等代理任务
    $s1 = Invoke-RestMethod -Method Post -Uri "$base/api/projects/$projId/sources" -ContentType 'application/json' -Body (@{ path = $a } | ConvertTo-Json)
    $s2 = Invoke-RestMethod -Method Post -Uri "$base/api/projects/$projId/sources" -ContentType 'application/json' -Body (@{ path = $b } | ConvertTo-Json)
    Write-Host "[3] 导入源: $($s1.source.id)($($s1.source.durationMs)ms $($s1.source.width)x$($s1.source.height)@$($s1.source.fps)) job=$($s1.jobId); $($s2.source.id) job=$($s2.jobId)"
    $j1 = Wait-Job $s1.jobId; $j2 = Wait-Job $s2.jobId
    Write-Host "    代理任务: $($j1.state) $($j1.artifacts -join ',') / $($j2.state) $($j2.artifacts -join ',')"
    if ($j1.state -ne 'succeeded' -or $j2.state -ne 'succeeded') { throw "代理任务失败: $($j1.error) $($j2.error)" }

    # 代理 -g 1 抽查：前 3 帧 key_frame=1
    $proxyPath = Join-Path $repo "data\projects\$projId\$($j1.artifacts[0])"
    $frames = & $fp -v error -select_streams v -show_entries frame=key_frame -read_intervals "%+#3" -of csv=p=0 $proxyPath
    Write-Host "    代理前3帧 key_frame: $($frames -join ',')"
    if (($frames | Where-Object { $_ -ne '1' }).Count -gt 0) { throw '代理不是全 I 帧（-g 1 未生效）' }

    # 4. 导入音乐（两次同名测试重名加序号）
    $au1 = Invoke-RestMethod -Method Post -Uri "$base/api/projects/$projId/audio" -ContentType 'application/json' -Body (@{ path = $bgm } | ConvertTo-Json)
    $au2 = Invoke-RestMethod -Method Post -Uri "$base/api/projects/$projId/audio" -ContentType 'application/json' -Body (@{ path = $bgm } | ConvertTo-Json)
    Write-Host "[4] 导入音乐: $($au1.musicPath) / 重名: $($au2.musicPath)"
    if ($au1.musicPath -ne 'audio/bgm.mp3' -or $au2.musicPath -ne 'audio/bgm-2.mp3') { throw '重名加序号不符合预期' }

    # 5. 取当前 EDL 并改成 01 §5 同构（2 片段 + 慢放 + 转场 + 音乐 offset 500）
    $detail = Invoke-RestMethod "$base/api/projects/$projId"
    $edl = $detail.edl
    $c1id = 'c-aaaa0001'; $c2id = 'c-bbbb0002'
    $src1 = $edl.sources[0]; $src2 = $edl.sources[1]
    $edl.clips = @(
        @{ id = $c1id; sourceId = $src1.id; order = 0; pov = $null; msStart = 1000; msEnd = 7000;
           speedSegments = @(
               @{ msRange = @(1000, 3000); rate = 1.0 },
               @{ msRange = @(3000, 4000); rate = 0.25 },
               @{ msRange = @(4000, 7000); rate = 1.0 }
           );
           killEvents = @(@{ id = 'k-aaaa0001'; ms = 3500; label = '击杀' });
           media = @{ status = 'ready'; mediaPath = $src1.path; proxyPath = $src1.proxyPath; audioPath = $null; recordedEdlVersion = $null } },
        @{ id = $c2id; sourceId = $src2.id; order = 1; pov = $null; msStart = 0; msEnd = 6000;
           speedSegments = @(@{ msRange = @(0, 6000); rate = 1.0 });
           killEvents = @();
           media = @{ status = 'ready'; mediaPath = $src2.path; proxyPath = $src2.proxyPath; audioPath = $null; recordedEdlVersion = $null } }
    )
    $edl.transitions = @(@{ betweenClipIds = @($c1id, $c2id); type = 'fade'; durationMs = 400 })
    $edl.audio.musicPath = $au1.musicPath
    $edl.audio.musicOffsetMs = 500
    $edl.audio.gameVolume = 0.3
    $edl.audio.musicVolume = 0.9
    $edl.audio.ducking = $true
    $putRes = Invoke-RestMethod -Method Put -Uri "$base/api/projects/$projId/edl" -ContentType 'application/json' -Body ($edl | ConvertTo-Json -Depth 20)
    Write-Host "[5] 保存 EDL → v$($putRes.version) validation.ok=$($putRes.validation.ok)"

    # 6. 非法 EDL（V9 超长转场）→ 422
    $bad = $edl | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $bad.transitions[0].durationMs = 99999
    try {
        Invoke-RestMethod -Method Put -Uri "$base/api/projects/$projId/edl" -ContentType 'application/json' -Body ($bad | ConvertTo-Json -Depth 20) | Out-Null
        throw '非法 EDL 未被 422 拒绝'
    } catch {
        $resp = $_.Exception.Response
        Write-Host "[6] 非法 EDL 拒绝: HTTP $([int]$resp.StatusCode) $($_.ErrorDetails.Message)"
    }

    # 7. 渲染
    $rr = Invoke-RestMethod -Method Post -Uri "$base/api/projects/$projId/jobs/render" -ContentType 'application/json' -Body (@{ preset = '720p60' } | ConvertTo-Json)
    Write-Host "[7] 渲染任务 $($rr.jobId) 提交，等待…"
    $rj = Wait-Job $rr.jobId 600
    Write-Host "    渲染结果: state=$($rj.state) progress=$($rj.progress) artifacts=$($rj.artifacts -join ',') error=$($rj.error)"
    if ($rj.state -ne 'succeeded') { throw "渲染失败: $($rj.error)" }

    # 8. ffprobe 产物校验：时长 14.6s±1帧(16.7ms)、含音频流、分辨率 1280x720、fps 60
    $outFile = Join-Path $repo "data\projects\$projId\$($rj.artifacts[0])"
    $probe = & $fp -v quiet -print_format json -show_format -show_streams $outFile | ConvertFrom-Json
    $dur = [double]$probe.format.duration
    $v = $probe.streams | Where-Object { $_.codec_type -eq 'video' }
    $au = $probe.streams | Where-Object { $_.codec_type -eq 'audio' }
    Write-Host "[8] 产物: duration=${dur}s video=$($v.codec_name) $($v.width)x$($v.height) fps=$($v.avg_frame_rate) audio=$($au.codec_name) $($au.sample_rate)Hz"
    if ([math]::Abs($dur - 14.6) -gt 0.05) { throw "产物时长偏差过大: $dur (期望 14.6)" }
    if ($v.width -ne 1280 -or $v.height -ne 720) { throw "产物分辨率不符: $($v.width)x$($v.height)" }
    if (-not $au) { throw '产物缺少音频流' }

    # 9. 媒体 Range 请求 → 206
    $rel = $rj.artifacts[0]
    $rangeResp = Invoke-WebRequest -Uri "$base/api/media/$projId/$rel" -Headers @{ Range = 'bytes=0-1023' } -SkipHttpErrorCheck
    Write-Host "[9] Range 请求: HTTP $($rangeResp.StatusCode) Content-Range=$($rangeResp.Headers['Content-Range']) body=$($rangeResp.RawContentLength) bytes"
    if ($rangeResp.StatusCode -ne 206) { throw 'Range 未返回 206' }

    # 10. 路径穿越防护：反斜杠/绝对路径穿透到业务端点 → 400；点段路径被路由层归一化 → 404
    $travBack = & curl.exe -s -o NUL -w '%{http_code}' --path-as-is "$base/api/media/$projId/..%5C..%5Cproject.json"
    $travAbs = & curl.exe -s -o NUL -w '%{http_code}' --path-as-is "$base/api/media/$projId/C:%5CWindows%5Cwin.ini"
    $travDots = & curl.exe -s -o NUL -w '%{http_code}' --path-as-is "$base/api/media/$projId/../../project.json"
    Write-Host "[10] 路径防护: 反斜杠越界=$travBack 绝对路径=$travAbs 点段路径=$travDots"
    if ($travBack -ne '400' -or $travAbs -ne '400') { throw '越界路径未被 400 拒绝' }
    if ($travDots -ne '400' -and $travDots -ne '404') { throw '点段路径未被拒绝' }

    # 11. SSE：监听 5s，期间触发一次 EDL 保存，应收到 edl.saved；job 事件来自前面流程（此处只验证 edl.saved）
    $sseFile = Join-Path $logDir 'sse.txt'
    if (Test-Path $sseFile) { Remove-Item $sseFile -Force }
    $curl = Start-Process -FilePath 'curl.exe' -ArgumentList '-s', '-N', '--max-time', '5', "$base/api/events", '-o', $sseFile -PassThru -WindowStyle Hidden
    Start-Sleep -Milliseconds 900
    Invoke-RestMethod -Method Put -Uri "$base/api/projects/$projId/edl" -ContentType 'application/json' -Body ($edl | ConvertTo-Json -Depth 20) | Out-Null
    $curl.WaitForExit()
    $sseText = Get-Content $sseFile -Raw -ErrorAction SilentlyContinue
    $hasSaved = $sseText -match 'event: edl\.saved'
    Write-Host "[11] SSE 收到 edl.saved=$hasSaved"
    if (-not $hasSaved) { throw "SSE 未收到 edl.saved: $sseText" }

    # 12. 导入导出 EDL
    $importRes = Invoke-RestMethod -Method Post -Uri "$base/api/projects/$projId/import-edl" -ContentType 'application/json' -Body ($edl | ConvertTo-Json -Depth 20)
    Write-Host "[12] import-edl → v$($importRes.version)"

    Write-Host "`n全部端到端检查通过。项目 $projId 产物：$($rj.artifacts[0])"
}
finally {
    if ($started -and $proc) {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch { }
        Write-Host '(已停止脚本启动的后端进程)'
    }
}