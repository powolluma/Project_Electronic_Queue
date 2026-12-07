from __future__ import annotations

from telebot import TeleBot
from telebot.types import CallbackQuery, Message

from app import keyboards as kb, states
from app.handlers.common import edit, need_user
from app.services import backend
from app.texts import SUPPORT_CATEGORIES, SUPPORT_STATUS, dt_label, esc


def register(bot: TeleBot) -> None:
    @bot.message_handler(func=lambda m: m.text == kb.BTN_SUPPORT)
    def support_menu(m: Message) -> None:
        if need_user(bot, m):
            states.clear(m.from_user.id)
            bot.send_message(m.chat.id, "Техподдержка. Что нужно сделать?", reply_markup=kb.support_menu_kb())

    @bot.callback_query_handler(func=kb.is_act("sup_new"))
    def sup_new(cb: CallbackQuery) -> None:
        if need_user(bot, cb):
            bot.answer_callback_query(cb.id)
            edit(bot, cb, "Выберите категорию обращения:", kb.support_categories_kb())

    @bot.callback_query_handler(func=kb.is_cb(kb.SUPCAT))
    def sup_category(cb: CallbackQuery) -> None:
        if not need_user(bot, cb):
            return
        key = kb.unpack(cb.data)[1]
        if key not in SUPPORT_CATEGORIES:
            bot.answer_callback_query(cb.id, "Неизвестная категория", show_alert=True)
            return
        bot.answer_callback_query(cb.id)
        states.set_state(cb.from_user.id, states.SUPPORT_DESCRIPTION, category=key)
        edit(bot, cb, f"Категория: <b>{SUPPORT_CATEGORIES[key]}</b>\n\n"
                      "Опишите проблему одним сообщением (при необходимости укажите номер талона).",
             kb.cancel_input_kb())

    @bot.callback_query_handler(func=kb.is_act("sup_list"))
    def sup_list(cb: CallbackQuery) -> None:
        user = need_user(bot, cb)
        if not user:
            return
        bot.answer_callback_query(cb.id)
        items = backend.support_list(user)
        if not items:
            edit(bot, cb, "Обращений пока нет.", kb.support_menu_kb())
            return
        lines = ["<b>Мои обращения</b>"]
        for r in items:
            lines.append(f"\n№{r.id} · {SUPPORT_CATEGORIES[r.category]} · {dt_label(r.created_at)}\n"
                         f"Статус: {SUPPORT_STATUS[r.status]}")
            if r.response:
                lines.append(f"Ответ: {esc(r.response)}")
        edit(bot, cb, "\n".join(lines), kb.support_menu_kb())


def register_text_states(bot: TeleBot) -> None:
    @bot.message_handler(content_types=["text"],
                         func=lambda m: states.get_name(m.from_user.id) == states.SUPPORT_DESCRIPTION)
    def sup_description(m: Message) -> None:
        user = need_user(bot, m)
        if not user:
            return
        text = m.text.strip()
        if len(text) < 5:
            bot.send_message(m.chat.id, "Опишите проблему подробнее (минимум 5 символов).")
            return
        data = states.get_data(m.from_user.id)
        req = backend.create_support(user, data["category"], text[:2000])
        states.clear(m.from_user.id)
        bot.send_message(m.chat.id, f"✅ Обращение №{req.id} создано. Статус: {SUPPORT_STATUS[req.status]}.\n"
                                    "Ответ придёт в этот чат и появится в разделе «Мои обращения».")
