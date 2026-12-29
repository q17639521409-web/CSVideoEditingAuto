"""业务错误类型：统一转换成 02/07 约定的错误信封。"""
from __future__ import annotations


class SidecarError(Exception):
    def __init__(self, code: str, message: str, status: int = 400) -> None:
        super().__init__(message)
        self.code = code
        self.message = message
        self.status = status