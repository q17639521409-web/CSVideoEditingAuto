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

## Python 边车运行期依赖（M2-01 引入，src/sidecar/.venv，由后端懒启动）

| 名称 | 版本 | 协议 | 链接 | 用途 |
|---|---|---|---|---|
| FastAPI | 0.170.1 | MIT | https://github.com/fastapi/fastapi | 边车 HTTP 服务 |
| Uvicorn | 0.58.0 | BSD-3-Clause | https://github.com/encode/uvicorn | ASGI 服务器（127.0.0.1） |
| Starlette | 1.11.2 | BSD-3-Clause | https://github.com/encode/starlette | FastAPI 底层 |
| Pydantic | 2.14.4 | MIT | https://github.com/pydantic/pydantic | 请求体校验 |
| demoparser2 | 0.42.2 | MIT | https://github.com/LaihoE/demoparser | CS2 demo 解析（对应 Rust 内核 demoparser2） |
| librosa | 1.1.0 | ISC | https://github.com/librosa/librosa | 音乐节拍/起音检测 |
| NumPy | 2.5.5 | BSD-3-Clause | https://github.com/numpy/numpy | 数值计算（librosa 依赖） |
| SciPy | 1.18.1 | BSD-3-Clause | https://github.com/scipy/scipy | 信号处理（librosa 依赖） |
| soundfile | 0.14.0 | BSD-3-Clause | https://github.com/bastibe/python-soundfile | 音频读写（librosa 依赖） |
| soxr | 1.2.0 | LGPL-2.1 | https://github.com/dofuuz/python-soxr | 重采样（librosa 依赖，动态链接 libsoxr） |
| numba | 0.68.1 | BSD-2-Clause | https://github.com/numba/numba | JIT（librosa 依赖） |
| llvmlite | 0.50.0 | BSD-2-Clause | https://github.com/numba/llvmlite | numba 依赖 |
| scikit-learn | 1.10.0 | BSD-3-Clause | https://github.com/scikit-learn/scikit-learn | librosa 依赖 |
| pandas | 3.1.2 | BSD-3-Clause | https://github.com/pandas-dev/pandas | demoparser2 返回表 |
| polars | 2.2.0 | MIT | https://github.com/pola-rs/polars | demoparser2 依赖 |
| pyarrow | 27.0.0 | Apache-2.0 | https://github.com/apache/arrow | demoparser2 依赖 |
| anyio | 4.16.0 | MIT | https://github.com/agronholm/anyio | Starlette 依赖 |

其余传递依赖（pydantic-core MPL-2.0、joblib BSD-3、pooch BSD-3、lazy_loader BSD-3、click BSD-3、h11 MIT、watchfiles MIT、requests Apache-2.0 等）以 `src/sidecar/requirements.txt` 实装环境为准，均随 pip 安装并保留各自许可声明；打包分发（PyInstaller onedir）前需再逐项复核。

## M2 后续规划引入（尚未引入，引入时再核对协议）

| 名称 | 协议（待复核） | 用途 |
|---|---|---|
| HLAE（仅用户本机录制工具，不随软件分发） | — | 引擎内真慢放录制 |

注：Node.js（v22，MIT）、npm 等工具链不随产物分发，不列入随附清单。