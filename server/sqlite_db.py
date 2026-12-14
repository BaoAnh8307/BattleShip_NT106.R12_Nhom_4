"""Local SQLite fallback DB with the same interface as database.database (for local testing when SQL Server is stopped)."""
from __future__ import annotations

import hashlib
import hmac
import os
import sqlite3
from contextlib import closing
from pathlib import Path

DB_PATH = Path(__file__).resolve().parent.parent / "battleship_local.db"
ITERATIONS = 200_000


class DbError(Exception):
    def __init__(self, code: str):
        super().__init__(code)
        self.code = code


def _connect() -> sqlite3.Connection:
    conn = sqlite3.connect(DB_PATH)
    conn.row_factory = sqlite3.Row
    conn.execute("PRAGMA foreign_keys = ON")
    return conn


def _init_schema() -> None:
    with closing(_connect()) as conn:
        conn.executescript(
            """
            CREATE TABLE IF NOT EXISTS Users (
                user_id       INTEGER PRIMARY KEY AUTOINCREMENT,
                username      TEXT NOT NULL UNIQUE COLLATE NOCASE,
                email         TEXT NULL,
                password_hash BLOB NOT NULL,
                salt          BLOB NOT NULL,
                created_at    TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ', 'now'))
            );
            CREATE UNIQUE INDEX IF NOT EXISTS UX_Users_Email
                ON Users(email) WHERE email IS NOT NULL;
            CREATE TABLE IF NOT EXISTS Matches (
                match_id    INTEGER PRIMARY KEY AUTOINCREMENT,
                player1_id  INTEGER NOT NULL REFERENCES Users(user_id),
                player2_id  INTEGER NOT NULL REFERENCES Users(user_id),
                winner_id   INTEGER NULL REFERENCES Users(user_id),
                end_reason  TEXT NULL,
                total_shots INTEGER NULL,
                started_at  TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ', 'now')),
                ended_at    TEXT NULL
            );
            """
        )
        conn.commit()


def _hash(password: str, salt: bytes) -> bytes:
    return hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, ITERATIONS)


def _normalize_email(email: str | None) -> str | None:
    if email is None:
        return None
    cleaned = email.strip().lower()
    return cleaned or None


_init_schema()


def register(username: str, password: str, email: str | None = None) -> int:
    normalized_email = _normalize_email(email)
    salt = os.urandom(16)
    pw_hash = _hash(password, salt)
    with closing(_connect()) as conn:
        cur = conn.cursor()
        try:
            cur.execute(
                "INSERT INTO Users (username, email, password_hash, salt) VALUES (?, ?, ?, ?)",
                (username, normalized_email, pw_hash, salt),
            )
            user_id = int(cur.lastrowid)
        except sqlite3.IntegrityError:
            if normalized_email is not None:
                if cur.execute("SELECT 1 FROM Users WHERE email = ?", (normalized_email,)).fetchone():
                    raise DbError("EMAIL_TAKEN")
            raise DbError("USERNAME_TAKEN")
        conn.commit()
    return user_id


def login(username: str, password: str) -> dict:
    with closing(_connect()) as conn:
        row = conn.execute(
            "SELECT user_id, username, password_hash, salt FROM Users WHERE username = ?",
            (username,),
        ).fetchone()
    if row is None:
        _hash(password, os.urandom(16))
        raise DbError("AUTH_FAILED")
    if not hmac.compare_digest(_hash(password, bytes(row["salt"])), bytes(row["password_hash"])):
        raise DbError("AUTH_FAILED")
    return {"user_id": row["user_id"], "username": row["username"]}


def get_user_by_email(email: str) -> dict | None:
    normalized_email = _normalize_email(email)
    if normalized_email is None:
        return None
    with closing(_connect()) as conn:
        row = conn.execute(
            "SELECT user_id, username, email FROM Users WHERE email = ?",
            (normalized_email,),
        ).fetchone()
    if row is None:
        return None
    return {"user_id": row["user_id"], "username": row["username"], "email": row["email"]}


def reset_password_by_email(email: str, new_password: str) -> bool:
    normalized_email = _normalize_email(email)
    if normalized_email is None:
        raise DbError("EMAIL_NOT_FOUND")
    salt = os.urandom(16)
    pw_hash = _hash(new_password, salt)
    with closing(_connect()) as conn:
        cur = conn.cursor()
        cur.execute(
            "UPDATE Users SET password_hash = ?, salt = ? WHERE email = ?",
            (pw_hash, salt, normalized_email),
        )
        if cur.rowcount == 0:
            raise DbError("EMAIL_NOT_FOUND")
        conn.commit()
    return True


def create_match(player1_id: int, player2_id: int) -> int:
    with closing(_connect()) as conn:
        cur = conn.cursor()
        cur.execute("INSERT INTO Matches (player1_id, player2_id) VALUES (?, ?)", (player1_id, player2_id))
        mid = int(cur.lastrowid)
        conn.commit()
    return mid


def finish_match(match_id: int, winner_id: int, reason: str, total_shots: int) -> None:
    with closing(_connect()) as conn:
        conn.execute(
            "UPDATE Matches SET winner_id = ?, end_reason = ?, total_shots = ?, "
            "ended_at = strftime('%Y-%m-%dT%H:%M:%SZ', 'now') WHERE match_id = ? AND ended_at IS NULL",
            (winner_id, reason, total_shots, match_id),
        )
        conn.commit()


def get_stats(user_id: int) -> dict:
    with closing(_connect()) as conn:
        row = conn.execute(
            "SELECT COUNT(*), COALESCE(SUM(CASE WHEN winner_id = ? THEN 1 ELSE 0 END), 0) "
            "FROM Matches WHERE (player1_id = ? OR player2_id = ?) AND ended_at IS NOT NULL",
            (user_id, user_id, user_id),
        ).fetchone()
    played, wins = row[0], row[1]
    return {"played": played, "wins": wins, "losses": played - wins}


def get_history(user_id: int, limit: int = 20) -> list[dict]:
    limit = max(1, min(int(limit), 50))
    with closing(_connect()) as conn:
        rows = conn.execute(
            "SELECT m.match_id, u.username, "
            "CASE WHEN m.winner_id = ? THEN 'WIN' ELSE 'LOSE' END, "
            "m.total_shots, m.started_at, m.ended_at "
            "FROM Matches m "
            "JOIN Users u ON u.user_id = CASE WHEN m.player1_id = ? THEN m.player2_id ELSE m.player1_id END "
            "WHERE (m.player1_id = ? OR m.player2_id = ?) AND m.ended_at IS NOT NULL "
            "ORDER BY m.ended_at DESC LIMIT ?",
            (user_id, user_id, user_id, user_id, limit),
        ).fetchall()
    return [
        {
            "match_id": r[0],
            "opponent": r[1],
            "result": r[2],
            "total_shots": r[3],
            "started_at": r[4],
            "ended_at": r[5],
        }
        for r in rows
    ]
