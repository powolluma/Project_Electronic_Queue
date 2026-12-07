"""
Отправка уведомлений в Telegram.

Бот не умеет "слушать" сервер, поэтому делает наоборот: каждые несколько секунд сам спрашивает у сервера,
есть ли новые уведомления (преподавателю — "студент записался", студенту — напоминания и вызов в очередь),
пишет их людям в личные сообщения и сообщает серверу, что отправил.
Работает в отдельном потоке, поэтому не мешает обычной работе бота (кнопкам и командам).
"""
from __future__ import annotations

import logging
import threading
import time

from telebot import TeleBot

from app.services import backend

# Как часто спрашивать сервер (секунды)
POLL_SECONDS = 5

log = logging.getLogger(__name__)


def _loop(bot: TeleBot) -> None:
    while True:
        try:
            for item in backend.pending_notifications():
                ok = True
                try:
                    bot.send_message(item["telegramId"], "🔔 " + item["text"])
                except Exception:
                    # Например, человек заблокировал бота: помечаем как неудачное, чтобы не пытаться вечно
                    log.warning("Не удалось отправить уведомление %s", item["id"], exc_info=True)
                    ok = False
                backend.notification_done(item["id"], ok)
        except Exception:
            # Сервер выключен или недоступен — просто попробуем ещё раз через несколько секунд
            log.debug("Сервер уведомлений недоступен", exc_info=True)
        time.sleep(POLL_SECONDS)


def start(bot: TeleBot) -> None:
    """Запустить фоновую отправку уведомлений (daemon: поток закроется вместе с ботом)."""
    threading.Thread(target=_loop, args=(bot,), daemon=True, name="notifier").start()
