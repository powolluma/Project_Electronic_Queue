"""Объекты, с которыми работает бот (приходят с сервера)."""
from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime


class BookingError(Exception):
    """Ошибка бизнес-правила или сервера — текст показывается пользователю."""


@dataclass
class User:
    id: int
    login: str
    full_name: str
    category: str
    group: str | None
    reputation: int
    telegram_id: int | None = None


@dataclass
class Department:
    id: int
    name: str
    location: str


@dataclass
class Service:
    id: int
    dept_id: int
    name: str
    code: str
    mode: str                 # Time | Ticket | Both
    mandatory: bool = False


@dataclass
class Slot:
    id: int
    service_id: int
    start: datetime
    end: datetime
    capacity: int
    location: str
    title: str | None = None
    staff: str | None = None


@dataclass
class Ticket:
    id: int
    service_id: int
    number: str
    kind: str                 # Booking | Live
    status: str
    slot_id: int | None
    created_at: datetime
    cancel_reason: str | None = None
    position: int | None = None      # место в живой очереди
    needs_reason: bool = False       # поздняя отмена: нужна причина


@dataclass
class SupportRequest:
    id: int
    category: str
    description: str
    status: str               # New | InProgress | Closed
    created_at: datetime
    response: str | None = None
