import logging
import sys

import telebot
from telebot.types import BotCommand

from app import config
from app.handlers import register_all
from app import notifier


def main() -> None:
    if not config.BOT_TOKEN:
        sys.exit("Не задан BOT_TOKEN. Скопируйте .env.example в .env и впишите токен от @BotFather.")

    bot = telebot.TeleBot(config.BOT_TOKEN, parse_mode="HTML")
    register_all(bot)
    notifier.start(bot)   # фоновая отправка уведомлений (студент записался, вызов в очередь и т.д.)

    commands = [BotCommand("start", "Начать / меню"),
                BotCommand("help", "Помощь")]
    if config.DEV_MODE:
        commands += [BotCommand("dev_complete", "[тест] завершить приём (+10)"),
                     BotCommand("dev_noshow", "[тест] отметить неявку (−20)"),
                     BotCommand("dev_reset", "[тест] сбросить записи и репутацию")]
    bot.set_my_commands(commands)

    logging.info("Бот запущен. Сервер: %s, DEV_MODE=%s", config.API_URL, config.DEV_MODE)
    bot.infinity_polling(skip_pending=True)


if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO)
    main()
