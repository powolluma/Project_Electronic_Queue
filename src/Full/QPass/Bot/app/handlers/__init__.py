from telebot import TeleBot

from . import booking, my, profile, support


def register_all(bot: TeleBot) -> None:
    # Telebot выбирает первый подходящий обработчик в порядке регистрации.
    # profile первым: /start, меню, привязка и команды должны срабатывать в любом состоянии;
    # обработчики, ждущие текст (причина отмены, описание обращения), регистрируются последними.
    profile.register(bot)
    booking.register(bot)
    my.register(bot)
    support.register(bot)
    my.register_text_states(bot)
    support.register_text_states(bot)
