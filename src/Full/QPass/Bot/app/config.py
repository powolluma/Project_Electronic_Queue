import os

from dotenv import load_dotenv

load_dotenv()

BOT_TOKEN: str = os.getenv("BOT_TOKEN", "").strip()
DEV_MODE: bool = os.getenv("DEV_MODE", "0").strip() not in ("0", "", "false", "False")

# Бот не работает с БД напрямую — все данные он берёт у сервера QPass.Server
API_URL: str = os.getenv("API_URL", "http://localhost:5080").strip()
# Общий ключ бота (должен совпадать с Bot:Key в Server/appsettings.json)
BOT_KEY: str = os.getenv("BOT_KEY", "qpass-dev-bot-key").strip()
