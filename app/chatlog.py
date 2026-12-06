"""Nhật ký hệ thống dạng file (mức hệ điều hành) để tra soát — mỗi sự kiện MỘT dòng logfmt:

  2026-12-07T02:15:03.120+07:00 INFO  pid=812 event=msg.in session=C12-S3 conv=12 channel=messenger customer="Lê Hoạt" ...

Thư mục gốc LOG_DIR (mặc định /var/log/saleflow-crm nếu ghi được, nếu không thì data/logs), chia theo loại:

  chat/conversations.log        phiên hội thoại: mở / nhận / chuyển / tin vào-ra / lỗi gửi / phiếu hỗ trợ / khảo sát / đóng
  chat/agents.log               nhân viên: đăng nhập, đăng xuất, Sẵn sàng / Bận + lý do / Ngoại tuyến
  connection/webhook.log        KẾT NỐI VÀO: mọi webhook Zalo / Messenger / WhatsApp / SMS (chữ ký, mã trả về, thời gian)
  connection/channel-api.log    KẾT NỐI RA: mọi lệnh gọi API Zalo / Facebook / WhatsApp / Twilio / SMTP / IMAP / Claude
  service/service.log           DỊCH VỤ: khởi động, tiến trình nền, cảnh báo của ứng dụng
  service/error.log             DỊCH VỤ: chỉ lỗi (kèm traceback) từ mọi thành phần
  service/access.log            DỊCH VỤ: thao tác ghi qua API, lỗi HTTP 4xx/5xx, yêu cầu chậm (> 1,5 giây)

LOG_MESSAGE_TEXT: short (mặc định, 200 ký tự đầu) | full | off (không ghi nội dung tin nhắn).
Xoay vòng bởi logrotate (/etc/logrotate.d/saleflow-crm); WatchedFileHandler tự mở lại file sau khi xoay.
"""
import logging
import logging.handlers
import os
import time
from datetime import datetime, timedelta, timezone

import httpx

TZ = timezone(timedelta(hours=7))
_ready = False
chat_log = logging.getLogger("saleflow.chat")
agent_log = logging.getLogger("saleflow.agent")
webhook_log = logging.getLogger("saleflow.webhook")
api_log = logging.getLogger("saleflow.api")
access_log = logging.getLogger("saleflow.access")
FILES = {  # logger -> file (relative to LOG_DIR)
    "saleflow.chat": "chat/conversations.log",
    "saleflow.agent": "chat/agents.log",
    "saleflow.webhook": "connection/webhook.log",
    "saleflow.api": "connection/channel-api.log",
    "saleflow.access": "service/access.log",
}


def log_dir() -> str:
    d = os.getenv("LOG_DIR")
    if not d:
        d = "/var/log/saleflow-crm"
        if not (os.path.isdir(d) and os.access(d, os.W_OK)):
            d = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data", "logs")
    return d


class _Fmt(logging.Formatter):
    def body(self, record) -> str:
        return record.getMessage()

    def format(self, record):
        ts = datetime.fromtimestamp(record.created, TZ).isoformat(timespec="milliseconds")
        msg = self.body(record)
        if record.exc_info:
            msg += " exc=" + _q(self.formatException(record.exc_info).replace("\n", " | "))
        return f"{ts} {record.levelname:<5} pid={record.process} {msg}"


class _AppFmt(_Fmt):
    """Free-text messages of the application (service logs). Never mutates the record (other handlers share it)."""

    def body(self, record) -> str:
        if record.name.startswith("saleflow."):
            return record.getMessage()  # already logfmt
        return f"logger={record.name} msg={_q(record.getMessage())}"


def setup():
    """Idempotent; called at startup by every worker process."""
    global _ready
    if _ready:
        return
    _ready = True
    d = log_dir()
    try:
        for sub in ("chat", "connection", "service"):
            os.makedirs(os.path.join(d, sub), exist_ok=True)
    except OSError:
        logging.getLogger("crm").warning("Không tạo được thư mục log %s — chỉ ghi ra journald", d)
        return

    def handler(name, fmt, level=logging.INFO):
        h = logging.handlers.WatchedFileHandler(os.path.join(d, name), encoding="utf-8")
        h.setFormatter(fmt)
        h.setLevel(level)
        return h

    for lname, fname in FILES.items():
        lg = logging.getLogger(lname)
        lg.setLevel(logging.INFO)
        lg.propagate = False
        lg.addHandler(handler(fname, _Fmt()))
    service_h = handler("service/service.log", _AppFmt(), logging.INFO)
    error_h = handler("service/error.log", _AppFmt(), logging.ERROR)
    logging.getLogger("crm").setLevel(logging.INFO)
    for name in ("crm", "uvicorn.error"):
        logging.getLogger(name).addHandler(service_h)
        logging.getLogger(name).addHandler(error_h)
    for lname in FILES:  # errors of every category also land in service/error.log
        logging.getLogger(lname).addHandler(error_h)
    logging.getLogger("crm").info("service.start log_dir=%s pid=%s", d, os.getpid())


def _q(v) -> str:
    s = str(v)
    if s == "" or any(c in s for c in ' "=\t\n\r'):
        s = '"' + s.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n").replace("\r", "") + '"'
    return s


def text_field(text: str | None):
    mode = (os.getenv("LOG_MESSAGE_TEXT") or "short").lower()
    if text is None or mode == "off":
        return None
    return text if mode == "full" else (text[:200] + ("…" if len(text) > 200 else ""))


def _line(event: str, fields: dict) -> str:
    parts = [f"event={event}"]
    for k, v in fields.items():
        if v is None or v == "":
            continue
        if isinstance(v, datetime):
            v = v.replace(tzinfo=timezone.utc).astimezone(TZ).isoformat(timespec="seconds")
        elif isinstance(v, bool):
            v = int(v)
        parts.append(f"{k}={_q(v)}")
    return " ".join(parts)


def conv_fields(conv=None, sess=None, user=None) -> dict:
    f = {}
    if sess is not None:
        f["session"] = sess.code
    if conv is not None:
        f.update(conv=conv.id, channel=conv.channel, customer=conv.name, ext=conv.external_user_id)
    if user is not None:
        f.update(agent=user.email, agent_id=user.id)
    return f


def event(name: str, *, conv=None, sess=None, user=None, level: int = logging.INFO, **kv):
    """Write one conversation event. Never raises."""
    try:
        if sess is None and conv is not None and conv.session_id:
            from sqlalchemy.orm import object_session
            from .db import ConversationSession
            db = object_session(conv)
            sess = db.get(ConversationSession, conv.session_id) if db is not None else None
        chat_log.log(level, _line(name, {**conv_fields(conv, sess, user), **kv}))
    except Exception:  # logging must never break the request
        logging.getLogger("crm").exception("chatlog failed")


def agent_event(name: str, user, level: int = logging.INFO, **kv):
    try:
        agent_log.log(level, _line(name, {"agent": user.email, "agent_id": user.id, "name": user.name, **kv}))
    except Exception:
        logging.getLogger("crm").exception("agentlog failed")


def conn_event(name: str, level: int = logging.INFO, **kv):
    """Outbound connection (channel API, SMTP, IMAP, AI) → connection/channel-api.log."""
    try:
        api_log.log(level, _line(name, kv))
    except Exception:
        logging.getLogger("crm").exception("conn log failed")


def webhook_event(name: str, level: int = logging.INFO, **kv):
    """Inbound connection (platform webhooks) → connection/webhook.log."""
    try:
        webhook_log.log(level, _line(name, kv))
    except Exception:
        logging.getLogger("crm").exception("webhook log failed")


def access_event(level: int = logging.INFO, **kv):
    try:
        access_log.log(level, _line("http", kv))
    except Exception:
        pass


class _LoggedClient(httpx.Client):
    """httpx client that writes one line per request to connection/channel-api.log (never the token/query)."""

    def __init__(self, channel: str, **kw):
        super().__init__(**kw)
        self._channel = channel

    def send(self, request, **kw):
        t0 = time.monotonic()
        base = dict(channel=self._channel or "-", method=request.method, host=request.url.host, path=request.url.path[:200])
        try:
            resp = super().send(request, **kw)
        except httpx.HTTPError as e:
            conn_event("api.call", logging.ERROR, **base, status="error", ms=int((time.monotonic() - t0) * 1000),
                       error=f"{type(e).__name__}: {e}"[:300])
            raise
        try:
            size = len(request.content)
        except httpx.RequestNotRead:
            size = None
        conn_event("api.call", logging.WARNING if resp.status_code >= 400 else logging.INFO, **base,
                   status=resp.status_code, ms=int((time.monotonic() - t0) * 1000), bytes_out=size or None)
        return resp


def http_client(channel: str = "", timeout: float = 10) -> httpx.Client:
    return _LoggedClient(channel, timeout=timeout)
