"""OTP generation/verification and Gmail SMTP delivery for password reset."""
from __future__ import annotations

import hmac
import html
import os
import secrets
import smtplib
import ssl
import time
from dataclasses import dataclass
from email.message import EmailMessage
from pathlib import Path
from threading import Lock
from typing import Callable

from .protocol import ProtocolError


def _read_dotenv() -> dict[str, str]:
    """Read key=value pairs from repo-root .env if present (no external dependency)."""
    env_path = Path(__file__).resolve().parent.parent / ".env"
    if not env_path.is_file():
        return {}
    values: dict[str, str] = {}
    for raw_line in env_path.read_text(encoding="utf-8").splitlines():
        line = raw_line.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, val = line.split("=", 1)
        key = key.strip()
        val = val.strip().strip('"').strip("'")
        if key:
            values[key] = val
    return values


@dataclass(frozen=True)
class SmtpConfig:
    host: str = "smtp.gmail.com"
    port: int = 587
    user: str = ""
    password: str = ""
    sender: str = ""

    @property
    def is_configured(self) -> bool:
        return bool(self.host and self.user and self.password)

    @property
    def from_address(self) -> str:
        return self.sender or self.user

    @classmethod
    def from_env(cls) -> "SmtpConfig":
        dotenv = _read_dotenv()

        def get(name: str, default: str = "") -> str:
            return os.getenv(name) if name in os.environ else dotenv.get(name, default)

        port_raw = get("BATTLESHIP_SMTP_PORT", "587")
        try:
            port = int(port_raw)
        except ValueError:
            port = 587
        user = get("BATTLESHIP_SMTP_USER", "").strip()
        return cls(
            host=get("BATTLESHIP_SMTP_HOST", "smtp.gmail.com").strip(),
            port=port,
            user=user,
            password=get("BATTLESHIP_SMTP_PASS", "").strip(),
            sender=get("BATTLESHIP_SMTP_FROM", "").strip() or user,
        )


def send_otp_via_gmail_smtp(
    smtp_config: SmtpConfig,
    recipient_email: str,
    username: str,
    otp_code: str,
    valid_minutes: int = 5,
) -> None:
    """Send a 6-digit password reset OTP via Gmail SMTP (STARTTLS on 587 or SSL on 465)."""
    if not smtp_config.is_configured:
        raise ProtocolError(
            "SERVER_ERROR",
            "Server chưa cấu hình Gmail SMTP (thiếu BATTLESHIP_SMTP_USER / BATTLESHIP_SMTP_PASS).",
        )

    msg = EmailMessage()
    msg["Subject"] = "[BattleShip NT106] Mã OTP đặt lại mật khẩu"
    msg["From"] = f"BattleShip NT106 <{smtp_config.from_address}>"
    msg["To"] = recipient_email
    msg.set_content(
        f"Xin chào {username},\n\n"
        f"Mã OTP đặt lại mật khẩu BattleShip của bạn là: {otp_code}\n"
        f"Mã có hiệu lực trong {valid_minutes} phút và chỉ sử dụng được một lần.\n\n"
        f"Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này."
    )
    msg.add_alternative(
        f"""
        <div style="font-family:Segoe UI,Arial,sans-serif;max-width:520px;margin:auto;padding:24px;border:1px solid #d9e2ec;border-radius:8px;background:#ffffff;">
            <h2 style="color:#1b4f72;margin-top:0;">Khôi phục mật khẩu BattleShip</h2>
            <p>Xin chào tài khoản <strong>{html.escape(username)}</strong>,</p>
            <p>Mã xác thực (OTP) để đặt lại mật khẩu của bạn là:</p>
            <div style="font-size:28px;font-weight:bold;letter-spacing:6px;color:#0e2238;background:#eef5fc;padding:14px 20px;text-align:center;border-radius:6px;margin:16px 0;">
                {html.escape(otp_code)}
            </div>
            <p>Mã này có hiệu lực trong <strong>{valid_minutes} phút</strong> và chỉ dùng được một lần.</p>
            <p style="color:#627d98;font-size:12px;">Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email này.</p>
        </div>
        """,
        subtype="html",
    )

    context = ssl.create_default_context()
    try:
        if smtp_config.port == 465:
            with smtplib.SMTP_SSL(smtp_config.host, smtp_config.port, timeout=15, context=context) as smtp:
                smtp.login(smtp_config.user, smtp_config.password)
                smtp.send_message(msg)
        else:
            with smtplib.SMTP(smtp_config.host, smtp_config.port, timeout=15) as smtp:
                smtp.ehlo()
                if smtp.has_extn("STARTTLS"):
                    smtp.starttls(context=context)
                    smtp.ehlo()
                smtp.login(smtp_config.user, smtp_config.password)
                smtp.send_message(msg)
    except smtplib.SMTPAuthenticationError as exc:
        raise ProtocolError(
            "SERVER_ERROR",
            "Xác thực Gmail SMTP thất bại (kiểm tra App Password của server).",
        ) from exc
    except (OSError, smtplib.SMTPException) as exc:
        raise ProtocolError(
            "SERVER_ERROR",
            f"Không gửi được email OTP qua SMTP: {exc}",
        ) from exc


@dataclass
class _OtpEntry:
    code: str
    issued_at: float
    expires_at: float
    attempts: int = 0


class OtpResetStore:
    """Thread-safe in-memory store for single-use 6-digit password reset OTPs."""

    OTP_TTL_SECONDS = 300
    RESEND_COOLDOWN_SECONDS = 30
    MAX_FAILED_ATTEMPTS = 5

    def __init__(self, clock: Callable[[], float] | None = None):
        self._clock = clock or time.monotonic
        self._lock = Lock()
        self._entries: dict[str, _OtpEntry] = {}

    def issue_otp(self, email: str) -> str:
        key = email.strip().lower()
        now = self._clock()
        with self._lock:
            existing = self._entries.get(key)
            if existing is not None:
                elapsed = now - existing.issued_at
                if elapsed < self.RESEND_COOLDOWN_SECONDS:
                    remaining = max(1, int(self.RESEND_COOLDOWN_SECONDS - elapsed + 0.999))
                    raise ProtocolError(
                        "OTP_COOLDOWN",
                        f"Vui lòng chờ {remaining} giây trước khi gửi lại mã OTP.",
                    )

            code = f"{secrets.randbelow(900_000) + 100_000}"
            self._entries[key] = _OtpEntry(
                code=code,
                issued_at=now,
                expires_at=now + self.OTP_TTL_SECONDS,
                attempts=0,
            )
            return code

    def clear_otp(self, email: str) -> None:
        key = email.strip().lower()
        with self._lock:
            self._entries.pop(key, None)

    def verify_otp(self, email: str, entered_otp: str) -> None:
        key = email.strip().lower()
        now = self._clock()
        with self._lock:
            entry = self._entries.get(key)
            if entry is None:
                raise ProtocolError("INVALID_OTP", "Chưa yêu cầu mã OTP hoặc mã đã hết hạn.")

            if now > entry.expires_at:
                self._entries.pop(key, None)
                raise ProtocolError("OTP_EXPIRED", "Mã OTP đã hết hạn. Vui lòng yêu cầu mã mới.")

            if entry.attempts >= self.MAX_FAILED_ATTEMPTS:
                self._entries.pop(key, None)
                raise ProtocolError("OTP_LOCKED", "Bạn đã nhập sai OTP quá 5 lần. Vui lòng yêu cầu mã mới.")

            if not hmac.compare_digest(entry.code, entered_otp.strip()):
                entry.attempts += 1
                remaining = self.MAX_FAILED_ATTEMPTS - entry.attempts
                if remaining <= 0:
                    self._entries.pop(key, None)
                    raise ProtocolError("OTP_LOCKED", "Bạn đã nhập sai OTP quá 5 lần. Vui lòng yêu cầu mã mới.")
                raise ProtocolError("INVALID_OTP", f"Mã OTP không chính xác (còn {remaining} lần thử).")

            # Single-use: consume OTP immediately on success.
            self._entries.pop(key, None)
