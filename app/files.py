"""Lưu trữ ảnh / tệp đính kèm (văn bản và nhị phân) cho hộp thư đa kênh.

Tệp nằm trong UPLOAD_DIR (mặc định data/uploads/<năm>/<tháng>/), được phục vụ qua đường dẫn khó đoán
/files/<token>/<tên tệp> để các nền tảng (Messenger, WhatsApp...) tải về khi gửi cho khách.
Ảnh/âm thanh/video được hiển thị trực tiếp; mọi tệp khác luôn tải xuống (không bao giờ chạy như trang web).
"""
import hashlib
import logging
import mimetypes
import os
import re
import secrets
import unicodedata
from datetime import datetime

import httpx
from sqlalchemy.orm import Session

from .db import Upload

log = logging.getLogger("crm.files")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MAX_MB = int(os.getenv("UPLOAD_MAX_MB") or 25)
BLOCKED_EXT = {".exe", ".msi", ".bat", ".cmd", ".com", ".scr", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf",
               ".jar", ".sh", ".dll", ".cpl", ".hta", ".lnk", ".reg", ".pif", ".msp", ".app", ".dmg"}
TEXT_EXT = {".txt", ".csv", ".log", ".json", ".xml", ".md", ".tsv", ".ini", ".yaml", ".yml", ".conf", ".sql"}
INLINE = ("image/png", "image/jpeg", "image/gif", "image/webp", "image/bmp", "audio/", "video/")
_public_base = ""


class FileError(Exception):
    pass


def upload_dir() -> str:
    return os.getenv("UPLOAD_DIR") or os.path.join(ROOT, "data", "uploads")


def remember_base(url: str):
    """Fallback public URL (from the agent's browser) when PUBLIC_URL is not configured."""
    global _public_base
    if url and not _public_base:
        _public_base = url.rstrip("/")


def public_base() -> str:
    return (os.getenv("PUBLIC_URL") or _public_base or "").rstrip("/")


def safe_name(name: str | None) -> str:
    name = os.path.basename((name or "").replace("\\", "/")).strip() or "tep"
    name = unicodedata.normalize("NFC", name)
    name = re.sub(r'[\x00-\x1f<>:"/\\|?*]+', "_", name)
    return name[:150]


def kind_of(name: str, mime: str) -> str:
    ext = os.path.splitext(name)[1].lower()
    if mime.startswith("image/") and mime != "image/svg+xml":
        return "image"
    if mime.startswith("video/"):
        return "video"
    if mime.startswith("audio/"):
        return "audio"
    if ext in TEXT_EXT or mime.startswith("text/"):
        return "text"
    return "file"


def guess_mime(name: str, given: str | None = None) -> str:
    g = (given or "").split(";")[0].strip().lower()
    if g and g not in ("application/octet-stream", "binary/octet-stream"):
        return g
    return mimetypes.guess_type(name)[0] or "application/octet-stream"


def save(db: Session, data: bytes, name: str | None, mime: str | None = None, *, source: str = "agent",
         user_id: int | None = None, conversation_id: int | None = None) -> Upload:
    name = safe_name(name)
    ext = os.path.splitext(name)[1].lower()
    if ext in BLOCKED_EXT:
        raise FileError(f"Không cho phép gửi tệp chạy được ({ext})")
    if not data:
        raise FileError("Tệp rỗng")
    if len(data) > MAX_MB * 1024 * 1024:
        raise FileError(f"Tệp vượt quá {MAX_MB} MB")
    mime = guess_mime(name, mime)
    token = secrets.token_hex(16)
    rel = os.path.join(datetime.utcnow().strftime("%Y/%m"), f"{token}{ext}")
    full = os.path.join(upload_dir(), rel)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "wb") as f:
        f.write(data)
    up = Upload(token=token, name=name, mime=mime, kind=kind_of(name, mime), size=len(data), path=rel,
                sha256=hashlib.sha256(data).hexdigest(), source=source, uploaded_by=user_id,
                conversation_id=conversation_id)
    db.add(up)
    db.flush()
    return up


def full_path(up: Upload) -> str:
    p = os.path.realpath(os.path.join(upload_dir(), up.path))
    if not p.startswith(os.path.realpath(upload_dir()) + os.sep):
        raise FileError("Đường dẫn tệp không hợp lệ")
    return p


def read(up: Upload) -> bytes:
    with open(full_path(up), "rb") as f:
        return f.read()


def rel_url(up: Upload) -> str:
    from urllib.parse import quote
    return f"/files/{up.token}/{quote(up.name)}"


def url(up: Upload) -> str:
    """Absolute URL the platforms download from (needs PUBLIC_URL or a known base)."""
    base = public_base()
    if not base:
        raise FileError("Chưa cấu hình PUBLIC_URL (https://ten-mien) nên nền tảng không tải được tệp")
    return base + rel_url(up)


def att(up: Upload) -> dict:
    """The JSON stored in Message.attachments."""
    return {"type": up.kind if up.kind in ("image", "video", "audio") else "file", "kind": up.kind,
            "url": rel_url(up), "name": up.name, "size": up.size, "mime": up.mime, "upload_id": up.id}


def is_inline(mime: str) -> bool:
    return mime.startswith(INLINE)


def fetch_remote(db: Session, url_: str, name: str | None = None, headers: dict | None = None, *,
                 conversation_id: int | None = None, kind_hint: str | None = None) -> Upload | None:
    """Download a customer's attachment from the platform so it does not expire (best effort)."""
    try:
        with httpx.Client(timeout=15, follow_redirects=True) as c:
            with c.stream("GET", url_, headers=headers or {}) as r:
                if r.status_code >= 400:
                    raise FileError(f"HTTP {r.status_code}")
                total = int(r.headers.get("content-length") or 0)
                if total > MAX_MB * 1024 * 1024:
                    raise FileError("quá lớn")
                buf = bytearray()
                for chunk in r.iter_bytes():
                    buf += chunk
                    if len(buf) > MAX_MB * 1024 * 1024:
                        raise FileError("quá lớn")
                mime = r.headers.get("content-type")
                cd = r.headers.get("content-disposition") or ""
        m = re.search(r'filename\*?=(?:UTF-8\'\')?"?([^";]+)', cd)
        if not name:
            name = m.group(1) if m else os.path.basename(url_.split("?")[0]) or kind_hint or "tep"
        if "." not in name:
            ext = mimetypes.guess_extension((mime or "").split(";")[0].strip()) or ""
            name += ext
        return save(db, bytes(buf), name, mime, source="customer", conversation_id=conversation_id)
    except Exception as e:  # keep the platform URL if we cannot fetch the file
        log.warning("không tải được tệp đính kèm của khách: %s", e)
        return None
