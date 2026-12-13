"""Translate protocol requests into DB + game actions, produce notifications."""
from __future__ import annotations

from typing import Any

from .protocol import (
    ProtocolError,
    event,
    parse_optional_email,
    require_credentials,
    require_email,
    require_otp_reset,
    require_version,
)
from .session_manager import ClientSession, Notification, SessionManager

ROOM_STATES = {
    "LIST_ROOMS": ("AUTHED",), "CREATE_ROOM": ("AUTHED",), "JOIN_ROOM": ("AUTHED",),
    "GET_ROOM": ("IN_ROOM", "AUTHED"), "LEAVE_ROOM": ("IN_ROOM", "AUTHED"),
    "KICK_GUEST": ("IN_ROOM",),
    "ROOM_READY": ("IN_ROOM",), "LOCK_ROOM": ("IN_ROOM",), "START_ROOM": ("IN_ROOM",),
}

CLIENT_TYPES = {
    *ROOM_STATES,
    "REGISTER", "LOGIN", "FORGOT_PASSWORD", "RESET_PASSWORD",
    "FIND_MATCH", "PLACE_SHIPS", "READY", "FIRE", "SURRENDER",
    "GET_STATS", "GET_HISTORY", "PING",
    "GET_LOBBY_CHAT", "SEND_LOBBY_CHAT", "SEND_MATCH_CHAT",
}

ALLOWED_STATES = {
    **ROOM_STATES,
    "REGISTER": ("CONNECTED",),
    "LOGIN": ("CONNECTED",),
    "FORGOT_PASSWORD": ("CONNECTED",),
    "RESET_PASSWORD": ("CONNECTED",),
    "FIND_MATCH": ("AUTHED",),
    "PLACE_SHIPS": ("PLACING",),
    "READY": ("PLACING",),
    "FIRE": ("PLAYING",),
    "SURRENDER": ("PLACING", "READY", "PLAYING"),
    "GET_STATS": ("AUTHED",),
    "GET_HISTORY": ("AUTHED",),
    "GET_LOBBY_CHAT": ("AUTHED",),
    "SEND_LOBBY_CHAT": ("AUTHED",),
    "SEND_MATCH_CHAT": ("PLAYING",),
}


def dispatch(client: ClientSession, message: dict[str, Any], manager: SessionManager) -> list[Notification]:
    kind, seq, data = message["type"], message["seq"], message["data"]
    if kind not in CLIENT_TYPES:
        raise ProtocolError("UNKNOWN_TYPE", f"Message type không hỗ trợ: {kind}")
    if kind == "PING":
        return [(client, event("PONG", ref=seq))]
    # Machine-state validation comes first, as required by PROTOCOL.md section 4.
    manager._require_state(client, *ALLOWED_STATES[kind])
    if kind in ROOM_STATES:
        return manager.room_request(client, kind, data, seq)
    if kind == "GET_LOBBY_CHAT":
        return [(client, event("LOBBY_CHAT_HISTORY", {"messages": manager.lobby_chat_history(client)}, seq))]
    if kind == "SEND_LOBBY_CHAT":
        return [(client, event("ACK", ref=seq)), *manager.send_lobby_chat(client, data.get("text"))]
    if kind == "SEND_MATCH_CHAT":
        return [(client, event("ACK", ref=seq)), *manager.send_match_chat(client, data.get("match_id"), data.get("text"))]
    if kind == "REGISTER":
        require_version(data)
        username, password = require_credentials(data, register=True)
        email = parse_optional_email(data)
        manager.register_account(username, password, email)
        return [(client, event("ACK", ref=seq))]
    if kind == "FORGOT_PASSWORD":
        require_version(data)
        email = require_email(data)
        manager.forgot_password(client, email)
        return [(client, event("ACK", ref=seq))]
    if kind == "RESET_PASSWORD":
        require_version(data)
        email, otp, new_password = require_otp_reset(data)
        manager.reset_password(client, email, otp, new_password)
        return [(client, event("ACK", ref=seq))]
    if kind == "LOGIN":
        require_version(data)
        username, password = require_credentials(data)
        result = manager.login(client, username, password)
        return [(client, event("LOGIN_OK", result, seq))]
    if kind == "FIND_MATCH":
        notes = manager.find_match(client)
        return [(client, event("ACK", ref=seq)), *notes]
    if kind == "PLACE_SHIPS":
        if "ships" not in data:
            raise ProtocolError("INVALID_PARAMS", "Thiếu data.ships")
        manager.place_ships(client, data["ships"])
        return [(client, event("ACK", ref=seq))]
    if kind == "READY":
        notes = manager.ready(client)
        return [(client, event("ACK", ref=seq)), *notes]
    if kind == "FIRE":
        if "x" not in data or "y" not in data or type(data["x"]) is not int or type(data["y"]) is not int:
            raise ProtocolError("INVALID_PARAMS", "x và y phải là số nguyên")
        return manager.fire(client, data["x"], data["y"], seq)
    if kind == "SURRENDER":
        return manager.surrender(client, seq)
    if kind == "GET_STATS":
        return [(client, event("STATS", manager.stats(client), seq))]
    if kind == "GET_HISTORY":
        limit = data.get("limit", 20)
        if type(limit) is not int or limit < 1:
            raise ProtocolError("INVALID_PARAMS", "limit phải là số nguyên dương")
        return [(client, event("HISTORY", {"matches": manager.history(client, min(limit, 50))}, seq))]
    raise AssertionError("Unreachable")
