from __future__ import annotations

from telebot import TeleBot
from telebot.types import CallbackQuery, Message

from app import keyboards as kb, states
from app.handlers.common import edit, need_user
from app.services import BookingError, backend
from app.texts import STATUS, dt_label, esc, ticket_text


def register(bot: TeleBot) -> None:
    @bot.message_handler(func=lambda m: m.text == kb.BTN_MY)
    def my_tickets(m: Message) -> None:
        states.clear(m.from_user.id)
        user = need_user(bot, m)
        if not user:
            return
        active = backend.active_tickets(user)
        if not active:
            bot.send_message(m.chat.id, "Активных записей нет. Нажмите «Записаться».")
        for t in active:
            svc = backend.service(t.service_id)
            dept = backend.department(svc.dept_id)
            slot = backend.slot(t.slot_id) if t.slot_id else None
            text = ticket_text(t, svc.name, dept.name, slot, backend.queue_position(t))
            if t.status == "CancelRequested":
                bot.send_message(m.chat.id, text + "\n\nЖдёт решения сотрудника по поздней отмене.")
            else:
                bot.send_message(m.chat.id, text,
                                 reply_markup=kb.ticket_actions_kb(t.id, can_reschedule=t.kind == "Booking"))

        past = backend.history(user)
        if past:
            lines = ["<b>Недавняя история</b>"]
            for t in past:
                svc = backend.service(t.service_id)
                when = dt_label(backend.slot(t.slot_id).start) if t.slot_id else dt_label(t.created_at)
                lines.append(f"{esc(t.number)} · {esc(svc.name)} · {when} · {STATUS.get(t.status, t.status)}")
            bot.send_message(m.chat.id, "\n".join(lines))

    @bot.callback_query_handler(func=kb.is_cb(kb.CANCEL))
    def cancel(cb: CallbackQuery) -> None:
        user = need_user(bot, cb)
        if not user:
            return
        try:
            t = backend.ticket(user, int(kb.unpack(cb.data)[1]))
            if t.status not in ("Waiting", "Soon"):
                raise BookingError("Талон уже нельзя отменить.")
            if backend.needs_reason(t):
                bot.answer_callback_query(cb.id)
                states.set_state(cb.from_user.id, states.CANCEL_REASON, ticket_id=t.id)
                edit(bot, cb, "До приёма меньше 30 минут — это поздняя отмена. Напишите причину сообщением; "
                              "сотрудник решит, уважительная ли она (если нет, репутация снизится на 10).",
                     kb.cancel_input_kb())
                return
            t = backend.cancel(user, t.id)
        except BookingError as e:
            bot.answer_callback_query(cb.id, str(e), show_alert=True)
            return
        bot.answer_callback_query(cb.id, "Запись отменена")
        edit(bot, cb, f"❌ Запись {esc(t.number)} отменена.")

    @bot.callback_query_handler(func=kb.is_cb(kb.RESCHED))
    def resched(cb: CallbackQuery) -> None:
        user = need_user(bot, cb)
        if not user:
            return
        try:
            t = backend.ticket(user, int(kb.unpack(cb.data)[1]))
            if t.kind != "Booking" or t.status not in ("Waiting", "Soon"):
                raise BookingError("Эту запись перенести нельзя.")
            days = backend.available_days(user, t.service_id)
        except BookingError as e:
            bot.answer_callback_query(cb.id, str(e), show_alert=True)
            return
        if not days:
            bot.answer_callback_query(cb.id, "Свободного времени для переноса нет", show_alert=True)
            return
        bot.answer_callback_query(cb.id)
        edit(bot, cb, "Выберите новую дату:", kb.days_kb(t.service_id, days, ticket_id=t.id))


def register_text_states(bot: TeleBot) -> None:
    @bot.message_handler(content_types=["text"],
                         func=lambda m: states.get_name(m.from_user.id) == states.CANCEL_REASON)
    def cancel_reason(m: Message) -> None:
        user = need_user(bot, m)
        if not user:
            return
        data = states.get_data(m.from_user.id)
        try:
            t = backend.cancel(user, data["ticket_id"], m.text)
        except BookingError as e:
            bot.send_message(m.chat.id, str(e))
            return
        states.clear(m.from_user.id)
        bot.send_message(m.chat.id, f"Запрос на отмену записи {esc(t.number)} отправлен сотруднику. "
                                    "Мы сообщим о решении.")
