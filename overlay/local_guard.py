"""Keeps the bridge private to this computer: other web pages must not read it or change its settings."""
from __future__ import annotations

from urllib.parse import urlsplit

LOCAL_HOSTS = {"127.0.0.1", "localhost"}
LOCAL_ORIGIN = r"https?://(127\.0\.0\.1|localhost)(:\d+)?"


def _host_of(url: str) -> str | None:
    try:
        return urlsplit(url).hostname
    except ValueError:
        return None


class LocalOnly:
    """Checks Host too: a page can point its own domain at 127.0.0.1 and pass as the same origin."""

    def __init__(self, app):
        self.app = app

    @staticmethod
    def allows(headers: dict[bytes, bytes]) -> bool:
        if _host_of("//" + headers.get(b"host", b"").decode("latin-1")) not in LOCAL_HOSTS:
            return False
        origin = headers.get(b"origin")
        return origin is None or _host_of(origin.decode("latin-1")) in LOCAL_HOSTS

    async def __call__(self, scope, receive, send):
        if scope["type"] not in ("http", "websocket") or self.allows(dict(scope["headers"])):
            await self.app(scope, receive, send)
        elif scope["type"] == "websocket":
            await receive()
            await send({"type": "websocket.close", "code": 1008})
        else:
            await send({"type": "http.response.start", "status": 403, "headers": [(b"content-type", b"text/plain")]})
            await send({"type": "http.response.body", "body": b"Only pages from this computer can use NORN"})
