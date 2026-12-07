from __future__ import annotations

from datetime import datetime

from telebot import TeleBot
from telebot.types import CallbackQuery, Message

from app import keyboards as kb, states
from app.handlers.common import edit, need_user
from app.services import BookingError, backend
from app.texts import day_label, esc, ticket_text


def register(bot: TeleBot) -> None:
    def show_ticket(cb: CallbackQuery, t, title: str) -> None:
        svc = backend.service(t.service_id)
        dept = backend.department(svc.dept_id)
        slot = backend.slot(t.slot_id) if t.slot_id else None
        pos = backend.queue_position(t)
        edit(bot, cb, f"{title}\n\n{ticket_text(t, svc.name, dept.name, slot, pos)}")

    @bot.message_handler(func=lambda m: m.text == kb.BTN_BOOK)
    def book_start(m: Message) -> None:
        states.clear(m.from_user.id)
        if need_user(bot, m):
            bot.send_message(m.chat.id, "Выберите подразделение:",
                             reply_markup=kb.departments_kb(backend.departments_list()))

    @bot.callback_query_handler(func=kb.is_act("back_deps"))
    def back_deps(cb: CallbackQuery) -> None:
        bot.answer_callback_query(cb.id)
        edit(bot, cb, "Выберите подразделение:", kb.departments_kb(backend.departments_list()))

    @bot.callback_query_handler(func=kb.is_cb(kb.DEP))
    def pick_dep(cb: CallbackQuery) -> None:
        if not need_user(bot, cb):
            return
        bot.answer_callback_query(cb.id)
        dept = backend.department(int(kb.unpack(cb.data)[1]))
        edit(bot, cb, f"<b>{esc(dept.name)}</b>\n📍 {esc(dept.location)}\n\nВыберите услугу:",
             kb.services_kb(backend.services_list(dept.id)))

    @bot.callback_query_handler(func=kb.is_cb(kb.SVC))
    def pick_svc(cb: CallbackQuery) -> None:
        if not need_user(bot, cb):
            return
        bot.answer_callback_query(cb.id)
        svc = backend.service(int(kb.unpack(cb.data)[1]))
        dept = backend.department(svc.dept_id)
        edit(bot, cb, f"<b>{esc(dept.name)} — {esc(svc.name)}</b>\n\nКак хотите записаться?", kb.mode_kb(svc))

    @bot.callback_query_handler(func=kb.is_cb(kb.MODE))
    def pick_mode(cb: CallbackQuery) -> None:
        user = need_user(bot, cb)
        if not user:
            return
        _, svc_id, kind = kb.unpack(cb.data)
        svc_id = int(svc_id)
        if kind == "ticket":
            try:
                t = backend.issue_live(user, svc_id)
            except BookingError as e:
                bot.answer_callback_query(cb.id, str(e), show_alert=True)
                return
            bot.answer_callback_query(cb.id, "Талон выдан")
            show_ticket(cb, t, "✅ <b>Электронный талон получен</b>")
            return

        bot.answer_callback_query(cb.id)
        days = backend.available_days(user, svc_id)
        if not days:
            edit(bot, cb, "Свободного времени нет. Попробуйте позже или выберите другую услугу.",
                 kb.services_kb(backend.services_list(backend.service(svc_id).dept_id)))
            return
        edit(bot, cb, "Выберите дату:", kb.days_kb(svc_id, days))

    @bot.callback_query_handler(func=kb.is_cb(kb.DAY))
    def pick_day(cb: CallbackQuery) -> None:
        user = need_user(bot, cb)
        if not user:
            return
        _, svc_id, d, ticket_id = kb.unpack(cb.data)
        svc_id, ticket_id = int(svc_id), int(ticket_id)
        day = datetime.strptime(d, "%Y%m%d").date()
        exclude = None
        if ticket_id:
            try:
                exclude = backend.ticket(user, ticket_id).slot_id
            except BookingError as e:
                bot.answer_callback_query(cb.id, str(e), show_alert=True)
                return
        items = backend.slots_on(user, svc_id, day, exclude)
        if not items:
            bot.answer_callback_query(cb.id, "На эту дату свободных мест уже нет", show_alert=True)
            return
        bot.answer_callback_query(cb.id)
        edit(bot, cb, f"Свободное время на {day_label(day)}:", kb.slots_kb(items, svc_id, ticket_id))

    @bot.callback_query_handler(func=kb.is_cb(kb.SLOT))
    def pick_slot(cb: CallbackQuery) -> None:
        user = need_user(bot, cb)
        if not user:
            return
        _, slot_id, ticket_id = kb.unpack(cb.data)
        slot_id, ticket_id = int(slot_id), int(ticket_id)
        try:
            if ticket_id:
                t = backend.reschedule(user, ticket_id, slot_id)
                title = "🔁 <b>Запись перенесена</b>"
            else:
                t = backend.book(user, slot_id)
                title = "✅ <b>Вы записаны</b>"
        except BookingError as e:
            bot.answer_callback_query(cb.id, str(e), show_alert=True)
            return
        bot.answer_callback_query(cb.id)
        show_ticket(cb, t, title + "\nНапомним за 24 часа и за 1 час до приёма.")
