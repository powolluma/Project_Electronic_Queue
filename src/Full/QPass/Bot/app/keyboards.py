from __future__ import annotations

from datetime import date

from telebot.types import InlineKeyboardButton, InlineKeyboardMarkup, KeyboardButton, ReplyKeyboardMarkup

from app.services.models import Department, Service, Slot
from app.texts import SUPPORT_CATEGORIES, day_label, slot_line

BTN_BOOK = "📅 Записаться"
BTN_MY = "🗂 Мои записи"
BTN_REP = "⭐ Моя репутация"
BTN_SUPPORT = "💬 Техподдержка"
BTN_HELP = "❓ Помощь"

# ---- callback_data: «префикс:поле:поле» (лимит Telegram — 64 байта)
DEP, SVC, MODE, DAY, SLOT, CANCEL, RESCHED, SUPCAT, ACT = (
    "dep", "svc", "mode", "day", "slot", "cancel", "resch", "supcat", "act")


def pack(*parts) -> str:
    return ":".join(str(p) for p in parts)


def unpack(data: str) -> list[str]:
    return data.split(":")


def is_cb(prefix: str):
    """Фильтр для callback_query_handler: data начинается с «prefix:»."""
    return lambda c: bool(c.data) and c.data.split(":", 1)[0] == prefix


def is_act(name: str):
    return lambda c: c.data == pack(ACT, name)


def _btn(text: str, data: str) -> InlineKeyboardButton:
    return InlineKeyboardButton(text, callback_data=data)


def _grid(buttons: list[InlineKeyboardButton], width: int, back: InlineKeyboardButton | None = None
          ) -> InlineKeyboardMarkup:
    kb = InlineKeyboardMarkup(row_width=width)
    kb.add(*buttons)
    if back:
        kb.row(back)
    return kb


def main_menu() -> ReplyKeyboardMarkup:
    kb = ReplyKeyboardMarkup(resize_keyboard=True)
    kb.row(KeyboardButton(BTN_BOOK), KeyboardButton(BTN_MY))
    kb.row(KeyboardButton(BTN_REP), KeyboardButton(BTN_SUPPORT))
    kb.row(KeyboardButton(BTN_HELP))
    return kb


def departments_kb(items: list[Department]) -> InlineKeyboardMarkup:
    return _grid([_btn(d.name, pack(DEP, d.id)) for d in items], 2)


def services_kb(items: list[Service]) -> InlineKeyboardMarkup:
    return _grid([_btn(s.name, pack(SVC, s.id)) for s in items], 1, _btn("‹ Назад", pack(ACT, "back_deps")))


def mode_kb(svc: Service) -> InlineKeyboardMarkup:
    buttons = []
    if svc.mode in ("Ticket", "Both"):
        buttons.append(_btn("🎫 Получить электронный талон", pack(MODE, svc.id, "ticket")))
    if svc.mode in ("Time", "Both"):
        buttons.append(_btn("🕒 Выбрать время", pack(MODE, svc.id, "time")))
    return _grid(buttons, 1, _btn("‹ Назад", pack(DEP, svc.dept_id)))


def days_kb(svc_id: int, days: list[date], ticket_id: int = 0) -> InlineKeyboardMarkup:
    buttons = [_btn(day_label(d), pack(DAY, svc_id, d.strftime("%Y%m%d"), ticket_id)) for d in days]
    back = None if ticket_id else _btn("‹ Назад", pack(SVC, svc_id))
    return _grid(buttons, 3, back)


def slots_kb(items: list[tuple[Slot, int]], svc_id: int, ticket_id: int = 0) -> InlineKeyboardMarkup:
    buttons = [_btn(slot_line(s, free), pack(SLOT, s.id, ticket_id)) for s, free in items]
    back = None if ticket_id else _btn("‹ К датам", pack(MODE, svc_id, "time"))
    return _grid(buttons, 1, back)


def ticket_actions_kb(ticket_id: int, can_reschedule: bool) -> InlineKeyboardMarkup:
    buttons = []
    if can_reschedule:
        buttons.append(_btn("🔁 Перенести", pack(RESCHED, ticket_id)))
    buttons.append(_btn("❌ Отменить", pack(CANCEL, ticket_id)))
    return _grid(buttons, 2)


def support_menu_kb() -> InlineKeyboardMarkup:
    return _grid([_btn("✍️ Новое обращение", pack(ACT, "sup_new")),
                  _btn("📄 Мои обращения", pack(ACT, "sup_list"))], 1)


def support_categories_kb() -> InlineKeyboardMarkup:
    return _grid([_btn(title, pack(SUPCAT, key)) for key, title in SUPPORT_CATEGORIES.items()], 1)


def cancel_input_kb() -> InlineKeyboardMarkup:
    return _grid([_btn("Отмена", pack(ACT, "sup_cancel"))], 1)


def unlink_kb() -> InlineKeyboardMarkup:
    return _grid([_btn("Отвязать аккаунт", pack(ACT, "unlink"))], 1)


def unlink_confirm_kb() -> InlineKeyboardMarkup:
    return _grid([_btn("Да, отвязать", pack(ACT, "unlink_yes")), _btn("Нет", pack(ACT, "sup_cancel"))], 2)
