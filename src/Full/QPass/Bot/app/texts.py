from __future__ import annotations

import html
from datetime import date, datetime

from app.services.models import Slot, Ticket

WEEKDAYS = ["пн", "вт", "ср", "чт", "пт", "сб", "вс"]
STATUS = {
    "Waiting": "Ожидает посещения",
    "Soon": "Скоро приём",
    "Called": "Вызван(а)",
    "InProgress": "В процессе",
    "Completed": "Завершена",
    "CancelledByUser": "Отменена вами",
    "CancelledByDept": "Отменена подразделением",
    "NoShow": "Неявка",
    "CancelRequested": "Запрошена отмена",
}
SUPPORT_CATEGORIES = {
    "Reputation": "Репутация / ошибочная неявка",
    "Booking": "Запись или отмена",
    "Notifications": "Уведомления",
    "Login": "Вход и привязка Telegram",
    "Other": "Другое",
}
SUPPORT_STATUS = {"New": "Новое", "InProgress": "В работе", "Closed": "Закрыто"}


def esc(s: str | None) -> str:
    return html.escape(s or "")


def day_label(d: date) -> str:
    return f"{d.strftime('%d.%m')} ({WEEKDAYS[d.weekday()]})"


def dt_label(dt: datetime) -> str:
    return f"{day_label(dt.date())} {dt.strftime('%H:%M')}"


def slot_line(slot: Slot, free: int | None = None) -> str:
    text = f"{slot.start.strftime('%H:%M')}–{slot.end.strftime('%H:%M')}"
    if slot.staff:
        text += f" · {slot.staff}"
    elif slot.title:
        text += f" · {slot.title}"
    if free is not None:
        text += f" · мест: {free}"
    return text


HELP = (
    "<b>Как пользоваться ботом</b>\n\n"
    "• <b>Записаться</b> — выберите подразделение и услугу, затем время или электронный талон.\n"
    "• <b>Мои записи</b> — активные талоны, отмена и перенос.\n"
    "• <b>Моя репутация</b> — ваш балл, уровень и ограничения.\n"
    "• <b>Техподдержка</b> — сообщить о проблеме и посмотреть ответ.\n\n"
    "Групповые и срочные обращения старосты оформляются в приложении на компьютере.\n\n"
    "Правила: одна активная запись; отмена без последствий — не позднее чем за 30 минут до приёма."
)


def ticket_text(t: Ticket, svc_name: str, dept_name: str, slot: Slot | None, position: int | None = None) -> str:
    lines = [f"🎫 <b>{esc(t.number)}</b> — {esc(dept_name)}, {esc(svc_name)}"]
    if slot:
        lines.append(f"🕒 {dt_label(slot.start)}–{slot.end.strftime('%H:%M')}")
        lines.append(f"📍 {esc(slot.location)}")
        if slot.staff:
            lines.append(f"👤 {esc(slot.staff)}")
        elif slot.title:
            lines.append(f"🚌 {esc(slot.title)}")
    else:
        lines.append("Живая очередь: получен сегодня")
        if position:
            lines.append(f"В очереди перед вами: {position - 1}")
    lines.append(f"Статус: {STATUS.get(t.status, t.status)}")
    return "\n".join(lines)
