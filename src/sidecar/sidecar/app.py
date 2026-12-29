"""FastAPI 应用：GET /health、POST /parse/demo、POST /beats（07-M2边车契约）。

路由均为同步 def（FastAPI 放线程池执行），避免 demo 解析/节拍检测这类 CPU/IO 重活阻塞 /health 探活。
"""
from __future__ import annotations

import logging
from typing import Any

from fastapi import FastAPI, Request
from fastapi.responses import JSONResponse
from pydantic import BaseModel

from .beats import detect_beats
from .demo_parser import parse_demo
from .errors import SidecarError

logger = logging.getLogger("sidecar")

app = FastAPI(title="CSVideoEditingAuto Sidecar", version="0.1.0")


class PathBody(BaseModel):
    path: str | None = None


def _versions() -> dict[str, str]:
    def ver(mod: str) -> str:
        try:
            from importlib.metadata import version

            return version(mod)
        except Exception:  # noqa: BLE001
            return "unknown"

    return {"parserVersion": ver("demoparser2"), "librosaVersion": ver("librosa")}


@app.exception_handler(SidecarError)
async def _handle_sidecar_error(_: Request, exc: SidecarError) -> JSONResponse:
    logger.warning("sidecar error %s: %s", exc.code, exc.message)
    return JSONResponse(
        status_code=exc.status,
        content={"error": {"code": exc.code, "message": exc.message, "details": []}},
    )


@app.exception_handler(Exception)
async def _handle_unexpected(_: Request, exc: Exception) -> JSONResponse:
    logger.exception("unexpected sidecar failure")
    return JSONResponse(
        status_code=500,
        content={"error": {"code": "INTERNAL_ERROR", "message": str(exc), "details": []}},
    )


@app.get("/health")
def health() -> dict[str, Any]:
    return {"status": "ok", **_versions()}


@app.post("/parse/demo")
def parse_demo_endpoint(body: PathBody) -> dict[str, Any]:
    if not body.path:
        raise SidecarError("DEMO_NOT_FOUND", "缺少 path 参数")
    return parse_demo(body.path)


@app.post("/beats")
def beats_endpoint(body: PathBody) -> dict[str, Any]:
    if not body.path:
        raise SidecarError("AUDIO_DECODE_FAILED", "缺少 path 参数")
    return detect_beats(body.path)