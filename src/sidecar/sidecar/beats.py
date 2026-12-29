"""音乐节拍检测（librosa）：输出结构见 07-M2边车契约 §3。"""
from __future__ import annotations

import os
from typing import Any

from .errors import SidecarError


def detect_beats(path: str) -> dict[str, Any]:
    if not path or not os.path.isfile(path):
        raise SidecarError("AUDIO_DECODE_FAILED", f"音频文件不存在或无法读取：{path}")
    try:
        import librosa
        import numpy as np

        y, sr = librosa.load(path, sr=22050, mono=True)
        if y is None or len(y) == 0:
            raise SidecarError("AUDIO_DECODE_FAILED", f"音频解码结果为空：{path}")
        tempo, beat_frames = librosa.beat.beat_track(y=y, sr=sr)
        bpm = float(np.atleast_1d(tempo)[0]) if tempo is not None else 0.0
        beat_times = librosa.frames_to_time(beat_frames, sr=sr)
        onset_times = librosa.onset.onset_detect(y=y, sr=sr, units="time")
        return {
            "bpm": round(bpm, 2),
            "beats": [round(float(t) * 1000.0, 2) for t in beat_times],
            "onsets": [round(float(t) * 1000.0, 2) for t in onset_times],
        }
    except SidecarError:
        raise
    except Exception as exc:  # noqa: BLE001
        raise SidecarError("AUDIO_DECODE_FAILED", f"音频解码/节拍检测失败：{exc}") from exc