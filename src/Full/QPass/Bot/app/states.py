"""Простое хранилище состояний диалога (в памяти). Замена FSM из aiogram."""
from __future__ import annotations

import threading

_lock = threading.Lock()
_states: dict[int, tuple[str, dict]] = {}


def set_state(user_id: int, name: str, **data) -> None:
    with _lock:
        _states[user_id] = (name, data)


def get_name(user_id: int) -> str | None:
    with _lock:
        item = _states.get(user_id)
        return item[0] if item else None


def get_data(user_id: int) -> dict:
    with _lock:
        item = _states.get(user_id)
        return dict(item[1]) if item else {}


def clear(user_id: int) -> None:
    with _lock:
        _states.pop(user_id, None)


CANCEL_REASON = "cancel_reason"
SUPPORT_DESCRIPTION = "support_description"
