"""Zalo Official Account + Facebook Messenger integration.

Incoming messages arrive by webhook, are stored as Conversation/Message rows and
(optionally) create a Lead. Outgoing replies are sent through each platform's API.
Credentials are stored in the `settings` table and edited from the admin UI.
"""
import hashlib
import hmac
import json
import logging
import time
from datetime import datetime

import httpx
from sqlalchemy import func, select
from sqlalchemy.orm import Session

from .db import Activity, Conversation, Lead, Message, Setting, User

log = logging.getLogger("crm.channels")

import os

# Overridable for testing against a mock server.
FB_GRAPH = os.getenv("FB_GRAPH_URL", "https://graph.facebook.com/v21.0")
ZALO_API = os.getenv("ZALO_API_URL", "https://openapi.zalo.me")
ZALO_OAUTH = os.getenv("ZALO_OAUTH_URL", "https://oauth.zaloapp.com/v4/oa/access_token")

SECRET_KEYS = {"zalo_app_secret", "zalo_oa_secret_key", "zalo_access_token", "zalo_refresh_token",
               "fb_page_token", "fb_app_secret"}
PUBLIC_KEYS = {"zalo_app_id", "fb_verify_token", "auto_create_lead"}
CHANNEL_LABEL = {"zalo": "Zalo", "messenger": "Messenger"}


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
def _http() -> httpx.Client:
    return httpx.Client(timeout=10)


def zalo_refresh(db: Session) -> str:
    cfg = get_settings(db)
    if not (cfg.get("zalo_refresh_token") and cfg.get("zalo_app_id") and cfg.get("zalo_app_secret")):
        raise ChannelError("Thiếu App ID / App Secret / Refresh token của Zalo")
    with _http() as c:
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
        with _http() as c:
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


def zalo_send(db: Session, user_id: str, text: str) -> str | None:
    data = _zalo_call(db, "POST", "/v3.0/oa/message/cs",
                      json={"recipient": {"user_id": user_id}, "message": {"text": text}})
    return (data.get("data") or {}).get("message_id")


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


def messenger_send(db: Session, psid: str, text: str) -> str | None:
    with _http() as c:
        r = c.post(f"{FB_GRAPH}/me/messages", params={"access_token": _fb_token(db)},
                   json={"recipient": {"id": psid}, "messaging_type": "RESPONSE", "message": {"text": text}})
    return _fb_check(r).get("message_id")


def messenger_profile(db: Session, psid: str) -> dict:
    with _http() as c:
        r = c.get(f"{FB_GRAPH}/{psid}", params={"fields": "first_name,last_name,profile_pic",
                                                "access_token": _fb_token(db)})
    d = _fb_check(r)
    name = " ".join(x for x in (d.get("last_name"), d.get("first_name")) if x)
    return {"name": name or None, "avatar": d.get("profile_pic")}


def messenger_test(db: Session) -> str:
    with _http() as c:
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


SENDERS = {"zalo": zalo_send, "messenger": messenger_send}
PROFILES = {"zalo": zalo_profile, "messenger": messenger_profile}
TESTERS = {"zalo": zalo_test, "messenger": messenger_test}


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


def ingest(db: Session, channel: str, user_ext_id: str, text: str | None, attachments: list,
           ext_msg_id: str | None, ts_ms: int | None, direction: str = "in") -> Message | None:
    if ext_msg_id and db.scalar(select(Message.id).where(Message.external_id == ext_msg_id)):
        return None  # duplicate delivery / echo of our own message
    conv = db.scalar(select(Conversation).where(Conversation.channel == channel,
                                                Conversation.external_user_id == user_ext_id))
    when = datetime.utcfromtimestamp(ts_ms / 1000) if ts_ms else datetime.utcnow()
    if conv is None:
        profile = {}
        try:
            profile = PROFILES[channel](db, user_ext_id)
        except Exception as e:  # profile is best-effort
            log.warning("profile lookup failed: %s", e)
        conv = Conversation(channel=channel, external_user_id=user_ext_id,
                            name=profile.get("name") or f"Khách {CHANNEL_LABEL[channel]} …{user_ext_id[-4:]}",
                            avatar=profile.get("avatar"), owner_id=pick_owner(db))
        db.add(conv)
        db.flush()
        if direction == "in" and get_settings(db).get("auto_create_lead", "1") == "1":
            lead = Lead(name=conv.name, source=CHANNEL_LABEL[channel], need=text, owner_id=conv.owner_id)
            db.add(lead)
            db.flush()
            conv.lead_id = lead.id
            db.add(Activity(kind="system", related_type="lead", related_id=lead.id,
                            content=f"Lead tự động tạo từ tin nhắn {CHANNEL_LABEL[channel]}"))
    msg = Message(conversation_id=conv.id, direction=direction, text=text,
                  attachments=json.dumps(attachments, ensure_ascii=False) if attachments else None,
                  external_id=ext_msg_id, created_at=when)
    db.add(msg)
    conv.last_text = preview(text, attachments)
    conv.last_message_at = when
    if direction == "in":
        conv.unread = (conv.unread or 0) + 1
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
        atts.append({"type": a.get("type"), "url": p.get("url") or p.get("thumbnail")})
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
