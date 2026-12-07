"""
Слой данных бота. Бот не ходит в БД напрямую: все данные берутся у сервера QPass.Server по HTTP.
Методы названы так же, как были в mock-версии, поэтому хендлеры почти не менялись.
Пользователь определяется по Telegram ID (заголовок X-Telegram-Id) + общий ключ бота.
"""
from __future__ import annotations

import threading
import time
from datetime import date, datetime

import requests

from app import config
from .models import (BookingError, Department, Service, Slot, SupportRequest, Ticket, User)


class ApiError(BookingError):
    """Сервер ответил ошибкой; status — HTTP-код."""

    def __init__(self, message: str, status: int) -> None:
        super().__init__(message)
        self.status = status


def _dt(value: str) -> datetime:
    return datetime.fromisoformat(value)


class ApiBackend:
    def __init__(self, base_url: str, bot_key: str) -> None:
        self._base = base_url.rstrip("/")
        self._key = bot_key
        self._lock = threading.Lock()
        # Справочники и слоты кэшируются, чтобы не дёргать сервер на каждую кнопку
        self._departments: dict[int, Department] = {}
        self._services: dict[int, Service] = {}
        self._slots: dict[int, Slot] = {}
        self._catalog_loaded_at = 0.0

    # ---------------------------------------------------------------- HTTP
    def _request(self, method: str, path: str, tg_id: int | None = None, **kwargs):
        headers = {"X-Bot-Key": self._key}
        if tg_id is not None:
            headers["X-Telegram-Id"] = str(tg_id)
        try:
            resp = requests.request(method, self._base + path, headers=headers, timeout=10, **kwargs)
        except requests.RequestException:
            raise BookingError("Сервер QPass недоступен. Попробуйте позже.") from None
        if resp.status_code >= 400:
            try:
                message = resp.json().get("error") or "Ошибка сервера."
            except ValueError:
                message = "Ошибка сервера."
            raise ApiError(message, resp.status_code)
        return resp.json() if resp.content else None

    def _call(self, method: str, path: str, user: User, **kwargs):
        return self._request(method, path, user.telegram_id, **kwargs)

    # ---------------------------------------------------------------- разбор ответов
    def _slot(self, d: dict) -> Slot:
        slot = Slot(d["id"], d["serviceId"], _dt(d["start"]), _dt(d["end"]), d["capacity"],
                    d.get("location") or "", d.get("title"), d.get("staff"))
        self._slots[slot.id] = slot
        return slot

    def _ticket(self, d: dict) -> Ticket:
        # Вместе с талоном приходят услуга, подразделение и слот — запоминаем их
        dep = d["department"]
        self._departments[dep["id"]] = Department(dep["id"], dep["name"], dep.get("location") or "")
        self._services[d["service"]["id"]] = self._service(d["service"])
        if d.get("slot"):
            self._slot(d["slot"])
        return Ticket(d["id"], d["service"]["id"], d["number"], d["kind"], d["status"], d.get("slotId"),
                      _dt(d["createdAt"]), d.get("cancelReason"), d.get("position"), d.get("needsReason", False))

    @staticmethod
    def _service(d: dict) -> Service:
        return Service(d["id"], d["departmentId"], d["name"], d["code"], d["mode"], d["mandatory"])

    @staticmethod
    def _user(d: dict, tg_id: int) -> User:
        return User(d["id"], d["login"], d["fullName"], d["category"], d.get("studyGroup"),
                    d["reputation"], tg_id)

    # ---------------------------------------------------------------- аккаунт
    def get_user(self, telegram_id: int) -> User | None:
        try:
            return self._user(self._request("GET", "/api/me", telegram_id), telegram_id)
        except ApiError as e:
            if e.status == 401:
                return None            # Telegram ещё не привязан
            raise

    def link(self, code: str, telegram_id: int) -> User | None:
        """Привязка по одноразовому коду из приложения."""
        try:
            return self._user(self._request("POST", "/api/telegram/link", telegram_id, json={"code": code}),
                              telegram_id)
        except ApiError as e:
            if e.status == 404:
                return None            # код неверный или просрочен
            raise

    def unlink(self, user: User) -> None:
        self._call("POST", "/api/telegram/unlink", user)

    # ---------------------------------------------------------------- справочники
    def _load_catalog(self, force: bool = False) -> None:
        with self._lock:
            if not force and self._departments and time.time() - self._catalog_loaded_at < 60:
                return
            data = self._request("GET", "/api/catalog")
            self._departments = {d["id"]: Department(d["id"], d["name"], d.get("location") or "")
                                 for d in data["departments"]}
            self._services = {s["id"]: self._service(s) for s in data["services"]}
            self._catalog_loaded_at = time.time()

    def departments_list(self) -> list[Department]:
        self._load_catalog()
        return list(self._departments.values())

    def services_list(self, dept_id: int) -> list[Service]:
        self._load_catalog()
        return [s for s in self._services.values() if s.dept_id == dept_id]

    def service(self, service_id: int) -> Service:
        if service_id not in self._services:
            self._load_catalog(force=True)
        return self._services[service_id]

    def department(self, dept_id: int) -> Department:
        if dept_id not in self._departments:
            self._load_catalog(force=True)
        return self._departments[dept_id]

    def slot(self, slot_id: int) -> Slot:
        if slot_id not in self._slots:
            self._slot(self._request("GET", f"/api/slots/{slot_id}"))
        return self._slots[slot_id]

    # ---------------------------------------------------------------- свободное время
    def available_days(self, user: User, service_id: int) -> list[date]:
        data = self._call("GET", f"/api/services/{service_id}/days", user)
        return [date.fromisoformat(d) for d in data]

    def slots_on(self, user: User, service_id: int, day: date,
                 exclude_slot: int | None = None) -> list[tuple[Slot, int]]:
        params = {"day": day.isoformat()}
        if exclude_slot:
            params["exclude"] = exclude_slot
        data = self._call("GET", f"/api/services/{service_id}/slots", user, params=params)
        return [(self._slot(d), d["free"]) for d in data]

    # ---------------------------------------------------------------- запись и талоны
    def book(self, user: User, slot_id: int) -> Ticket:
        return self._ticket(self._call("POST", "/api/tickets/book", user, json={"slotId": slot_id}))

    def issue_live(self, user: User, service_id: int) -> Ticket:
        return self._ticket(self._call("POST", "/api/tickets/live", user, json={"serviceId": service_id}))

    def active_tickets(self, user: User) -> list[Ticket]:
        return [self._ticket(d) for d in self._call("GET", "/api/tickets/active", user)]

    def history(self, user: User, limit: int = 5) -> list[Ticket]:
        return [self._ticket(d) for d in self._call("GET", "/api/tickets/history", user)][:limit]

    def ticket(self, user: User, ticket_id: int) -> Ticket:
        return self._ticket(self._call("GET", f"/api/tickets/{ticket_id}", user))

    def queue_position(self, ticket: Ticket) -> int | None:
        return ticket.position

    def needs_reason(self, ticket: Ticket) -> bool:
        """Поздняя отмена записи (меньше 30 мин до начала) требует причину и решения сотрудника."""
        return ticket.needs_reason

    def cancel(self, user: User, ticket_id: int, reason: str | None = None) -> Ticket:
        body = {"reason": reason.strip() if reason else None}
        return self._ticket(self._call("POST", f"/api/tickets/{ticket_id}/cancel", user, json=body))

    def reschedule(self, user: User, ticket_id: int, new_slot_id: int) -> Ticket:
        return self._ticket(self._call("POST", f"/api/tickets/{ticket_id}/reschedule", user,
                                       json={"slotId": new_slot_id}))

    # ---------------------------------------------------------------- репутация
    def reputation(self, user: User) -> dict:
        d = self._call("GET", "/api/reputation", user)
        return {
            "value": d["value"],
            "level": d["level"],
            "horizon": d["horizon"],
            "restriction": d.get("restriction"),
            "history": [(_dt(h["at"]), h["delta"], h["reason"]) for h in d["history"]],
        }

    # ---------------------------------------------------------------- техподдержка
    @staticmethod
    def _support(d: dict) -> SupportRequest:
        return SupportRequest(d["id"], d["category"], d["description"], d["status"],
                              _dt(d["createdAt"]), d.get("response"))

    def create_support(self, user: User, category: str, description: str) -> SupportRequest:
        return self._support(self._call("POST", "/api/support", user,
                                        json={"category": category, "description": description}))

    def support_list(self, user: User) -> list[SupportRequest]:
        return [self._support(d) for d in self._call("GET", "/api/support", user)]

    # ---------------------------------------------------------------- уведомления
    def pending_notifications(self) -> list[dict]:
        """Что нужно отправить в Telegram: список {id, telegramId, text} (спрашиваем у сервера)."""
        return self._request("GET", "/api/bot/notifications") or []

    def notification_done(self, notification_id: int, ok: bool) -> None:
        """Сообщить серверу результат отправки, чтобы уведомление не пришло второй раз."""
        self._request("POST", f"/api/bot/notifications/{notification_id}/done", params={"ok": str(ok).lower()})

    # ---------------------------------------------------------------- тестовые команды (DEV_MODE)
    def dev_finish(self, user: User, outcome: str) -> str:
        """Имитирует действие сотрудника: «complete» (+10) или «noshow» (−20) по активной записи."""
        return self._call("POST", "/api/dev/finish", user, json={"outcome": outcome})["message"]

    def dev_reset(self, user: User) -> None:
        self._call("POST", "/api/dev/reset", user)
