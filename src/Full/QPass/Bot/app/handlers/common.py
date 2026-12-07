from __future__ import annotations

from telebot import TeleBot
from telebot.apihelper import ApiTelegramException
from telebot.types import CallbackQuery, InlineKeyboardMarkup, Message

from app.services import BookingError, backend
from app.services.models import User

NOT_LINKED = (
    "Аккаунт не привязан. Получите одноразовый код в личном кабинете приложения "
    "и отправьте его сюда (6 цифр)."
)


def need_user(bot: TeleBot, event: Message | CallbackQuery) -> User | None:
    """Возвращает пользователя по Telegram ID или просит привязать аккаунт."""
    try:
        user = backend.get_user(event.from_user.id)
    except BookingError as e:
        # Сервер недоступен
        if isinstance(event, CallbackQuery):
            bot.answer_callback_query(event.id, str(e), show_alert=True)
        else:
            bot.send_message(event.chat.id, str(e))
        return None
    if user is None:
        if isinstance(event, CallbackQuery):
            bot.answer_callback_query(event.id, "Сначала привяжите аккаунт", show_alert=True)
        else:
            bot.send_message(event.chat.id, NOT_LINKED)
    return user


def edit(bot: TeleBot, cb: CallbackQuery, text: str, kb: InlineKeyboardMarkup | None = None) -> None:
    """Правит сообщение с кнопками; повторное нажатие с тем же содержимым игнорируется."""
    try:
        bot.edit_message_text(text, cb.message.chat.id, cb.message.message_id, reply_markup=kb)
    except ApiTelegramException as e:
        if "message is not modified" not in str(e):
            raise
