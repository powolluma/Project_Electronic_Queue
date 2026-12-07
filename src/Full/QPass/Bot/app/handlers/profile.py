from __future__ import annotations

import re

from telebot import TeleBot
from telebot.types import CallbackQuery, Message, ReplyKeyboardRemove

from app import config, keyboards as kb, states
from app.handlers.common import NOT_LINKED, edit, need_user
from app.services import BookingError, backend
from app.texts import HELP, dt_label, esc

_CODE = re.compile(r"^\s*\d{6}\s*$")


def register(bot: TeleBot) -> None:
    @bot.message_handler(commands=["start"])
    def start(m: Message) -> None:
        states.clear(m.from_user.id)
        try:
            user = backend.get_user(m.from_user.id)
        except BookingError as e:
            bot.send_message(m.chat.id, str(e))
            return
        if user:
            bot.send_message(m.chat.id, f"Здравствуйте, {esc(user.full_name)}! Выберите действие.",
                             reply_markup=kb.main_menu())
            return
        bot.send_message(m.chat.id,
                         f"Добро пожаловать в <b>QPass</b> — электронную очередь колледжа.\n\n{NOT_LINKED}")

    @bot.message_handler(commands=["help"])
    @bot.message_handler(func=lambda m: m.text == kb.BTN_HELP)
    def help_(m: Message) -> None:
        states.clear(m.from_user.id)
        try:
            linked = backend.get_user(m.from_user.id) is not None
        except BookingError as e:
            bot.send_message(m.chat.id, str(e))
            return
        if linked:
            bot.send_message(m.chat.id, HELP, reply_markup=kb.unlink_kb())
        else:
            bot.send_message(m.chat.id, "Бот QPass: запись в очередь колледжа с телефона.\n\n" + NOT_LINKED)

    @bot.message_handler(func=lambda m: m.text == kb.BTN_REP)
    def reputation(m: Message) -> None:
        states.clear(m.from_user.id)
        user = need_user(bot, m)
        if not user:
            return
        r = backend.reputation(user)
        lines = [
            f"⭐ <b>Репутация: {r['value']}</b> из 100",
            f"Уровень: {r['level']}",
            f"Запись доступна на {r['horizon']} дн. вперёд" if r["horizon"]
            else "Предварительная запись закрыта (доступны только обязательные услуги)",
            f"Ограничения: {esc(r['restriction'])}" if r["restriction"] else "Ограничений нет",
        ]
        if r["history"]:
            lines.append("\n<b>Последние изменения</b>")
            for when, delta, reason in r["history"]:
                lines.append(f"{dt_label(when)}: {delta:+d} — {esc(reason)}")
        bot.send_message(m.chat.id, "\n".join(lines))

    # Шестизначное число вне диалога = попытка привязки аккаунта
    @bot.message_handler(func=lambda m: m.text is not None and states.get_name(m.from_user.id) is None
                         and _CODE.match(m.text) is not None)
    def link_code(m: Message) -> None:
        try:
            if backend.get_user(m.from_user.id):
                bot.send_message(m.chat.id, "Аккаунт уже привязан. Отвязать можно в разделе «Помощь».")
                return
            user = backend.link(m.text.strip(), m.from_user.id)
        except BookingError as e:
            bot.send_message(m.chat.id, str(e))
            return
        if user is None:
            bot.send_message(m.chat.id, "Код неверный или уже использован. Получите новый в личном кабинете.")
            return
        bot.send_message(m.chat.id, f"✅ Аккаунт привязан: {esc(user.full_name)}.", reply_markup=kb.main_menu())

    @bot.callback_query_handler(func=kb.is_act("unlink"))
    def unlink_ask(cb: CallbackQuery) -> None:
        bot.answer_callback_query(cb.id)
        edit(bot, cb, "Отвязать аккаунт Telegram? Уведомления в Telegram приходить перестанут.",
             kb.unlink_confirm_kb())

    @bot.callback_query_handler(func=kb.is_act("unlink_yes"))
    def unlink_yes(cb: CallbackQuery) -> None:
        try:
            user = backend.get_user(cb.from_user.id)
            if user:
                backend.unlink(user)
        except BookingError as e:
            bot.answer_callback_query(cb.id, str(e), show_alert=True)
            return
        states.clear(cb.from_user.id)
        bot.answer_callback_query(cb.id)
        edit(bot, cb, "Аккаунт отвязан. Чтобы привязать снова, отправьте код из личного кабинета.")
        bot.send_message(cb.message.chat.id, "Меню скрыто до новой привязки.", reply_markup=ReplyKeyboardRemove())

    @bot.callback_query_handler(func=kb.is_act("sup_cancel"))
    def cancel_generic(cb: CallbackQuery) -> None:
        """Общая кнопка «Отмена» (ввод причины, обращение, отвязка)."""
        states.clear(cb.from_user.id)
        bot.answer_callback_query(cb.id, "Отменено")
        edit(bot, cb, "Действие отменено.")

    # ---- тестовые команды (только при DEV_MODE=1)
    if config.DEV_MODE:
        @bot.message_handler(commands=["dev_complete"])
        def dev_complete(m: Message) -> None:
            if user := need_user(bot, m):
                bot.send_message(m.chat.id, "🛠 " + backend.dev_finish(user, "complete"))

        @bot.message_handler(commands=["dev_noshow"])
        def dev_noshow(m: Message) -> None:
            if user := need_user(bot, m):
                bot.send_message(m.chat.id, "🛠 " + backend.dev_finish(user, "noshow"))

        @bot.message_handler(commands=["dev_reset"])
        def dev_reset(m: Message) -> None:
            if user := need_user(bot, m):
                backend.dev_reset(user)
                bot.send_message(m.chat.id, "🛠 Записи удалены, репутация 100.")
