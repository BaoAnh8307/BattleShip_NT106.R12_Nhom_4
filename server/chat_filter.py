"""Normalize chat for moderation while keeping allowed text as typed."""
from pathlib import Path
import re
import unicodedata

from .protocol import ProtocolError

MAX_CHAT_LENGTH = 250
REPLACEMENT = "bạn có khỏe không?"
WORDS = re.compile(r"[^\W_]+")


def _words(text: str) -> str:
    normalized = unicodedata.normalize("NFKC", text).casefold()
    visible = "".join(char for char in normalized if unicodedata.category(char) != "Cf")
    return " ".join(WORDS.findall(visible))


def _load_blocklist() -> re.Pattern[str]:
    lines = Path(__file__).with_name("chat_blocklist.txt").read_text(encoding="utf-8-sig").splitlines()
    terms = {_words(line) for line in lines if line.strip() and not line.lstrip().startswith("#")}
    alternatives = "|".join(re.escape(term) for term in sorted(terms - {""}))
    return re.compile(rf"(?:^| )(?:{alternatives})(?: |$)") if alternatives else re.compile(r"(?!)")


BLOCKED = _load_blocklist()


def moderate_chat(value: object) -> str:
    if not isinstance(value, str):
        raise ProtocolError("INVALID_PARAMS", "Nội dung chat phải là chuỗi")
    text = value.strip()
    if not 1 <= len(text) <= MAX_CHAT_LENGTH or any(
        unicodedata.category(char) in {"Cc", "Cs", "Zl", "Zp"} for char in text
    ):
        raise ProtocolError("INVALID_PARAMS", f"Tin nhắn phải có một dòng, từ 1 đến {MAX_CHAT_LENGTH} ký tự")
    return REPLACEMENT if BLOCKED.search(_words(text)) else text