"""Unit and TCP integration tests for FORGOT_PASSWORD / RESET_PASSWORD over Gmail SMTP."""
from __future__ import annotations

import json
import socket
import unittest

from server.config import Config
from server.main import BattleShipTCPServer
from server.otp_service import OtpResetStore, SmtpConfig, send_otp_via_gmail_smtp
from server.protocol import ProtocolError
from server.session_manager import ClientSession, SessionManager


class _FakeEmailDB:
    class DbError(Exception):
        def __init__(self, code: str):
            super().__init__(code)
            self.code = code

    def __init__(self) -> None:
        self.users: dict[str, dict] = {}

    def register(self, username: str, password: str, email: str | None = None) -> int:
        if any(u.lower() == username.lower() for u in self.users):
            raise self.DbError("USERNAME_TAKEN")
        if email is not None and any(
            v["email"] is not None and v["email"].lower() == email.lower()
            for v in self.users.values()
        ):
            raise self.DbError("EMAIL_TAKEN")
        uid = len(self.users) + 1
        self.users[username] = {"user_id": uid, "username": username, "password": password, "email": email}
        return uid

    def login(self, username: str, password: str) -> dict:
        row = self.users.get(username)
        if row is None or row["password"] != password:
            raise self.DbError("AUTH_FAILED")
        return {"user_id": row["user_id"], "username": row["username"]}

    def get_user_by_email(self, email: str) -> dict | None:
        for row in self.users.values():
            if row["email"] and row["email"].lower() == email.lower():
                return {"user_id": row["user_id"], "username": row["username"], "email": row["email"]}
        return None

    def reset_password_by_email(self, email: str, new_password: str) -> bool:
        for row in self.users.values():
            if row["email"] and row["email"].lower() == email.lower():
                row["password"] = new_password
                return True
        raise self.DbError("EMAIL_NOT_FOUND")


class TestOtpStore(unittest.TestCase):
    def test_otp_lifecycle_cooldown_expiry_and_lockout(self) -> None:
        now = 100.0
        store = OtpResetStore(clock=lambda: now)

        otp = store.issue_otp("Khoi@Gmail.com")
        self.assertEqual(len(otp), 6)
        self.assertTrue(otp.isdigit())

        with self.assertRaises(ProtocolError) as ctx:
            store.issue_otp("khoi@gmail.com")
        self.assertEqual(ctx.exception.code, "OTP_COOLDOWN")

        now += 31.0
        otp2 = store.issue_otp("khoi@gmail.com")
        self.assertEqual(len(otp2), 6)

        wrong = "000000" if otp2 != "000000" else "111111"
        for i in range(4):
            with self.assertRaises(ProtocolError) as err:
                store.verify_otp("khoi@gmail.com", wrong)
            self.assertEqual(err.exception.code, "INVALID_OTP", f"attempt {i + 1}")

        with self.assertRaises(ProtocolError) as locked:
            store.verify_otp("khoi@gmail.com", wrong)
        self.assertEqual(locked.exception.code, "OTP_LOCKED")

        now += 31.0
        otp3 = store.issue_otp("khoi@gmail.com")
        now += 301.0
        with self.assertRaises(ProtocolError) as expired:
            store.verify_otp("khoi@gmail.com", otp3)
        self.assertEqual(expired.exception.code, "OTP_EXPIRED")

    def test_unconfigured_smtp_raises_clear_error(self) -> None:
        with self.assertRaises(ProtocolError) as ctx:
            send_otp_via_gmail_smtp(SmtpConfig(user="", password=""), "a@gmail.com", "khoi", "123456")
        self.assertEqual(ctx.exception.code, "SERVER_ERROR")


class TestForgotPasswordTcpFlow(unittest.TestCase):
    def test_tcp_register_forgot_reset_and_login_with_new_password(self) -> None:
        db = _FakeEmailDB()
        sent_emails: list[tuple[str, str, str]] = []

        server = BattleShipTCPServer(Config(host="127.0.0.1", port=0), db)
        server.manager = SessionManager(
            db,
            otp_mailer=lambda email, username, otp: sent_emails.append((email, username, otp)),
        )

        import threading
        thread = threading.Thread(target=server.serve_forever, kwargs={"poll_interval": 0.05}, daemon=True)
        thread.start()
        try:
            with socket.create_connection(server.server_address, timeout=3) as sock:
                reader = sock.makefile("rb")
                seq = 0

                def call(kind: str, data: dict) -> dict:
                    nonlocal seq
                    seq += 1
                    payload = json.dumps({"type": kind, "seq": seq, "data": data}) + "\n"
                    sock.sendall(payload.encode("utf-8"))
                    line = reader.readline()
                    self.assertTrue(line)
                    return json.loads(line.decode("utf-8"))

                res = call("REGISTER", {
                    "username": "khoi01",
                    "password": "oldpassword",
                    "email": "khoi01@gmail.com",
                    "version": 1,
                })
                self.assertEqual(res["type"], "ACK")

                missing = call("FORGOT_PASSWORD", {"email": "unknown@gmail.com", "version": 1})
                self.assertEqual(missing["type"], "ERROR")
                self.assertEqual(missing["data"]["code"], "EMAIL_NOT_FOUND")

                forgot = call("FORGOT_PASSWORD", {"email": "KHOI01@gmail.com", "version": 1})
                self.assertEqual(forgot["type"], "ACK")
                self.assertEqual(len(sent_emails), 1)
                email_to, uname, otp = sent_emails[0]
                self.assertEqual(email_to, "khoi01@gmail.com")
                self.assertEqual(uname, "khoi01")

                reset = call("RESET_PASSWORD", {
                    "email": "khoi01@gmail.com",
                    "otp": otp,
                    "new_password": "newpassword123",
                    "version": 1,
                })
                self.assertEqual(reset["type"], "ACK")

                old_login = call("LOGIN", {"username": "khoi01", "password": "oldpassword", "version": 1})
                self.assertEqual(old_login["type"], "ERROR")
                self.assertEqual(old_login["data"]["code"], "AUTH_FAILED")

                new_login = call("LOGIN", {"username": "khoi01", "password": "newpassword123", "version": 1})
                self.assertEqual(new_login["type"], "LOGIN_OK")
                self.assertEqual(new_login["data"]["username"], "khoi01")
        finally:
            server.shutdown()
            server.server_close()


if __name__ == "__main__":
    unittest.main()
