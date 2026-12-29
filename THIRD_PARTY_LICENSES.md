# 第三方依赖与许可证清单（THIRD_PARTY_LICENSES）

> 商用合规提示：本项目仅复用/依赖宽松协议组件（MIT / BSD / Apache-2.0）；FFmpeg 为独立进程调用，所用的 gyan.dev essentials 构建为 **GPL v3**，对外分发成片不受影响，但若随软件一起分发 ffmpeg 可执行文件需遵守 GPL v3（或改用 LGPL 构建 / 让用户自行安装）。M2 引入的任何新依赖（如 demoparser2、librosa 等）须在引入时补充到本表。

## 运行期依赖（M1 当前全部）

| 名称 | 版本 | 协议 | 链接 | 用途 |
|---|---|---|---|---|
| .NET / ASP.NET Core | 9.0 | MIT | https://github.com/dotnet/aspnetcore | 后端服务 |
| FFmpeg / ffprobe | 9.1-essentials（gyan.dev 构建，未入库，third_party/ffmpeg） | GPL v3（构建） | https://ffmpeg.org / https://www.gyan.dev/ffmpeg/builds/ | 转码、代理、渲染（独立进程调用，ArgumentList 传参） |
| Vue | ^3.5.13 | MIT | https://github.com/vuejs/core | 前端框架 |
| Vue Router | ^4.6.5 | MIT | https://github.com/vuejs/router | 前端路由 |
| Pinia | ^2.3.1 | MIT | https://github.com/vuejs/pinia | 前端状态管理 |
| Konva | ^9.3.22 | MIT | https://github.com/konvajs/konva | 时间线 Canvas 绘制 |
| vue-konva | ^3.4.0 | MIT | https://github.com/konvajs/vue-konva | Konva 的 Vue 封装（已安装，M1 时间线使用原生 Konva API） |
| wavesurfer.js | ^7.12.12 | BSD-3-Clause | https://github.com/katspaugh/wavesurfer.js | 音乐轨波形展示 |

## 开发/构建期依赖

| 名称 | 版本 | 协议 | 链接 |
|---|---|---|---|
| Vite | ^6.3.5 | MIT | https://github.com/vitejs/vite |
| @vitejs/plugin-vue | ^5.2.3 | MIT | https://github.com/vitejs/vite-plugin-vue |
| TypeScript | ~5.6.3 | Apache-2.0 | https://github.com/microsoft/TypeScript |
| vue-tsc | ^2.2.8 | MIT | https://github.com/vuejs/language-tools |
| @vue/tsconfig | ^0.7.0 | MIT | https://github.com/vuejs/tsconfig |
| xunit | 2.9.2 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.runner.visualstudio | 2.8.2 | Apache-2.0 | https://github.com/xunit/visualstudio.xunit |
| Microsoft.NET.Test.Sdk | 17.12.0 | MIT | https://github.com/microsoft/vstest |

## M2 规划引入（尚未引入，引入时再核对协议）

| 名称 | 协议（待复核） | 用途 |
|---|---|---|
| demoparser2 | MIT | CS2 demo 解析（击杀事件/玩家信息） |
| librosa | ISC | 音乐节拍检测（Python 边车） |
| HLAE（仅用户本机录制工具，不随软件分发） | — | 引擎内真慢放录制 |

注：Node.js（v22，MIT）、npm 等工具链不随产物分发，不列入随附清单。