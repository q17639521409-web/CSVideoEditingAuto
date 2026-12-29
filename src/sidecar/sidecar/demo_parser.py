"""CS2 demo 解析（demoparser2）：输出结构见 07-M2边车契约 §2。

demoparser2 返回 pandas.DataFrame，不同版本/不同 demo 的列名可能略有差异，这里对列名做候选兼容，
取不到时给安全默认值；整体解析失败抛 DEMO_PARSE_FAILED。
"""
from __future__ import annotations

import math
import os
from typing import Any

from .errors import SidecarError

# CS2 round_end.reason 枚举（与 CSDemoManager 的 RoundEndReason 一致，仅用于给人读）
_ROUND_END_REASONS = {
    1: "target_bombed",
    2: "vip_escaped",
    3: "vip_killed",
    4: "terrorists_escaped",
    5: "terrorists_stopped",
    6: "bomb_defused",
    7: "ct_win_elimination",
    8: "t_win_elimination",
    9: "ct_win_time",
    10: "t_win_time",
    11: "draw",
    12: "hostages_rescued",
    13: "target_saved",
    14: "hostages_not_rescued",
    15: "terrorists_not_escaped",
    16: "vip_not_escaped",
    17: "game_start",
    18: "terrorists_surrender",
    19: "cts_surrender",
}

_TEAM_NUMBER = {2: "T", 3: "CT"}


def _col(df: Any, *names: str) -> str | None:
    cols = list(df.columns)
    lower = {c.lower(): c for c in cols}
    for n in names:
        if n in cols:
            return n
        if n.lower() in lower:
            return lower[n.lower()]
    return None


def _is_nan(v: Any) -> bool:
    try:
        return isinstance(v, float) and math.isnan(v)
    except Exception:  # noqa: BLE001 - pandas NA 类型多种多样
        return False


def _get(row: Any, *names: str, default: Any = None) -> Any:
    for n in names:
        if n in row.index:
            v = row[n]
            if v is not None and not _is_nan(v):
                return v
    return default


def _steamid(v: Any) -> str:
    if v is None or _is_nan(v):
        return ""
    try:
        if isinstance(v, float):
            return str(int(v))
    except Exception:  # noqa: BLE001
        pass
    return str(v).strip()


def _int(v: Any, default: int = 0) -> int:
    try:
        if v is None or _is_nan(v):
            return default
        return int(v)
    except Exception:  # noqa: BLE001
        return default


def _float(v: Any) -> float | None:
    try:
        if v is None or _is_nan(v):
            return None
        f = float(v)
        return None if math.isnan(f) else f
    except Exception:  # noqa: BLE001
        return None


def _bool(v: Any) -> bool:
    if isinstance(v, bool):
        return v
    try:
        if v is None or _is_nan(v):
            return False
        return bool(int(v))
    except Exception:  # noqa: BLE001
        return bool(v)


def _team_from_row(row: Any) -> str | None:
    tn = _get(row, "team_number", "teamNum", default=None)
    if tn is not None:
        try:
            return _TEAM_NUMBER.get(int(tn))
        except Exception:  # noqa: BLE001
            pass
    tname = _get(row, "team_name", "team", default=None)
    if isinstance(tname, str) and tname.strip():
        up = tname.strip().upper()
        if "CT" in up or "COUNTER" in up:
            return "CT"
        if "TERROR" in up or up == "T":
            return "T"
    return None


def parse_demo(path: str) -> dict[str, Any]:
    if not path or not os.path.isfile(path):
        raise SidecarError("DEMO_NOT_FOUND", f"demo 文件不存在：{path}")
    if not path.lower().endswith(".dem"):
        raise SidecarError("DEMO_PARSE_FAILED", f"仅支持 CS2 .dem 文件：{path}")

    try:
        from demoparser2 import DemoParser

        parser = DemoParser(path)
        header = parser.parse_header() or {}
    except Exception as exc:  # noqa: BLE001
        raise SidecarError("DEMO_PARSE_FAILED", f"demo 解析失败：{exc}") from exc

    map_name = str(header.get("map_name") or header.get("map") or "")
    tickrate = 64
    for k in ("tickrate", "demo_tickrate"):
        if k in header:
            try:
                tickrate = int(header[k]) or 64
            except Exception:  # noqa: BLE001
                pass
            break

    players: list[dict[str, Any]] = []
    try:
        info = parser.parse_player_info()
        if info is not None and len(info) > 0:
            for _, row in info.iterrows():
                sid = _steamid(_get(row, "steamid", "steam_id", default=""))
                name = str(_get(row, "name", default="") or "")
                if not sid:
                    continue
                players.append({"steamid": sid, "name": name, "team": _team_from_row(row) or ""})
    except Exception as exc:  # noqa: BLE001
        raise SidecarError("DEMO_PARSE_FAILED", f"解析玩家信息失败：{exc}") from exc

    rounds = _parse_rounds(parser)
    kills, max_tick = _parse_kills(parser)

    for r in rounds:
        max_tick = max(max_tick, r["endTick"])

    return {
        "tickrate": tickrate,
        "map": map_name,
        "durationTicks": max_tick,
        "players": players,
        "rounds": rounds,
        "kills": kills,
    }


def _parse_rounds(parser: Any) -> list[dict[str, Any]]:
    try:
        starts = parser.parse_event("round_start")
    except Exception:  # noqa: BLE001 - 某些 demo 无此事件
        starts = None
    try:
        ends = parser.parse_event("round_end")
    except Exception:  # noqa: BLE001
        ends = None

    def rows(df: Any) -> list[dict[str, Any]]:
        if df is None or len(df) == 0:
            return []
        out = []
        for _, r in df.iterrows():
            out.append({"tick": _int(_get(r, "tick", default=0)), "row": r})
        out.sort(key=lambda x: x["tick"])
        return out

    start_rows = rows(starts)
    end_rows = rows(ends)
    result: list[dict[str, Any]] = []
    num = 0
    si = 0
    for e in end_rows:
        etick = e["tick"]
        start_tick = 0
        while si < len(start_rows) and start_rows[si]["tick"] <= etick:
            start_tick = start_rows[si]["tick"]
            si += 1
        row = e["row"]
        winner_raw = _get(row, "winner", default=None)
        winner = ""
        if isinstance(winner_raw, str):
            w = winner_raw.strip().upper()
            winner = "CT" if w in ("CT", "3") else ("T" if w in ("T", "2") else w)
        elif winner_raw is not None:
            winner = _TEAM_NUMBER.get(_int(winner_raw, -1), "")
        reason_raw = _get(row, "reason", default=None)
        reason = ""
        if reason_raw is not None:
            try:
                reason = _ROUND_END_REASONS.get(int(reason_raw), f"unknown_{int(reason_raw)}")
            except Exception:  # noqa: BLE001
                reason = str(reason_raw)
        num += 1
        result.append(
            {
                "num": num,
                "startTick": start_tick,
                "endTick": etick,
                "winner": winner,
                "reason": reason,
            }
        )
    return result


def _parse_kills(parser: Any) -> tuple[list[dict[str, Any]], int]:
    try:
        deaths = parser.parse_event("player_death")
    except Exception as exc:  # noqa: BLE001
        raise SidecarError("DEMO_PARSE_FAILED", f"解析 player_death 失败：{exc}") from exc
    if deaths is None or len(deaths) == 0:
        return [], 0

    col = {
        "tick": _col(deaths, "tick"),
        "attacker": _col(deaths, "attacker_steamid", "attacker_steamid64", "attackerSteamid"),
        "victim": _col(deaths, "victim_steamid", "user_steamid", "user_steamid64", "victimSteamid"),
        "weapon": _col(deaths, "weapon"),
        "headshot": _col(deaths, "headshot"),
        "noscope": _col(deaths, "noscope"),
        "smoke": _col(deaths, "thrusmoke", "through_smoke", "throughsmoke"),
    }

    raw: list[dict[str, Any]] = []
    max_tick = 0
    for _, r in deaths.iterrows():
        tick = _int(r[col["tick"]]) if col["tick"] else 0
        max_tick = max(max_tick, tick)
        raw.append(
            {
                "tick": tick,
                "attackerSteamid": _steamid(r[col["attacker"]]) if col["attacker"] else "",
                "victimSteamid": _steamid(r[col["victim"]]) if col["victim"] else "",
                "weapon": str(r[col["weapon"]] or "") if col["weapon"] and not _is_nan(r[col["weapon"]]) else "",
                "headshot": _bool(r[col["headshot"]]) if col["headshot"] else False,
                "noscope": _bool(r[col["noscope"]]) if col["noscope"] else False,
                "throughSmoke": _bool(r[col["smoke"]]) if col["smoke"] else False,
                "attackerX": None,
                "attackerY": None,
                "attackerZ": None,
            }
        )
    raw.sort(key=lambda k: k["tick"])

    # 击杀者坐标：按唯一 tick 批量拉一次位置，再按 (tick, steamid) 匹配
    positions: dict[tuple[int, str], tuple[float | None, float | None, float | None]] = {}
    unique_ticks = sorted({k["tick"] for k in raw if k["tick"] > 0})
    if unique_ticks:
        try:
            pos_df = parser.parse_ticks(["X", "Y", "Z"], ticks=unique_ticks)
            if pos_df is not None and len(pos_df) > 0:
                tcol = _col(pos_df, "tick")
                scol = _col(pos_df, "steamid", "steam_id")
                xcol, ycol, zcol = _col(pos_df, "X", "x"), _col(pos_df, "Y", "y"), _col(pos_df, "Z", "z")
                if tcol and scol and xcol and ycol and zcol:
                    for _, pr in pos_df.iterrows():
                        key = (_int(pr[tcol]), _steamid(pr[scol]))
                        positions[key] = (_float(pr[xcol]), _float(pr[ycol]), _float(pr[zcol]))
        except Exception:  # noqa: BLE001 - 坐标拿不到不影响击杀事件本身
            positions = {}

    for k in raw:
        p = positions.get((k["tick"], k["attackerSteamid"]))
        if p:
            k["attackerX"], k["attackerY"], k["attackerZ"] = p
    return raw, max_tick