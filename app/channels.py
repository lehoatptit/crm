"""Zalo Official Account + Facebook Messenger integration.

Incoming messages arrive by webhook, are stored as Conversation/Message rows and
(optionally) create a Lead. Outgoing replies are sent through each platform's API.
Credentials are stored in the `settings` table and edited from the admin UI.
"""
import base64
import email
import email.utils
import hashlib
import hmac
import imaplib
import json
import re
import smtplib
from email.header import decode_header, make_header
from email.message import EmailMessage
import logging
import time
from datetime import datetime

import httpx
from sqlalchemy import func, select
from sqlalchemy.orm import Session

from .db import Activity, Conversation, Customer, Lead, Message, Setting, User

log = logging.getLogger("crm.channels")

import os

# Overridable for testing against a mock server.
FB_GRAPH = os.getenv("FB_GRAPH_URL", "https://graph.facebook.com/v21.0")
ZALO_API = os.getenv("ZALO_API_URL", "https://openapi.zalo.me")
ZALO_OAUTH = os.getenv("ZALO_OAUTH_URL", "https://oauth.zaloapp.com/v4/oa/access_token")

TWILIO_API = os.getenv("TWILIO_API_URL", "https://api.twilio.com/2010-04-01")

SECRET_KEYS = {"zalo_app_secret", "zalo_oa_secret_key", "zalo_access_token", "zalo_refresh_token",
               "fb_page_token", "fb_app_secret", "wa_token", "wa_app_secret", "smtp_pass", "imap_pass",
               "sms_twilio_token", "sms_http_token", "app_chat_key", "ai_api_key"}
PUBLIC_KEYS = {"zalo_app_id", "fb_verify_token", "auto_create_lead",
               "wa_phone_id", "wa_verify_token",
               "email_address", "email_from_name", "email_signature", "smtp_host", "smtp_port", "smtp_user",
               "smtp_security", "imap_host", "imap_port", "imap_user", "email_enabled",
               "sms_provider", "sms_twilio_sid", "sms_from", "sms_http_url", "sms_inbound_key",
               "livechat_enabled", "livechat_key", "livechat_title", "livechat_color", "livechat_welcome",
               "livechat_ask_info", "app_chat_enabled", "ai_model", "ai_enabled"}
CHANNEL_LABEL = {"zalo": "Zalo", "messenger": "Messenger", "whatsapp": "WhatsApp", "email": "Email",
                 "sms": "SMS", "web": "Chat website", "app": "Chat ứng dụng"}


class ChannelError(Exception):
    pass


# ---------------------------------------------------------------- settings
def get_settings(db: Session) -> dict:
    return {s.key: s.value for s in db.scalars(select(Setting))}


def set_setting(db: Session, key: str, value: str | None):
    row = db.get(Setting, key)
    if row:
        row.value = value
    else:
        db.add(Setting(key=key, value=value))


def mask(v: str | None) -> str:
    if not v:
        return ""
    return "••••••" + v[-4:] if len(v) > 8 else "••••"


def public_view(cfg: dict) -> dict:
    out = {k: cfg.get(k) or "" for k in PUBLIC_KEYS}
    out.update({k: mask(cfg.get(k)) for k in SECRET_KEYS})
    out["auto_create_lead"] = cfg.get("auto_create_lead", "1")
    out["zalo_token_expires"] = cfg.get("zalo_token_expires") or ""
    out["zalo_ready"] = bool(cfg.get("zalo_access_token") and cfg.get("zalo_oa_secret_key") and cfg.get("zalo_app_id"))
    out["messenger_ready"] = bool(cfg.get("fb_page_token") and cfg.get("fb_app_secret") and cfg.get("fb_verify_token"))
    out["whatsapp_ready"] = bool(cfg.get("wa_phone_id") and cfg.get("wa_token") and cfg.get("wa_verify_token")
                                 and (cfg.get("wa_app_secret") or cfg.get("fb_app_secret")))
    out["email_ready"] = bool(cfg.get("email_enabled") == "1" and cfg.get("smtp_host") and cfg.get("email_address"))
    out["sms_ready"] = bool((cfg.get("sms_provider") == "twilio" and cfg.get("sms_twilio_sid") and cfg.get("sms_twilio_token"))
                            or (cfg.get("sms_provider") == "http" and cfg.get("sms_http_url")))
    out["web_ready"] = cfg.get("livechat_enabled") == "1" and bool(cfg.get("livechat_key"))
    out["app_ready"] = cfg.get("app_chat_enabled") == "1" and bool(cfg.get("app_chat_key"))
    from . import ai
    ai.reload()
    out["ai_ready"] = ai.enabled()
    out["ai_source"] = ai.source()
    out["ai_model"] = cfg.get("ai_model") or ai.DEFAULT_MODEL
    out["ai_enabled"] = cfg.get("ai_enabled") or "1"
    out["ai_models"] = ai.MODELS
    return out


# ---------------------------------------------------------------- signatures
def verify_messenger(raw: bytes, header: str, app_secret: str) -> bool:
    if not header.startswith("sha256="):
        return False
    expected = hmac.new(app_secret.encode(), raw, hashlib.sha256).hexdigest()
    return hmac.compare_digest(header[7:], expected)


def verify_zalo(raw: bytes, header: str, app_id: str, oa_secret: str) -> bool:
    """X-ZEvent-Signature: mac=sha256(appId + rawBody + timestamp + OASecretKey)."""
    try:
        ts = str(json.loads(raw).get("timestamp", ""))
    except ValueError:
        return False
    mac = header[4:] if header.startswith("mac=") else header
    expected = hashlib.sha256((app_id + raw.decode() + ts + oa_secret).encode()).hexdigest()
    return hmac.compare_digest(mac, expected)


# ---------------------------------------------------------------- platform clients
def _http(channel: str = "", timeout: float = 10) -> httpx.Client:
    from .chatlog import http_client  # every outbound call is written to connection/channel-api.log
    return http_client(channel, timeout)


def zalo_refresh(db: Session) -> str:
    cfg = get_settings(db)
    if not (cfg.get("zalo_refresh_token") and cfg.get("zalo_app_id") and cfg.get("zalo_app_secret")):
        raise ChannelError("Thiếu App ID / App Secret / Refresh token của Zalo")
    with _http("zalo") as c:
        r = c.post(ZALO_OAUTH, headers={"secret_key": cfg["zalo_app_secret"]},
                   data={"refresh_token": cfg["zalo_refresh_token"], "app_id": cfg["zalo_app_id"],
                         "grant_type": "refresh_token"})
    data = r.json() if r.content else {}
    if "access_token" not in data:
        raise ChannelError(f"Làm mới token Zalo thất bại: {data.get('error_description') or data.get('message') or r.status_code}")
    set_setting(db, "zalo_access_token", data["access_token"])
    if data.get("refresh_token"):
        set_setting(db, "zalo_refresh_token", data["refresh_token"])  # refresh token is single-use
    expires = int(time.time()) + int(data.get("expires_in", 90000)) - 600
    set_setting(db, "zalo_token_expires", str(expires))
    db.commit()
    return data["access_token"]


def zalo_token(db: Session) -> str:
    cfg = get_settings(db)
    exp = int(cfg.get("zalo_token_expires") or 0)
    if cfg.get("zalo_refresh_token") and exp and time.time() > exp:
        return zalo_refresh(db)
    if not cfg.get("zalo_access_token"):
        raise ChannelError("Chưa cấu hình Access token Zalo OA")
    return cfg["zalo_access_token"]


def _zalo_call(db: Session, method: str, path: str, **kw) -> dict:
    for attempt in range(2):
        token = zalo_token(db)
        with _http("zalo", 30 if "files" in kw else 10) as c:
            r = c.request(method, ZALO_API + path, headers={"access_token": token}, **kw)
        data = r.json() if r.content else {}
        err = data.get("error", 0)
        if err in (-216, -124) and attempt == 0 and get_settings(db).get("zalo_refresh_token"):
            zalo_refresh(db)  # token expired/invalid → refresh once and retry
            continue
        if err != 0:
            raise ChannelError(f"Zalo lỗi {err}: {data.get('message')}")
        return data
    raise ChannelError("Zalo: không gọi được API")


def zalo_send(db: Session, user_id: str, text: str, files: list | None = None) -> str | None:
    from . import files as F
    mid = None
    links = []
    for up in files or []:
        ext = up.name.lower().rsplit(".", 1)[-1]
        if up.kind == "image" and up.size <= 1024 * 1024 and ext in ("jpg", "jpeg", "png", "gif"):
            path = "/v2.0/oa/upload/gif" if ext == "gif" else "/v2.0/oa/upload/image"
            d = _zalo_call(db, "POST", path, files={"file": (up.name, F.read(up), up.mime)})
            el = {"media_type": "gif" if ext == "gif" else "image", "attachment_id": (d.get("data") or {}).get("attachment_id")}
            msg = {"attachment": {"type": "template", "payload": {"template_type": "media", "elements": [el]}}}
        elif ext in ("pdf", "doc", "docx") and up.size <= 5 * 1024 * 1024:
            d = _zalo_call(db, "POST", "/v2.0/oa/upload/file", files={"file": (up.name, F.read(up), up.mime)})
            msg = {"attachment": {"type": "file", "payload": {"token": (d.get("data") or {}).get("token")}}}
        else:  # Zalo OA only accepts jpg/png/gif ≤1MB and pdf/doc/docx ≤5MB: send a download link instead
            links.append(f"{up.name}: {F.url(up)}")
            continue
        data = _zalo_call(db, "POST", "/v3.0/oa/message/cs", json={"recipient": {"user_id": user_id}, "message": msg})
        mid = (data.get("data") or {}).get("message_id") or mid
    body = "\n".join(x for x in [text or "", *links] if x)
    if body:
        data = _zalo_call(db, "POST", "/v3.0/oa/message/cs",
                          json={"recipient": {"user_id": user_id}, "message": {"text": body}})
        mid = (data.get("data") or {}).get("message_id") or mid
    return mid


def zalo_profile(db: Session, user_id: str) -> dict:
    data = _zalo_call(db, "GET", "/v3.0/oa/user/detail", params={"data": json.dumps({"user_id": user_id})})
    d = data.get("data") or {}
    return {"name": d.get("display_name"), "avatar": d.get("avatar")}


def zalo_test(db: Session) -> str:
    data = _zalo_call(db, "GET", "/v2.0/oa/getoa")
    return (data.get("data") or {}).get("name") or "OK"


def _fb_token(db: Session) -> str:
    t = get_settings(db).get("fb_page_token")
    if not t:
        raise ChannelError("Chưa cấu hình Page access token Messenger")
    return t


def _fb_check(r: httpx.Response) -> dict:
    data = r.json() if r.content else {}
    if r.status_code >= 400 or "error" in data:
        e = data.get("error") or {}
        msg = e.get("message") or r.status_code
        if e.get("code") == 10 or e.get("error_subcode") == 2018278:
            msg = "Đã quá 24 giờ kể từ tin nhắn cuối của khách, Messenger không cho phép gửi"
        raise ChannelError(f"Messenger: {msg}")
    return data


def messenger_send(db: Session, psid: str, text: str, files: list | None = None) -> str | None:
    from . import files as F
    msgs = [{"text": text}] if text else []
    for up in files or []:
        typ = up.kind if up.kind in ("image", "video", "audio") else "file"
        msgs.append({"attachment": {"type": typ, "payload": {"url": F.url(up), "is_reusable": False}}})
    mid = None
    with _http("messenger", 30) as c:
        for m in msgs:
            r = c.post(f"{FB_GRAPH}/me/messages", params={"access_token": _fb_token(db)},
                       json={"recipient": {"id": psid}, "messaging_type": "RESPONSE", "message": m})
            mid = _fb_check(r).get("message_id") or mid
    return mid


def messenger_profile(db: Session, psid: str) -> dict:
    with _http("messenger") as c:
        r = c.get(f"{FB_GRAPH}/{psid}", params={"fields": "first_name,last_name,profile_pic",
                                                "access_token": _fb_token(db)})
    d = _fb_check(r)
    name = " ".join(x for x in (d.get("last_name"), d.get("first_name")) if x)
    return {"name": name or None, "avatar": d.get("profile_pic")}


def messenger_test(db: Session) -> str:
    with _http("messenger") as c:
        r = c.get(f"{FB_GRAPH}/me", params={"fields": "name", "access_token": _fb_token(db)})
    data = r.json() if r.content else {}
    err = data.get("error") or {}
    if err.get("code") == 190:
        raise ChannelError("Page Access Token không hợp lệ hoặc đã hết hạn — hãy tạo token mới")
    if err.get("code") in (10, 100, 200) and "permission" in str(err.get("message", "")).lower():
        # Token is valid; it just can't read the Page name (needs pages_read_engagement).
        # Sending/receiving messages only needs pages_messaging.
        return "token hợp lệ (thiếu quyền pages_read_engagement để đọc tên Trang — không ảnh hưởng nhắn tin)"
    return _fb_check(r).get("name") or "OK"


# ---------------------------------------------------------------- WhatsApp Business (Cloud API)
def _wa(db: Session) -> tuple[str, str]:
    cfg = get_settings(db)
    if not (cfg.get("wa_phone_id") and cfg.get("wa_token")):
        raise ChannelError("Chưa cấu hình WhatsApp (Phone number ID / Access token)")
    return cfg["wa_phone_id"], cfg["wa_token"]


def _wa_check(r: httpx.Response) -> dict:
    data = r.json() if r.content else {}
    if r.status_code >= 400 or "error" in data:
        e = data.get("error") or {}
        msg = e.get("message") or r.status_code
        if e.get("code") == 131047:
            msg = "Đã quá 24 giờ kể từ tin nhắn cuối của khách, WhatsApp chỉ cho gửi tin mẫu (template)"
        raise ChannelError(f"WhatsApp: {msg}")
    return data


def whatsapp_send(db: Session, wa_id: str, text: str, files: list | None = None) -> str | None:
    from . import files as F
    pid, tok = _wa(db)
    bodies, caption = [], text
    for up in files or []:
        typ = up.kind if up.kind in ("image", "video", "audio") else "document"
        media = {"link": F.url(up)}
        if typ == "document":
            media["filename"] = up.name
        if caption and typ != "audio":
            media["caption"], caption = caption[:1024], None  # the text rides on the first file
        bodies.append({"type": typ, typ: media})
    if caption:
        bodies.insert(0, {"type": "text", "text": {"preview_url": False, "body": caption}})
    mid = None
    with _http("whatsapp", 30) as c:
        for b in bodies:
            r = c.post(f"{FB_GRAPH}/{pid}/messages", headers={"Authorization": f"Bearer {tok}"},
                       json={"messaging_product": "whatsapp", "recipient_type": "individual", "to": wa_id, **b})
            mid = (_wa_check(r).get("messages") or [{}])[0].get("id") or mid
    return mid


def whatsapp_test(db: Session) -> str:
    pid, tok = _wa(db)
    with _http("whatsapp") as c:
        r = c.get(f"{FB_GRAPH}/{pid}", headers={"Authorization": f"Bearer {tok}"},
                  params={"fields": "display_phone_number,verified_name"})
    d = _wa_check(r)
    return f"{d.get('verified_name') or ''} {d.get('display_phone_number') or ''}".strip() or "OK"


def handle_whatsapp(db: Session, body: dict):
    for entry in body.get("entry", []) or []:
        for ch in entry.get("changes", []) or []:
            v = ch.get("value") or {}
            names = {x.get("wa_id"): (x.get("profile") or {}).get("name") for x in v.get("contacts", []) or []}
            for m in v.get("messages", []) or []:
                typ = m.get("type")
                text = (m.get("text") or {}).get("body") if typ == "text" else None
                atts = []
                if typ in ("image", "video", "audio", "document", "sticker"):
                    media = m.get(typ) or {}
                    text = media.get("caption")
                    atts.append({"type": "file" if typ == "document" else typ, "url": None,
                                 "name": media.get("filename"), "_media_id": media.get("id"),
                                 "mime": media.get("mime_type")})
                elif typ == "location":
                    loc = m.get("location") or {}
                    text = f"[Vị trí] https://maps.google.com/?q={loc.get('latitude')},{loc.get('longitude')}"
                elif typ in ("button", "interactive"):
                    text = (m.get("button") or {}).get("text") or json.dumps(m.get("interactive"), ensure_ascii=False)
                frm = m.get("from")
                ts = int(m.get("timestamp") or 0) * 1000 or None
                ingest(db, "whatsapp", frm, text, atts, m.get("id"), ts, name=names.get(frm), contact=phone_local(frm))


# ---------------------------------------------------------------- Email (SMTP + IMAP)
def _email_cfg(db: Session) -> dict:
    cfg = get_settings(db)
    if not (cfg.get("smtp_host") and cfg.get("email_address")):
        raise ChannelError("Chưa cấu hình máy chủ gửi email (SMTP)")
    return cfg


def smtp_send(db: Session, to: str, subject: str, text: str, in_reply_to: str | None = None,
              files: list | None = None) -> str:
    cfg = _email_cfg(db)
    msg = EmailMessage()
    msg["From"] = email.utils.formataddr((cfg.get("email_from_name") or "", cfg["email_address"]))
    msg["To"] = to
    msg["Subject"] = subject
    msg["Date"] = email.utils.formatdate(localtime=True)
    mid = email.utils.make_msgid(domain=cfg["email_address"].split("@")[-1])
    msg["Message-ID"] = mid
    if in_reply_to:
        msg["In-Reply-To"] = in_reply_to
        msg["References"] = in_reply_to
    body = text + (("\n\n--\n" + cfg["email_signature"]) if cfg.get("email_signature") else "")
    msg.set_content(body)
    from . import files as F
    for up in files or []:
        maintype, _, subtype = (up.mime or "application/octet-stream").partition("/")
        msg.add_attachment(F.read(up), maintype=maintype, subtype=subtype or "octet-stream", filename=up.name)
    port = int(cfg.get("smtp_port") or 587)
    from .chatlog import conn_event
    t0 = time.monotonic()
    sec = cfg.get("smtp_security") or ("ssl" if port == 465 else "starttls")
    try:
        server = smtplib.SMTP_SSL(cfg["smtp_host"], port, timeout=20) if sec == "ssl" else smtplib.SMTP(cfg["smtp_host"], port, timeout=20)
        with server:
            if sec == "starttls":
                server.starttls()
            if cfg.get("smtp_user"):
                server.login(cfg["smtp_user"], cfg.get("smtp_pass") or "")
            server.send_message(msg)
    except (smtplib.SMTPException, OSError) as e:
        conn_event("api.call", channel="email", proto="smtp", host=cfg["smtp_host"], port=port, status="error",
                   ms=int((time.monotonic() - t0) * 1000), error=str(e)[:300], level=40)
        raise ChannelError(f"Email: gửi thất bại — {e}")
    conn_event("api.call", channel="email", proto="smtp", host=cfg["smtp_host"], port=port, status="ok",
               ms=int((time.monotonic() - t0) * 1000), files=len(files or []) or None)
    return mid


def email_send(db: Session, conv: Conversation, text: str, files: list | None = None) -> str:
    last_in = db.scalar(select(Message.external_id).where(Message.conversation_id == conv.id, Message.direction == "in",
                                                          Message.external_id.is_not(None)).order_by(Message.id.desc()))
    subj = conv.subject or "Phản hồi từ chúng tôi"
    if not subj.lower().startswith("re:"):
        subj = "Re: " + subj
    return smtp_send(db, conv.external_user_id, subj, text or "(Tệp đính kèm)", last_in, files)


def _imap(db: Session):
    cfg = get_settings(db)
    if not cfg.get("imap_host"):
        raise ChannelError("Chưa cấu hình máy chủ nhận email (IMAP)")
    port = int(cfg.get("imap_port") or 993)
    m = imaplib.IMAP4_SSL(cfg["imap_host"], port, timeout=20) if port == 993 else imaplib.IMAP4(cfg["imap_host"], port, timeout=20)
    m.login(cfg.get("imap_user") or cfg.get("email_address"), cfg.get("imap_pass") or "")
    return m


def _dec(v) -> str:
    try:
        return str(make_header(decode_header(v or "")))
    except Exception:
        return v or ""


def _body(msg) -> tuple[str, list]:
    text, html, atts = None, None, []
    for part in msg.walk() if msg.is_multipart() else [msg]:
        if part.is_multipart():
            continue
        disp = (part.get("Content-Disposition") or "").lower()
        if "attachment" in disp or part.get_filename():
            atts.append({"type": "file", "url": None, "name": _dec(part.get_filename()),
                         "_data": part.get_payload(decode=True) or b"", "mime": part.get_content_type()})
            continue
        payload = part.get_payload(decode=True) or b""
        content = payload.decode(part.get_content_charset() or "utf-8", "replace")
        if part.get_content_type() == "text/plain" and text is None:
            text = content
        elif part.get_content_type() == "text/html" and html is None:
            html = content
    if text is None and html:
        text = re.sub(r"<(script|style)[^>]*>.*?</\1>", "", html, flags=re.S | re.I)
        text = re.sub(r"<br\s*/?>|</p>|</div>", "\n", text, flags=re.I)
        text = re.sub(r"<[^>]+>", "", text)
        text = re.sub(r"&nbsp;", " ", text)
    return strip_quoted(text or ""), atts


def strip_quoted(text: str) -> str:
    """Drop the quoted previous message from a reply."""
    out = []
    for line in text.replace("\r\n", "\n").split("\n"):
        if re.match(r"^\s*(On .+wrote:|Vào .+đã viết:|-----\s*Original Message|From: .+@)", line):
            break
        if line.startswith(">"):
            continue
        out.append(line)
    return "\n".join(out).strip()[:20000]


def email_fetch(db: Session, limit: int = 50) -> int:
    """Pull unseen messages from the inbox (marks them as read)."""
    cfg = get_settings(db)
    if cfg.get("email_enabled") != "1" or not cfg.get("imap_host"):
        return 0
    own = (cfg.get("email_address") or "").lower()
    n = 0
    m = _imap(db)
    try:
        m.select("INBOX")
        _, data = m.search(None, "UNSEEN")
        for num in (data[0].split() if data and data[0] else [])[:limit]:
            _, parts = m.fetch(num, "(RFC822)")
            raw = next((p[1] for p in parts if isinstance(p, tuple)), None)
            if not raw:
                continue
            msg = email.message_from_bytes(raw)
            name, addr = email.utils.parseaddr(_dec(msg.get("From")))
            addr = addr.lower()
            if not addr or addr == own:
                continue
            text, atts = _body(msg)
            when = None
            try:
                when = int(email.utils.parsedate_to_datetime(msg.get("Date")).timestamp() * 1000)
            except Exception:
                pass
            if ingest(db, "email", addr, text, atts, (msg.get("Message-ID") or "").strip() or None, when,
                      name=name or addr, contact=addr, subject=_dec(msg.get("Subject"))[:300]):
                n += 1
    finally:
        try:
            m.logout()
        except Exception:
            pass
    return n


def email_test(db: Session) -> str:
    cfg = _email_cfg(db)
    port = int(cfg.get("smtp_port") or 587)
    sec = cfg.get("smtp_security") or ("ssl" if port == 465 else "starttls")
    try:
        server = smtplib.SMTP_SSL(cfg["smtp_host"], port, timeout=15) if sec == "ssl" else smtplib.SMTP(cfg["smtp_host"], port, timeout=15)
        with server:
            if sec == "starttls":
                server.starttls()
            if cfg.get("smtp_user"):
                server.login(cfg["smtp_user"], cfg.get("smtp_pass") or "")
    except (smtplib.SMTPException, OSError) as e:
        raise ChannelError(f"SMTP: {e}")
    res = "SMTP OK"
    if cfg.get("imap_host"):
        try:
            _imap(db).logout()
            res += ", IMAP OK"
        except (imaplib.IMAP4.error, OSError, ChannelError) as e:
            raise ChannelError(f"SMTP OK nhưng IMAP lỗi: {e}")
    return f"{cfg['email_address']} ({res})"


# ---------------------------------------------------------------- SMS (Twilio or any HTTP gateway)
def phone_local(p: str | None) -> str | None:
    """84912345678 / +84 912 345 678 -> 0912345678 (Vietnam); other numbers keep their digits."""
    if not p:
        return None
    d = re.sub(r"\D", "", p)
    if d.startswith("84") and len(d) in (11, 12):
        return "0" + d[2:]
    return d or None


def phone_e164(p: str) -> str:
    d = re.sub(r"\D", "", p)
    if d.startswith("0"):
        d = "84" + d[1:]
    return "+" + d


def sms_send(db: Session, phone: str, text: str, files: list | None = None) -> str | None:
    if files:  # SMS cannot carry files: send download links
        from . import files as F
        text = "\n".join(x for x in [text or "", *(f"{up.name}: {F.url(up)}" for up in files)] if x)
    cfg = get_settings(db)
    prov = cfg.get("sms_provider")
    with _http("sms") as c:
        if prov == "twilio":
            sid, tok = cfg.get("sms_twilio_sid"), cfg.get("sms_twilio_token")
            if not (sid and tok and cfg.get("sms_from")):
                raise ChannelError("Chưa cấu hình Twilio (Account SID / Auth token / Số gửi)")
            r = c.post(f"{TWILIO_API}/Accounts/{sid}/Messages.json", auth=(sid, tok),
                       data={"To": phone_e164(phone), "From": cfg["sms_from"], "Body": text})
            d = r.json() if r.content else {}
            if r.status_code >= 400:
                raise ChannelError(f"SMS Twilio: {d.get('message') or r.status_code}")
            return d.get("sid")
        if prov == "http":
            if not cfg.get("sms_http_url"):
                raise ChannelError("Chưa cấu hình địa chỉ API của nhà cung cấp SMS")
            h = {"Authorization": f"Bearer {cfg['sms_http_token']}"} if cfg.get("sms_http_token") else {}
            r = c.post(cfg["sms_http_url"], headers=h, json={"to": phone, "text": text, "from": cfg.get("sms_from")})
            if r.status_code >= 400:
                raise ChannelError(f"SMS: nhà cung cấp trả lỗi HTTP {r.status_code}: {r.text[:200]}")
            try:
                return str((r.json() or {}).get("id") or "") or None
            except ValueError:
                return None
    raise ChannelError("Chưa chọn nhà cung cấp SMS")


def sms_test(db: Session) -> str:
    cfg = get_settings(db)
    if cfg.get("sms_provider") == "twilio":
        sid, tok = cfg.get("sms_twilio_sid"), cfg.get("sms_twilio_token")
        if not (sid and tok):
            raise ChannelError("Thiếu Account SID / Auth token")
        with _http("sms") as c:
            r = c.get(f"{TWILIO_API}/Accounts/{sid}.json", auth=(sid, tok))
        if r.status_code >= 400:
            raise ChannelError(f"Twilio: {(r.json() if r.content else {}).get('message') or r.status_code}")
        return (r.json() or {}).get("friendly_name") or "Twilio OK"
    if cfg.get("sms_provider") == "http":
        if not cfg.get("sms_http_url"):
            raise ChannelError("Thiếu địa chỉ API gửi SMS")
        return "Đã lưu cấu hình (gửi thử một tin để kiểm tra)"
    raise ChannelError("Chưa chọn nhà cung cấp SMS")


def verify_twilio(url: str, params: dict, signature: str, token: str) -> bool:
    s = url + "".join(k + str(params[k]) for k in sorted(params))
    expected = base64.b64encode(hmac.new(token.encode(), s.encode(), hashlib.sha1).digest()).decode()
    return hmac.compare_digest(expected, signature or "")


# ---------------------------------------------------------------- web / app chat (messages are pulled by the client)
def noop_send(db: Session, ext_id: str, text: str, files: list | None = None) -> None:
    return None


def send(db: Session, conv: Conversation, text: str, files: list | None = None) -> str | None:
    """Send text and/or files (Upload rows) to the customer on the conversation's channel."""
    if conv.channel == "email":
        return email_send(db, conv, text, files)
    return SENDERS[conv.channel](db, conv.external_user_id, text, files)


SENDERS = {"zalo": zalo_send, "messenger": messenger_send, "whatsapp": whatsapp_send, "sms": sms_send,
           "web": noop_send, "app": noop_send}
PROFILES = {"zalo": zalo_profile, "messenger": messenger_profile}
def ai_test(db: Session) -> str:
    from . import ai
    ai.reload()
    return ai.test()


TESTERS = {"ai": ai_test, "zalo": zalo_test, "messenger": messenger_test, "whatsapp": whatsapp_test, "email": email_test,
           "sms": sms_test}


# ---------------------------------------------------------------- ingest
def pick_owner(db: Session) -> int | None:
    """Active sales user with the fewest open leads."""
    sales = list(db.scalars(select(User).where(User.active.is_(True), User.role == "sales")))
    if not sales:
        return None
    counts = dict(db.execute(select(Lead.owner_id, func.count()).where(
        Lead.status.in_(["new", "contacted"])).group_by(Lead.owner_id)).all())
    return min(sales, key=lambda u: counts.get(u.id, 0)).id


def preview(text: str | None, attachments: list) -> str:
    if text:
        return text[:300]
    if attachments:
        return {"image": "[Hình ảnh]", "file": "[Tệp]", "audio": "[Âm thanh]", "video": "[Video]",
                "sticker": "[Sticker]"}.get(attachments[0].get("type"), "[Đính kèm]")
    return ""


def _localize(db: Session, channel: str, atts: list, conv_id: int) -> list:
    """Keep a copy of every customer attachment on our server (platform links expire)."""
    from . import files as F
    out = []
    for a in atts or []:
        a = dict(a)
        data, media_id = a.pop("_data", None), a.pop("_media_id", None)
        up = None
        try:
            if a.get("upload_id"):
                out.append(a)
                continue
            if data:
                up = F.save(db, data, a.get("name"), a.get("mime"), source="customer", conversation_id=conv_id)
            elif media_id and channel == "whatsapp":
                pid, tok = _wa(db)
                with _http("whatsapp") as c:
                    info = _wa_check(c.get(f"{FB_GRAPH}/{media_id}", headers={"Authorization": f"Bearer {tok}"}))
                if info.get("url"):
                    up = F.fetch_remote(db, info["url"], a.get("name"), {"Authorization": f"Bearer {tok}"},
                                        conversation_id=conv_id, kind_hint=a.get("type"))
            elif (a.get("url") or "").startswith("http") and a.get("type") not in ("sticker", "location", "fallback", "link"):
                up = F.fetch_remote(db, a["url"], a.get("name"), conversation_id=conv_id, kind_hint=a.get("type"))
        except Exception as e:  # never lose the message because of an attachment
            log.warning("attachment %s: %s", channel, e)
        if up:
            keep = a.get("type") if a.get("type") in ("sticker", "gif") else None
            a = {**F.att(up), **({"type": keep} if keep else {}), "origin_url": a.get("url")}
        out.append(a)
    return out


def link_customer(db: Session, conv: Conversation, contact: str | None):
    """Attach the conversation to an existing customer / lead with the same phone or email."""
    if not contact or conv.customer_id:
        return
    col_c = Customer.email if "@" in contact else Customer.phone
    col_l = Lead.email if "@" in contact else Lead.phone
    cu = db.scalar(select(Customer).where(func.lower(col_c) == contact.lower()))
    if cu:
        conv.customer_id = cu.id
        conv.vip = conv.vip or bool(cu.vip)
    if not conv.lead_id:
        ld = db.scalar(select(Lead).where(func.lower(col_l) == contact.lower()).order_by(Lead.id.desc()))
        if ld:
            conv.lead_id = ld.id


def ingest(db: Session, channel: str, user_ext_id: str, text: str | None, attachments: list,
           ext_msg_id: str | None, ts_ms: int | None, direction: str = "in", *, name: str | None = None,
           contact: str | None = None, subject: str | None = None, avatar: str | None = None) -> Message | None:
    from . import chatlog, routing, sessions  # lazy: routing is independent of channel clients
    from .db import Upload

    if ext_msg_id and db.scalar(select(Message.id).where(Message.external_id == ext_msg_id)):
        return None  # duplicate delivery / echo of our own message
    conv = db.scalar(select(Conversation).where(Conversation.channel == channel,
                                                Conversation.external_user_id == user_ext_id))
    when = datetime.utcfromtimestamp(ts_ms / 1000) if ts_ms else datetime.utcnow()
    is_new = conv is None
    if is_new:
        profile = {}
        if channel in PROFILES:
            try:
                profile = PROFILES[channel](db, user_ext_id)
            except Exception as e:  # profile is best-effort
                log.warning("profile lookup failed: %s", e)
        conv = Conversation(channel=channel, external_user_id=user_ext_id, status="open", priority=1,
                            name=(profile.get("name") or name or f"Khách {CHANNEL_LABEL[channel].lower()} #{user_ext_id[-4:]}")[:200],
                            avatar=profile.get("avatar") or avatar, subject=subject, contact=contact)
        db.add(conv)
        db.flush()
    else:
        if contact and not conv.contact:
            conv.contact = contact
        if subject and not conv.subject:
            conv.subject = subject
    link_customer(db, conv, contact)
    attachments = _localize(db, channel, attachments, conv.id) if attachments else []
    for a in attachments:
        if a.get("upload_id") and (up := db.get(Upload, a["upload_id"])) and not up.conversation_id:
            up.conversation_id = conv.id
    msg = Message(conversation_id=conv.id, direction=direction, text=text,
                  attachments=json.dumps(attachments, ensure_ascii=False) if attachments else None,
                  external_id=ext_msg_id, created_at=when)
    db.add(msg)
    conv.last_text = preview(text, attachments)
    conv.last_message_at = when
    auto_reply = None
    if direction == "in" and conv.status == "closed" and not attachments:
        from . import cases
        if cases.survey_reply(db, conv, msg, text):  # "5" after a survey: record the rating, keep the case closed
            db.commit()
            return msg
    if direction == "in":
        conv.unread = (conv.unread or 0) + 1
        db.flush()
        auto_reply = routing.on_inbound(db, conv, text, when, is_new)
        sess = sessions.on_message(db, conv, "in")
        msg.session_id = sess.id
        chatlog.event("msg.in", conv=conv, sess=sess, ext_msg=ext_msg_id, new_conv=is_new, owner=conv.owner_id,
                      attachments=len(attachments) or None, len=len(text or ""), text=chatlog.text_field(text))
        if is_new and not conv.lead_id and not conv.customer_id and get_settings(db).get("auto_create_lead", "1") == "1":
            lead = Lead(name=conv.name, source=CHANNEL_LABEL[channel], need=text, owner_id=conv.owner_id,
                        phone=contact if contact and "@" not in contact else None,
                        email=contact if contact and "@" in contact else None)
            db.add(lead)
            db.flush()
            conv.lead_id = lead.id
            db.add(Activity(kind="system", related_type="lead", related_id=lead.id,
                            content=f"Tự động tạo từ tương tác {CHANNEL_LABEL[channel]}"))
    else:  # sent outside the CRM (e.g. from the Page inbox): the customer got an answer
        conv.waiting_since = conv.sla_due_at = None
        db.flush()
        sess = sessions.on_message(db, conv, "out")
        msg.session_id = sess.id
        chatlog.event("msg.out", conv=conv, sess=sess, source="external", ext_msg=ext_msg_id,
                      len=len(text or ""), text=chatlog.text_field(text))
    db.commit()
    if auto_reply:
        out = Message(conversation_id=conv.id, direction="out", text=auto_reply, session_id=conv.session_id)
        try:
            out.external_id = send(db, conv, auto_reply)
        except Exception as e:
            out.status, out.error = "failed", str(e)[:500]
        db.add(out)
        chatlog.event("msg.auto", conv=conv, kind="after_hours", status=out.status, error=out.error,
                      level=40 if out.status == "failed" else 20)
        db.commit()
    return msg


# ---------------------------------------------------------------- webhook payload parsing
def handle_messenger(db: Session, body: dict):
    for entry in body.get("entry", []):
        if entry.get("changes"):
            from . import fbposts  # lazy: fbposts imports this module
            fbposts.handle_feed(db, entry)
        for ev in entry.get("messaging", []) or []:
            m = ev.get("message")
            if not m:
                continue
            atts = [{"type": a.get("type"), "url": (a.get("payload") or {}).get("url")}
                    for a in m.get("attachments", []) or []]
            if m.get("is_echo"):
                ingest(db, "messenger", ev["recipient"]["id"], m.get("text"), atts, m.get("mid"),
                       ev.get("timestamp"), direction="out")
            else:
                ingest(db, "messenger", ev["sender"]["id"], m.get("text"), atts, m.get("mid"),
                       ev.get("timestamp"))


ZALO_IN = {"user_send_text", "user_send_image", "user_send_file", "user_send_sticker", "user_send_gif",
           "user_send_link", "user_send_audio", "user_send_video", "user_send_location"}


def handle_zalo(db: Session, body: dict):
    ev = body.get("event_name", "")
    m = body.get("message") or {}
    ts = int(body.get("timestamp") or 0) or None
    atts = []
    for a in m.get("attachments", []) or []:
        p = a.get("payload") or {}
        atts.append({"type": a.get("type"), "url": p.get("url") or p.get("thumbnail"), "name": p.get("name")})
    if ev in ZALO_IN:
        ingest(db, "zalo", body["sender"]["id"], m.get("text"), atts, m.get("msg_id"), ts)
    elif ev.startswith("oa_send_"):
        ingest(db, "zalo", body["recipient"]["id"], m.get("text"), atts, m.get("msg_id"), ts, direction="out")
    elif ev == "follow":
        uid = (body.get("follower") or {}).get("id")
        if uid:
            ingest(db, "zalo", uid, None, [], None, ts, direction="in")
            conv = db.scalar(select(Conversation).where(Conversation.channel == "zalo",
                                                        Conversation.external_user_id == uid))
            last = db.scalar(select(Message).where(Message.conversation_id == conv.id).order_by(Message.id.desc()))
            last.text = "[Đã quan tâm OA]"
            conv.last_text = last.text
            db.commit()
