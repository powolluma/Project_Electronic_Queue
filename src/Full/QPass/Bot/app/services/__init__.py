"""Слой данных бота: запросы к серверу QPass.Server (бот напрямую с БД не работает)."""
from app import config

from .api_backend import ApiBackend
from .models import BookingError

backend = ApiBackend(config.API_URL, config.BOT_KEY)

__all__ = ["backend", "BookingError", "ApiBackend"]
