"""边车入口：python -m sidecar --port {port} [--parent-pid {pid}]

只监听 127.0.0.1；不写任何项目文件，只读入参路径、返回 JSON。
传了 --parent-pid 时启动守护线程监视父进程（后端）：父进程退出（含被强杀）后边车自动退出，
避免残留僵死进程。
"""
from __future__ import annotations

import argparse
import logging
import os
import sys
import threading
import time

import uvicorn

from .app import app


def _watch_parent(parent_pid: int) -> None:
    if os.name == "nt":
        import ctypes

        SYNCHRONIZE = 0x00100000
        k32 = ctypes.windll.kernel32
        handle = k32.OpenProcess(SYNCHRONIZE, False, parent_pid)
        if not handle:
            os._exit(0)
        while True:
            # 父进程退出时句柄有信号（返回 0）；超时返回 0x102 继续等
            if k32.WaitForSingleObject(handle, 2000) == 0:
                os._exit(0)
    else:
        while True:
            try:
                os.kill(parent_pid, 0)
            except OSError:
                os._exit(0)
            time.sleep(2)


def main() -> None:
    parser = argparse.ArgumentParser(prog="sidecar", description="CSVideoEditingAuto sidecar")
    parser.add_argument("--port", type=int, required=True, help="监听端口（由后端分配）")
    parser.add_argument("--host", default="127.0.0.1", help="监听地址（固定 127.0.0.1）")
    parser.add_argument("--parent-pid", type=int, default=0, help="父进程 PID（退出后边车自动退出）")
    args = parser.parse_args()
    if args.parent_pid > 0:
        threading.Thread(target=_watch_parent, args=(args.parent_pid,), daemon=True).start()
    # 让第三方库的日志也能看到（uvicorn 默认只配置自己的 logger）
    if not logging.getLogger().handlers:
        logging.basicConfig(level=logging.WARNING, stream=sys.stderr)
    uvicorn.run(app, host=args.host, port=args.port, log_level="warning")


if __name__ == "__main__":
    main()