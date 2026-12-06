"""Nhật ký hệ thống dạng file (mức hệ điều hành) để tra soát phiên hội thoại.

Mỗi sự kiện là MỘT dòng logfmt, đọc được bằng mắt và lọc được bằng grep / saleflow-logs:

  2026-12-07T02:15:03.120+07:00 INFO  event=msg.in session=C12-S3 conv=12 channel=messenger customer="Lê Hoạt" ...

Thư mục: LOG_DIR (mặc định /var/log/saleflow-crm nếu ghi được, nếu không thì data/logs).
  conversations.log  phiên hội thoại: mở / nhận / chuyển / tin vào / tin ra / lỗi gửi / đóng
  agents.log         nhân viên: đăng nhập, đăng xuất, đổi trạng thái (Sẵn sàng / Bận + lý do / Ngoại tuyến)
  app.log            cảnh báo & lỗi của ứng dụng (webhook, kênh, CSDL...)
LOG_MESSAGE_TEXT: short (mặc định, 200 ký tự đầu) | full | off (không ghi nội dung tin nhắn).
File được xoay vòng bởi logrotate (/etc/logrotate.d/saleflow-crm); WatchedFileHandler tự mở lại file sau khi xoay.
"""
import logging
import logging.handlers
import os
from datetime import datetime, timedelta, timezone

TZ = timezone(timedelta(hours=7))
_ready = False
chat_log = logging.getLogger("saleflow.chat")
agent_log = logging.getLogger("saleflow.agent")


def log_dir() -> str:
    d = os.getenv("LOG_DIR")
    if not d:
        d = "/var/log/saleflow-crm"
        if not (os.path.isdir(d) and os.access(d, os.W_OK)):
            d = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data", "logs")
    return d


class _Fmt(logging.Formatter):
    def format(self, record):
        ts = datetime.fromtimestamp(record.created, TZ).isoformat(timespec="milliseconds")
        msg = record.getMessage()
        if record.exc_info:
            msg += " exc=" + _q(self.formatException(record.exc_info).replace("\n", " | "))
        return f"{ts} {record.levelname:<5} pid={record.process} {msg}"


class _AppFmt(_Fmt):
    def format(self, record):
        record.msg = f"logger={record.name} msg={_q(record.getMessage())}"
        record.args = ()
        return super().format(record)


def setup():
    """Idempotent; called at startup by every worker process."""
    global _ready
    if _ready:
        return
    _ready = True
    d = log_dir()
    try:
        os.makedirs(d, exist_ok=True)
    except OSError:
        logging.getLogger("crm").warning("Không tạo được thư mục log %s — chỉ ghi ra journald", d)
        return

    def handler(name, fmt, level=logging.INFO):
        h = logging.handlers.WatchedFileHandler(os.path.join(d, name), encoding="utf-8")
        h.setFormatter(fmt)
        h.setLevel(level)
        return h

    for lg, name in ((chat_log, "conversations.log"), (agent_log, "agents.log")):
        lg.setLevel(logging.INFO)
        lg.propagate = False
        lg.addHandler(handler(name, _Fmt()))
    app_h = handler("app.log", _AppFmt(), logging.WARNING)
    for name in ("crm", "uvicorn.error"):
        logging.getLogger(name).addHandler(app_h)
    logging.getLogger("crm").info("log dir: %s", d)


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
