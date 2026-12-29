"""边车入口：python -m sidecar --port {port}

只监听 127.0.0.1；不写任何项目文件，只读入参路径、返回 JSON。
"""
from __future__ import annotations

import argparse

import uvicorn

from .app import app


def main() -> None:
    parser = argparse.ArgumentParser(prog="sidecar", description="CSVideoEditingAuto sidecar")
    parser.add_argument("--port", type=int, required=True, help="监听端口（由后端分配）")
    parser.add_argument("--host", default="127.0.0.1", help="监听地址（固定 127.0.0.1）")
    args = parser.parse_args()
    uvicorn.run(app, host=args.host, port=args.port, log_level="warning")


if __name__ == "__main__":
    main()