"""Omnichannel API: live chat & app chat, WhatsApp/SMS webhooks, email compose, quick replies,
internal chat, routing configuration & supervisor view, presence and interaction history."""
import hashlib
import hmac
import json
import logging
import os
import secrets
from datetime import datetime, timedelta

from fastapi import APIRouter, Depends, File, Form, Header, HTTPException, Request, UploadFile
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import PlainTextResponse, Response
from pydantic import BaseModel, Field
from sqlalchemy import func, or_, select
from sqlalchemy.orm import Session

from . import cases, channels, chatlog, files, routing, sessions
from .auth import SECRET_KEY, current_user, require_admin, sees_all
from .db import (Activity, Conversation, ConversationSession, Customer, FbComment, InternalMessage, InternalRead, Lead,
                 Message, PresenceLog, QuickReply, RoutingRule, SessionLocal, Survey, Team, User, get_db)

log = logging.getLogger("crm.omni")
router = APIRouter(prefix="/api")
PUBLIC_PREFIXES = ("/api/livechat/",)  # CORS-enabled for embedding on other sites / mobile apps


def to_dict(obj) -> dict:
    return {c.name: getattr(obj, c.name) for c in obj.__table__.columns}


def require_lead(user: User):
    if not sees_all(user):
        raise HTTPException(403, "Chỉ quản lý hoặc trưởng nhóm được phép")


def _process(handler, *args):
    import time
    db = SessionLocal()
    t0 = time.monotonic()
    try:
        handler(db, *args)
        chatlog.webhook_event("webhook.processed", handler=handler.__name__, ms=int((time.monotonic() - t0) * 1000))
    except Exception as e:
        log.exception("webhook processing failed")
        chatlog.webhook_event("webhook.failed", 40, handler=handler.__name__, error=f"{type(e).__name__}: {e}"[:300])
        db.rollback()
    finally:
        db.close()


# ================================================================= presence (Sẵn sàng / Bận + lý do / Ngoại tuyến)
BUSY_REASONS = ["Nghỉ trưa", "Nghỉ giải lao", "Đang họp", "Đào tạo", "Đang gọi điện cho khách",
                "Xử lý công việc khác", "Sự cố kỹ thuật"]


class PresenceIn(BaseModel):
    status: str | None = Field(None, pattern="^(online|busy|away|offline)$")
    reason: str | None = Field(None, max_length=120)
    source: str | None = Field(None, pattern="^(user|logout)$")


def _apply_presence(db: Session, user: User, status: str, reason: str | None, source: str):
    before = user.presence
    if not routing.set_presence(db, user, status, reason, source) and source in ("logout", "supervisor"):
        last = db.scalar(select(PresenceLog).where(PresenceLog.user_id == user.id).order_by(PresenceLog.id.desc()).limit(1))
        if last:
            last.source = source  # unchanged status: remember who set it last
    if status == "offline" and before != "offline":
        if source == "logout":
            chatlog.agent_event("agent.logout", user)
        c = routing.cfg(db)
        if c.get("reassign_offline") == "1" and (c.get("routing_enabled") == "1" or routing.claim_mode(c)):
            for conv in db.scalars(select(Conversation).where(Conversation.owner_id == user.id, Conversation.status == "open",
                                                              Conversation.waiting_since.is_not(None))):
                routing.requeue(db, conv, f"{user.name} chuyển sang ngoại tuyến — đưa về hàng đợi", skip=user.id)
    db.commit()
    if status == "online" and before != "online":
        routing.dispatch(db)
        db.commit()


@router.post("/me/presence")
def presence(data: PresenceIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Heartbeat (no status) or change of status. Going online triggers dispatch of the queue."""
    user.presence_at = datetime.utcnow()
    if data.status:
        status = "busy" if data.status == "away" else data.status
        if status == "busy" and not (data.reason or "").strip():
            raise HTTPException(400, "Hãy chọn hoặc nhập lý do bận")
        _apply_presence(db, user, status, data.reason, data.source or "user")
    else:
        last = db.scalar(select(PresenceLog).where(PresenceLog.user_id == user.id).order_by(PresenceLog.id.desc()).limit(1))
        if user.presence == "offline" and not (last and last.source in ("user", "supervisor") and last.status == "offline"):
            _apply_presence(db, user, "online", None, "auto")  # an open CRM tab counts as available
        elif not user.presence_since:
            routing.set_presence(db, user, user.presence or "online", user.presence_reason, "auto")
        db.commit()
    return {"presence": user.presence, "reason": user.presence_reason, "since": user.presence_since,
            "busy_reasons": BUSY_REASONS}


# ================================================================= supervisor: agent status monitoring
def _today_start() -> datetime:
    now = datetime.utcnow()
    return (now + routing.TZ_OFFSET).replace(hour=0, minute=0, second=0, microsecond=0) - routing.TZ_OFFSET


@router.get("/monitor/agents")
def monitor_agents(user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    now, day = datetime.utcnow(), _today_start()
    users = list(db.scalars(select(User).where(User.active.is_(True)).order_by(User.name)))
    teams = {t.id: t.name for t in db.scalars(select(Team))}
    open_by = dict(db.execute(select(Conversation.owner_id, func.count()).where(
        Conversation.status == "open", Conversation.owner_id.is_not(None)).group_by(Conversation.owner_id)).all())
    wait_by = dict(db.execute(select(Conversation.owner_id, func.count()).where(
        Conversation.status == "open", Conversation.owner_id.is_not(None), Conversation.waiting_since.is_not(None))
        .group_by(Conversation.owner_id)).all())
    out_by = dict(db.execute(select(Message.sender_user_id, func.count()).where(
        Message.direction == "out", Message.created_at >= day, Message.sender_user_id.is_not(None))
        .group_by(Message.sender_user_id)).all())
    sess = list(db.scalars(select(ConversationSession).where(
        (ConversationSession.opened_at >= day) | (ConversationSession.closed_at >= day) | ConversationSession.closed_at.is_(None))))
    logs = list(db.scalars(select(PresenceLog).where((PresenceLog.ended_at.is_(None)) | (PresenceLog.ended_at >= day))))
    agents = []
    for u in users:
        t = {"online": 0, "busy": 0, "offline": 0}
        reasons: dict[str, int] = {}
        for r in (x for x in logs if x.user_id == u.id):
            sec = max(0, ((r.ended_at or now) - max(r.started_at, day)).total_seconds())
            t[r.status] = t.get(r.status, 0) + sec
            if r.status == "busy":
                reasons[r.reason or "Khác"] = reasons.get(r.reason or "Khác", 0) + int(sec)
        mine = [x for x in sess if x.agent_id == u.id]
        handled = [x for x in mine if x.closed_at and x.closed_at >= day]
        frts = [(x.first_response_at - x.opened_at).total_seconds() for x in mine
                if x.first_response_at and x.first_response_at >= day]
        current = list(db.scalars(select(Conversation).where(Conversation.owner_id == u.id, Conversation.status == "open")
                                  .order_by(Conversation.waiting_since.is_(None), Conversation.waiting_since).limit(8)))
        agents.append({
            "id": u.id, "name": u.name, "email": u.email, "role": u.role, "team_name": teams.get(u.team_id),
            "accept_chats": u.accept_chats, "presence": u.presence or "offline", "reason": u.presence_reason,
            "since": u.presence_since, "last_seen": u.presence_at, "open": open_by.get(u.id, 0), "max_chats": u.max_chats,
            "waiting": wait_by.get(u.id, 0), "msgs_out_today": out_by.get(u.id, 0), "sessions_today": len({x.id for x in mine if x.opened_at >= day or x.claimed_at and x.claimed_at >= day}),
            "handled_today": len(handled), "avg_first_response_sec": round(sum(frts) / len(frts)) if frts else None,
            "online_sec_today": int(t.get("online", 0)), "busy_sec_today": int(t.get("busy", 0)), "busy_reasons_today": reasons,
            "current": [{"id": c.id, "name": c.name, "channel": c.channel, "waiting_since": c.waiting_since,
                         "last_text": c.last_text} for c in current]})
    queue = db.scalar(select(func.count()).select_from(Conversation).where(
        Conversation.status == "open", Conversation.owner_id.is_(None))) or 0
    oldest = db.scalar(select(func.min(Conversation.waiting_since)).where(
        Conversation.status == "open", Conversation.owner_id.is_(None)))
    return {"agents": agents, "queue": queue, "oldest_wait_sec": int((now - oldest).total_seconds()) if oldest else None,
            "now": now, "busy_reasons": BUSY_REASONS}


class SetPresenceIn(BaseModel):
    status: str = Field(pattern="^(online|busy|offline)$")
    reason: str | None = Field(None, max_length=120)


@router.post("/monitor/agents/{uid}/presence")
def supervisor_set_presence(uid: int, data: SetPresenceIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    u = db.get(User, uid)
    if not u:
        raise HTTPException(404, "Không tìm thấy nhân viên")
    reason = data.reason or ("Quản lý đặt" if data.status == "busy" else None)
    _apply_presence(db, u, data.status, reason, "supervisor")
    chatlog.agent_event("agent.status_by_supervisor", u, supervisor=user.email, to=data.status, reason=reason)
    return {"ok": True}


@router.get("/monitor/agents/{uid}/timeline")
def agent_timeline(uid: int, date: str = "", user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    day = _today_start()
    if date:
        try:
            day = datetime.strptime(date, "%Y-%m-%d") - routing.TZ_OFFSET
        except ValueError:
            raise HTTPException(400, "Ngày không hợp lệ")
    end = day + timedelta(days=1)
    rows = db.scalars(select(PresenceLog).where(PresenceLog.user_id == uid, PresenceLog.started_at < end,
                                                (PresenceLog.ended_at.is_(None)) | (PresenceLog.ended_at >= day))
                      .order_by(PresenceLog.started_at))
    return [{"status": r.status, "reason": r.reason, "source": r.source, "started_at": r.started_at, "ended_at": r.ended_at}
            for r in rows]


@router.get("/monitor/sessions")
def monitor_sessions(agent_id: str = "", channel: str = "", status: str = "", date_from: str = "", date_to: str = "",
                     q: str = "", page: int = 1, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    s = select(ConversationSession, Conversation.name).join(Conversation, Conversation.id == ConversationSession.conversation_id)
    if agent_id.isdigit():
        s = s.where(ConversationSession.agent_id == int(agent_id))
    if channel:
        s = s.where(ConversationSession.channel == channel)
    if status == "open":
        s = s.where(ConversationSession.closed_at.is_(None))
    elif status == "closed":
        s = s.where(ConversationSession.closed_at.is_not(None))
    try:
        if date_from:
            s = s.where(ConversationSession.opened_at >= datetime.strptime(date_from, "%Y-%m-%d") - routing.TZ_OFFSET)
        if date_to:
            s = s.where(ConversationSession.opened_at < datetime.strptime(date_to, "%Y-%m-%d") - routing.TZ_OFFSET + timedelta(days=1))
    except ValueError:
        raise HTTPException(400, "Ngày không hợp lệ")
    if q:
        q = q.strip()
        s = s.where(or_(ConversationSession.code.ilike(q), Conversation.name.ilike(f"%{q}%"),
                        Conversation.contact.ilike(f"%{q}%")))
    total = db.scalar(select(func.count()).select_from(s.subquery())) or 0
    size = 50
    rows = db.execute(s.order_by(ConversationSession.opened_at.desc()).offset((max(1, page) - 1) * size).limit(size)).all()
    names = {u.id: u.name for u in db.scalars(select(User))}
    return {"total": total, "page": page, "size": size,
            "items": [{**sessions.as_dict(x, names), "customer": name} for x, name in rows]}


# ================================================================= routing configuration
@router.get("/routing/settings")
def routing_settings(user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    return {**routing.cfg(db), "strategies": routing.STRATEGIES}


@router.put("/routing/settings")
def save_routing_settings(data: dict, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    for k, v in data.items():
        if k in routing.DEFAULTS:
            channels.set_setting(db, k, "" if v is None else str(v).strip())
    db.commit()
    routing.dispatch(db)
    db.commit()
    return routing.cfg(db)


@router.get("/routing/overview")
def routing_overview(user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    used = routing.load(db)
    waiting = dict(db.execute(select(Conversation.owner_id, func.count()).where(
        Conversation.status == "open", Conversation.waiting_since.is_not(None)).group_by(Conversation.owner_id)).all())
    teams = {t.id: t.name for t in db.scalars(select(Team))}
    agents = [{"id": u.id, "name": u.name, "role": u.role, "presence": u.presence, "presence_at": u.presence_at,
               "team_id": u.team_id, "team_name": teams.get(u.team_id), "skills": u.skills, "max_chats": u.max_chats,
               "accept_chats": u.accept_chats, "open": used.get(u.id, 0), "waiting": waiting.get(u.id, 0),
               "last_assigned_at": u.last_assigned_at, "last_reply_at": u.last_reply_at}
              for u in db.scalars(select(User).where(User.active.is_(True)).order_by(User.name))]
    c = routing.cfg(db)
    now = datetime.utcnow()
    q = list(db.scalars(select(Conversation).where(Conversation.status == "open", Conversation.owner_id.is_(None))))
    q.sort(key=lambda x: routing.queue_key(x, c, now))
    queue = [{"id": x.id, "name": x.name, "channel": x.channel, "priority": x.priority, "vip": x.vip,
              "team_name": teams.get(x.team_id), "skill": x.skill, "waiting_since": x.waiting_since,
              "sla_due_at": x.sla_due_at, "last_text": x.last_text} for x in q[:200]]
    return {"stats": routing.stats(db), "agents": agents, "queue": queue}


@router.post("/routing/dispatch")
def dispatch_now(user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    n = routing.dispatch(db)
    db.commit()
    return {"assigned": n}


class AgentIn(BaseModel):
    team_id: int | None = None
    skills: str | None = Field(None, max_length=400)
    max_chats: int = Field(5, ge=1, le=100)
    accept_chats: bool = True


@router.put("/routing/agents/{uid}")
def update_agent(uid: int, data: AgentIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    u = db.get(User, uid)
    if not u:
        raise HTTPException(404)
    u.team_id, u.skills, u.max_chats, u.accept_chats = data.team_id, (data.skills or "").strip() or None, data.max_chats, data.accept_chats
    db.commit()
    return {"ok": True}


class TeamIn(BaseModel):
    name: str = Field(min_length=1, max_length=200)
    description: str | None = None
    overflow_team_id: int | None = None
    overflow_minutes: int = Field(0, ge=0, le=1440)


@router.get("/teams")
def list_teams(user: User = Depends(current_user), db: Session = Depends(get_db)):
    members = dict(db.execute(select(User.team_id, func.count()).where(User.active.is_(True)).group_by(User.team_id)).all())
    return [{**to_dict(t), "members": members.get(t.id, 0)} for t in db.scalars(select(Team).order_by(Team.name))]


@router.post("/teams")
def create_team(data: TeamIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    t = Team(**data.model_dump())
    db.add(t)
    db.commit()
    return to_dict(t)


@router.put("/teams/{tid}")
def update_team(tid: int, data: TeamIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    t = db.get(Team, tid)
    if not t:
        raise HTTPException(404)
    if data.overflow_team_id == tid:
        raise HTTPException(400, "Nhóm dự phòng phải khác nhóm hiện tại")
    for k, v in data.model_dump().items():
        setattr(t, k, v)
    db.commit()
    return to_dict(t)


@router.delete("/teams/{tid}")
def delete_team(tid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    t = db.get(Team, tid)
    if t:
        for u in db.scalars(select(User).where(User.team_id == tid)):
            u.team_id = None
        for x in db.scalars(select(Team).where(Team.overflow_team_id == tid)):
            x.overflow_team_id = None
        db.delete(t)
        db.commit()
    return {"ok": True}


class RuleIn(BaseModel):
    name: str = Field(min_length=1, max_length=200)
    position: int = 0
    active: bool = True
    channel: str | None = None
    keywords: str | None = None
    vip_only: bool = False
    team_id: int | None = None
    skill: str | None = None
    priority: int | None = Field(None, ge=0, le=3)


@router.get("/routing/rules")
def list_rules(user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    return [to_dict(r) for r in db.scalars(select(RoutingRule).order_by(RoutingRule.position, RoutingRule.id))]


@router.post("/routing/rules")
def create_rule(data: RuleIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    r = RoutingRule(**data.model_dump())
    db.add(r)
    db.commit()
    return to_dict(r)


@router.put("/routing/rules/{rid}")
def update_rule(rid: int, data: RuleIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    r = db.get(RoutingRule, rid)
    if not r:
        raise HTTPException(404)
    for k, v in data.model_dump().items():
        setattr(r, k, v)
    db.commit()
    return to_dict(r)


@router.delete("/routing/rules/{rid}")
def delete_rule(rid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    r = db.get(RoutingRule, rid)
    if r:
        db.delete(r)
        db.commit()
    return {"ok": True}


# ================================================================= quick replies
class QuickIn(BaseModel):
    shortcut: str = Field(min_length=1, max_length=50, pattern=r"^[\w\-]+$")
    title: str = Field(min_length=1, max_length=200)
    content: str = Field(min_length=1, max_length=4000)
    shared: bool = True


def _qr_dict(q: QuickReply) -> dict:
    return {**to_dict(q), "shared": q.owner_id is None}


@router.get("/quick-replies")
def list_quick(user: User = Depends(current_user), db: Session = Depends(get_db)):
    s = select(QuickReply).where(or_(QuickReply.owner_id.is_(None), QuickReply.owner_id == user.id))
    return [_qr_dict(q) for q in db.scalars(s.order_by(QuickReply.shortcut))]


def _qr_check(q: QuickReply | None, user: User):
    if not q:
        raise HTTPException(404)
    if q.owner_id is None and not sees_all(user):
        raise HTTPException(403, "Chỉ quản lý được sửa mẫu dùng chung")
    if q.owner_id is not None and q.owner_id != user.id:
        raise HTTPException(403)


@router.post("/quick-replies")
def create_quick(data: QuickIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    if data.shared and not sees_all(user):
        raise HTTPException(403, "Chỉ quản lý được tạo mẫu dùng chung — hãy bỏ chọn “Dùng chung”")
    q = QuickReply(shortcut=data.shortcut.lower(), title=data.title, content=data.content,
                   owner_id=None if data.shared else user.id)
    db.add(q)
    db.commit()
    return _qr_dict(q)


@router.put("/quick-replies/{qid}")
def update_quick(qid: int, data: QuickIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    q = db.get(QuickReply, qid)
    _qr_check(q, user)
    if data.shared and not sees_all(user):
        raise HTTPException(403, "Chỉ quản lý được tạo mẫu dùng chung")
    q.shortcut, q.title, q.content = data.shortcut.lower(), data.title, data.content
    q.owner_id = None if data.shared else (q.owner_id or user.id)
    db.commit()
    return _qr_dict(q)


@router.delete("/quick-replies/{qid}")
def delete_quick(qid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    q = db.get(QuickReply, qid)
    _qr_check(q, user)
    db.delete(q)
    db.commit()
    return {"ok": True}


# ================================================================= internal chat
def _dm(a: int, b: int) -> str:
    return f"dm:{min(a, b)}:{max(a, b)}"


def _can_room(room: str, user: User) -> bool:
    if room == "all":
        return True
    if room.startswith("team:"):
        return sees_all(user) or room == f"team:{user.team_id}"
    if room.startswith("dm:"):
        return str(user.id) in room.split(":")[1:]
    return False


@router.get("/internal/rooms")
def internal_rooms(user: User = Depends(current_user), db: Session = Depends(get_db)):
    rooms = [{"room": "all", "name": "Kênh chung", "kind": "all"}]
    for t in db.scalars(select(Team).order_by(Team.name)):
        if sees_all(user) or user.team_id == t.id:
            rooms.append({"room": f"team:{t.id}", "name": f"Nhóm {t.name}", "kind": "team"})
    for u in db.scalars(select(User).where(User.active.is_(True), User.id != user.id).order_by(User.name)):
        rooms.append({"room": _dm(user.id, u.id), "name": u.name, "kind": "dm", "user_id": u.id, "presence": u.presence})
    reads = {r.room: r.last_id for r in db.scalars(select(InternalRead).where(InternalRead.user_id == user.id))}
    keys = [r["room"] for r in rooms]
    last = {room: (mid, txt, at) for room, mid, txt, at in db.execute(
        select(InternalMessage.room, InternalMessage.id, InternalMessage.text, InternalMessage.created_at)
        .where(InternalMessage.id.in_(select(func.max(InternalMessage.id)).where(InternalMessage.room.in_(keys))
                                      .group_by(InternalMessage.room)))).all()}
    for r in rooms:
        lm = last.get(r["room"])
        r["last_text"], r["last_at"] = (lm[1][:120], lm[2]) if lm else (None, None)
        seen = reads.get(r["room"], 0)
        r["unread"] = db.scalar(select(func.count()).select_from(InternalMessage).where(
            InternalMessage.room == r["room"], InternalMessage.id > seen, InternalMessage.user_id != user.id)) \
            if lm and lm[0] > seen else 0
    return rooms


@router.get("/internal/unread")
def internal_unread(user: User = Depends(current_user), db: Session = Depends(get_db)):
    return {"count": sum(r["unread"] for r in internal_rooms(user, db))}


class InternalIn(BaseModel):
    room: str = Field(max_length=50)
    text: str = Field(min_length=1, max_length=4000)
    conversation_id: int | None = None


@router.get("/internal/messages")
def internal_messages(room: str, after: int = 0, user: User = Depends(current_user), db: Session = Depends(get_db)):
    if not _can_room(room, user):
        raise HTTPException(403)
    rows = list(db.scalars(select(InternalMessage).where(InternalMessage.room == room, InternalMessage.id > after)
                           .order_by(InternalMessage.id.desc()).limit(300)))[::-1]
    names = {u.id: u.name for u in db.scalars(select(User))}
    if rows:
        rd = db.get(InternalRead, (user.id, room))
        if rd:
            rd.last_id = max(rd.last_id, rows[-1].id)
        else:
            db.add(InternalRead(user_id=user.id, room=room, last_id=rows[-1].id))
        db.commit()
    return [{**to_dict(m), "user_name": names.get(m.user_id)} for m in rows]


@router.post("/internal/messages")
def internal_send(data: InternalIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    if not _can_room(data.room, user):
        raise HTTPException(403)
    m = InternalMessage(room=data.room, user_id=user.id, text=data.text, conversation_id=data.conversation_id)
    db.add(m)
    db.flush()
    rd = db.get(InternalRead, (user.id, data.room))
    if rd:
        rd.last_id = m.id
    else:
        db.add(InternalRead(user_id=user.id, room=data.room, last_id=m.id))
    db.commit()
    return {**to_dict(m), "user_name": user.name}


# ================================================================= interaction history
@router.get("/history/{rtype}/{rid}")
def history(rtype: str, rid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Unified timeline of a customer or lead across every channel."""
    if rtype not in ("customer", "lead"):
        raise HTTPException(404)
    Model = Customer if rtype == "customer" else Lead
    obj = db.get(Model, rid)
    if not obj:
        raise HTTPException(404)
    if not sees_all(user) and obj.owner_id not in (None, user.id):
        raise HTTPException(403)
    conds = [Conversation.customer_id == rid] if rtype == "customer" else [Conversation.lead_id == rid]
    if rtype == "customer":  # include conversations of leads converted into this customer
        conds.append(Conversation.lead_id.in_(select(Lead.id).where(Lead.status == "converted", Lead.name == obj.name)))
    convs = list(db.scalars(select(Conversation).where(or_(*conds))))
    names = {u.id: u.name for u in db.scalars(select(User))}
    items = []
    by_id = {c.id: c for c in convs}
    if by_id:
        for m in db.scalars(select(Message).where(Message.conversation_id.in_(by_id), Message.direction.in_(("in", "out", "note")))
                            .order_by(Message.id.desc()).limit(500)):
            c = by_id[m.conversation_id]
            items.append({"at": m.created_at, "kind": "message", "channel": c.channel, "direction": m.direction,
                          "text": m.text or channels.preview(None, json.loads(m.attachments) if m.attachments else []),
                          "who": names.get(m.sender_user_id) if m.direction != "in" else c.name, "conversation_id": c.id})
    for a in db.scalars(select(Activity).where(Activity.related_type == rtype, Activity.related_id == rid).limit(300)):
        items.append({"at": a.created_at, "kind": "activity", "channel": a.kind, "direction": None, "text": a.content,
                      "who": names.get(a.user_id)})
    lead_ids = [rid] if rtype == "lead" else [c.lead_id for c in convs if c.lead_id]
    if lead_ids:
        for fc in db.scalars(select(FbComment).where(FbComment.lead_id.in_(lead_ids))):
            items.append({"at": fc.created_time, "kind": "message", "channel": "comment", "direction": "in",
                          "text": fc.message, "who": fc.from_name})
    items.sort(key=lambda x: x["at"] or datetime.min, reverse=True)
    summary = {}
    for c in convs:
        summary[c.channel] = summary.get(c.channel, 0) + 1
    return {"conversations": [{"id": c.id, "channel": c.channel, "name": c.name, "status": c.status,
                               "last_text": c.last_text, "last_message_at": c.last_message_at,
                               "owner_name": names.get(c.owner_id)} for c in convs],
            "channels": summary, "items": items[:500]}


# ================================================================= email compose
class ComposeIn(BaseModel):
    to: str = Field(min_length=3, max_length=200, pattern=r"^[^@\s]+@[^@\s]+\.[^@\s]+$")
    name: str | None = Field(None, max_length=200)
    subject: str = Field(min_length=1, max_length=300)
    text: str = Field(min_length=1, max_length=20000)
    customer_id: int | None = None
    lead_id: int | None = None


@router.post("/email/compose")
def compose_email(data: ComposeIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    addr = data.to.strip().lower()
    try:
        mid = channels.smtp_send(db, addr, data.subject, data.text)
    except channels.ChannelError as e:
        raise HTTPException(400, str(e))
    conv = db.scalar(select(Conversation).where(Conversation.channel == "email", Conversation.external_user_id == addr))
    if not conv:
        conv = Conversation(channel="email", external_user_id=addr, name=data.name or addr, contact=addr, status="open",
                            priority=1, owner_id=user.id, assigned_at=datetime.utcnow())
        db.add(conv)
        db.flush()
    conv.subject = data.subject
    conv.customer_id = data.customer_id or conv.customer_id
    conv.lead_id = data.lead_id or conv.lead_id
    channels.link_customer(db, conv, addr)
    if conv.status == "closed":
        conv.status = "open"
    if conv.owner_id is None:
        conv.owner_id, conv.assigned_at = user.id, datetime.utcnow()
    sess = sessions.on_message(db, conv, "out", user)
    db.add(Message(conversation_id=conv.id, direction="out", text=f"[{data.subject}]\n{data.text}", external_id=mid,
                   sender_user_id=user.id, session_id=sess.id))
    chatlog.event("msg.out", conv=conv, sess=sess, user=user, source="email_compose", subject=data.subject,
                  ext_msg=mid, len=len(data.text), text=chatlog.text_field(data.text))
    conv.last_text, conv.last_message_at = data.text[:300], datetime.utcnow()
    if conv.customer_id:
        db.add(Activity(kind="email", related_type="customer", related_id=conv.customer_id, user_id=user.id,
                        content=f"Gửi email: {data.subject}"))
    db.commit()
    return {"conversation_id": conv.id}


# ================================================================= WhatsApp webhook
@router.get("/webhooks/whatsapp")
def whatsapp_verify(request: Request, db: Session = Depends(get_db)):
    p = request.query_params
    token = channels.get_settings(db).get("wa_verify_token")
    if p.get("hub.mode") == "subscribe" and token and secrets.compare_digest(p.get("hub.verify_token", ""), token):
        return PlainTextResponse(p.get("hub.challenge", ""))
    raise HTTPException(403, "Verify token không khớp")


@router.post("/webhooks/whatsapp")
async def whatsapp_webhook(request: Request):
    raw = await request.body()
    db = SessionLocal()
    try:
        cfg = channels.get_settings(db)
    finally:
        db.close()
    secret = cfg.get("wa_app_secret") or cfg.get("fb_app_secret")
    if not secret or not channels.verify_messenger(raw, request.headers.get("x-hub-signature-256", ""), secret):
        raise HTTPException(403, "Chữ ký không hợp lệ")
    await run_in_threadpool(_process, channels.handle_whatsapp, json.loads(raw))
    return {"ok": True}


# ================================================================= SMS webhook
def _sms_in(db: Session, frm: str, text: str, mid: str | None):
    local = channels.phone_local(frm) or frm
    channels.ingest(db, "sms", local, text, [], mid, None, name=local, contact=local)


@router.post("/webhooks/sms")
async def sms_webhook(request: Request, key: str = ""):
    db = SessionLocal()
    try:
        cfg = channels.get_settings(db)
    finally:
        db.close()
    ctype = request.headers.get("content-type", "")
    if "json" in ctype:
        params = await request.json()
    else:
        params = dict(await request.form())
    if cfg.get("sms_provider") == "twilio" and "From" in params:
        base = (os.getenv("PUBLIC_URL") or str(request.base_url)).rstrip("/")
        url = base + request.url.path + (f"?{request.url.query}" if request.url.query else "")
        if not cfg.get("sms_twilio_token") or not channels.verify_twilio(url, params, request.headers.get("x-twilio-signature", ""),
                                                                         cfg["sms_twilio_token"]):
            raise HTTPException(403, "Chữ ký Twilio không hợp lệ")
        await run_in_threadpool(_process, _sms_in, params.get("From", ""), params.get("Body", ""), params.get("MessageSid"))
        return Response('<?xml version="1.0" encoding="UTF-8"?><Response></Response>', media_type="application/xml")
    if not cfg.get("sms_inbound_key") or not secrets.compare_digest(key, cfg["sms_inbound_key"]):
        raise HTTPException(403, "Sai khóa nhận SMS")
    frm = str(params.get("from") or params.get("phone") or params.get("sender") or "")
    text = str(params.get("text") or params.get("message") or params.get("content") or "")
    if not frm:
        raise HTTPException(400, "Thiếu số điện thoại người gửi (from)")
    await run_in_threadpool(_process, _sms_in, frm, text, str(params.get("id") or "") or None)
    return {"ok": True}


# ================================================================= live chat (website widget) & mobile app chat
def _token(channel: str, vid: str) -> str:
    return hmac.new(SECRET_KEY.encode(), f"{channel}:{vid}".encode(), hashlib.sha256).hexdigest()[:40]


def _chat_auth(db: Session, channel: str, key: str, app_key: str | None) -> dict:
    cfg = channels.get_settings(db)
    if channel == "web":
        if cfg.get("livechat_enabled") != "1" or not cfg.get("livechat_key") or not secrets.compare_digest(key or "", cfg["livechat_key"]):
            raise HTTPException(403, "Chat trực tuyến chưa bật hoặc sai mã nhúng")
    elif channel == "app":
        if cfg.get("app_chat_enabled") != "1" or not cfg.get("app_chat_key") or not secrets.compare_digest(app_key or "", cfg["app_chat_key"]):
            raise HTTPException(403, "Sai khóa ứng dụng (X-App-Key)")
    else:
        raise HTTPException(404)
    return cfg


class ChatStartIn(BaseModel):
    channel: str = Field("web", pattern="^(web|app)$")
    key: str | None = None
    visitor_id: str | None = Field(None, max_length=80, pattern=r"^[\w\-]+$")
    name: str | None = Field(None, max_length=200)
    phone: str | None = Field(None, max_length=50)
    email: str | None = Field(None, max_length=200)
    page: str | None = Field(None, max_length=500)


class ChatMsgIn(BaseModel):
    channel: str = Field("web", pattern="^(web|app)$")
    visitor_id: str = Field(max_length=80)
    token: str = Field(max_length=80)
    text: str = Field(min_length=1, max_length=4000)


def _online(db: Session) -> bool:
    c = routing.cfg(db)
    return routing.in_business_hours(c) and bool(db.scalar(select(func.count()).select_from(User).where(
        User.active.is_(True), User.accept_chats.is_(True), User.presence == "online")))


@router.post("/livechat/session")
def chat_session(data: ChatStartIn, x_app_key: str | None = Header(None), db: Session = Depends(get_db)):
    cfg = _chat_auth(db, data.channel, data.key, x_app_key)
    vid = data.visitor_id or secrets.token_hex(12)
    conv = db.scalar(select(Conversation).where(Conversation.channel == data.channel, Conversation.external_user_id == vid))
    contact = (data.phone or "").strip() or (data.email or "").strip().lower() or None
    if conv and (data.name or contact):
        if data.name:
            conv.name = data.name[:200]
        if contact:
            conv.contact = contact
            channels.link_customer(db, conv, contact)
            if conv.lead_id and (ld := db.get(Lead, conv.lead_id)):
                ld.phone = ld.phone or (data.phone or None)
                ld.email = ld.email or (data.email or None)
                ld.name = data.name or ld.name
        db.commit()
    return {"visitor_id": vid, "token": _token(data.channel, vid), "online": _online(db),
            "title": cfg.get("livechat_title") or "Hỗ trợ trực tuyến", "color": cfg.get("livechat_color") or "#4f46e5",
            "welcome": cfg.get("livechat_welcome") or "Xin chào 👋 Chúng tôi có thể giúp gì cho anh/chị?",
            "ask_info": cfg.get("livechat_ask_info", "1") == "1", "has_conversation": bool(conv),
            "name": conv.name if conv and not conv.name.startswith("Khách ") else None}


def _chat_conv(db: Session, channel: str, vid: str, token: str) -> Conversation | None:
    if not secrets.compare_digest(token, _token(channel, vid)):
        raise HTTPException(403, "Phiên chat không hợp lệ")
    return db.scalar(select(Conversation).where(Conversation.channel == channel, Conversation.external_user_id == vid))


@router.post("/livechat/messages")
def chat_send(data: ChatMsgIn, request: Request, db: Session = Depends(get_db)):
    _chat_conv(db, data.channel, data.visitor_id, data.token)
    page = request.headers.get("referer")
    m = channels.ingest(db, data.channel, data.visitor_id, data.text, [], None, None,
                        name=f"Khách {'website' if data.channel == 'web' else 'ứng dụng'} #{data.visitor_id[-4:]}")
    if page and m:
        conv = db.get(Conversation, m.conversation_id)
        if conv and not conv.subject:
            conv.subject = page[:300]
            db.commit()
    return {"ok": True, "id": m.id if m else None}


@router.get("/livechat/messages")
def chat_poll(visitor_id: str, token: str, channel: str = "web", after: int = 0, db: Session = Depends(get_db)):
    conv = _chat_conv(db, channel, visitor_id, token)
    if not conv:
        return {"messages": [], "online": _online(db)}
    names = {u.id: u.name for u in db.scalars(select(User))}
    rows = db.scalars(select(Message).where(Message.conversation_id == conv.id, Message.id > after,
                                            Message.direction.in_(("in", "out")), Message.status == "ok")
                      .order_by(Message.id).limit(200))
    agent = names.get(conv.owner_id)
    svs = {v.token: v.score for v in db.scalars(select(Survey).where(Survey.conversation_id == conv.id))}

    def atts(m):
        out = []
        for a in json.loads(m.attachments) if m.attachments else []:
            if a.get("type") == "survey":
                out.append({"type": "survey", "token": a.get("token"), "score": svs.get(a.get("token"))})
            elif a.get("upload_id") or (a.get("url") or "").startswith("/files/"):
                out.append({k: a.get(k) for k in ("type", "kind", "url", "name", "size", "mime")})
        return out
    return {"messages": [{"id": m.id, "from": "me" if m.direction == "in" else "agent", "text": m.text,
                          "attachments": atts(m), "agent": names.get(m.sender_user_id) or "Hỗ trợ viên", "at": m.created_at}
                         for m in rows],
            "agent": agent, "online": _online(db)}


@router.post("/livechat/upload")
async def chat_upload(request: Request, channel: str = Form("web"), visitor_id: str = Form(..., max_length=80),
                      token: str = Form(..., max_length=80), text: str = Form("", max_length=1000),
                      file: UploadFile = File(...)):
    if channel not in ("web", "app"):
        raise HTTPException(400, "Kênh không hợp lệ")
    data = await file.read(files.MAX_MB * 1024 * 1024 + 1)

    def work():
        db = SessionLocal()
        try:
            _chat_conv(db, channel, visitor_id, token)
            up = files.save(db, data, file.filename, file.content_type, source="customer")
            db.commit()
            m = channels.ingest(db, channel, visitor_id, text.strip() or None, [files.att(up)], None, None,
                                name=f"Khách {'website' if channel == 'web' else 'ứng dụng'} #{visitor_id[-4:]}")
            return {"ok": True, "id": m.id if m else None}
        finally:
            db.close()
    try:
        return await run_in_threadpool(work)
    except files.FileError as e:
        raise HTTPException(400, str(e))


class ChatSurveyIn(BaseModel):
    channel: str = Field("web", pattern="^(web|app)$")
    visitor_id: str = Field(max_length=80)
    token: str = Field(max_length=80)
    survey: str = Field(max_length=40)
    score: int = Field(ge=1, le=5)
    comment: str | None = Field(None, max_length=2000)


@router.post("/livechat/survey")
def chat_survey(data: ChatSurveyIn, db: Session = Depends(get_db)):
    conv = _chat_conv(db, data.channel, data.visitor_id, data.token)
    sv = db.scalar(select(Survey).where(Survey.token == data.survey))
    if not conv or not sv or sv.conversation_id != conv.id:
        raise HTTPException(404, "Không tìm thấy khảo sát")
    try:
        cases.answer(db, data.survey, data.score, data.comment, "widget")
    except cases.CaseError as e:
        raise HTTPException(e.status, str(e))
    return {"ok": True}


# ================================================================= background worker
def start_worker():
    """Routing tick (20s) + email polling (60s). A file lock keeps it to one process per server."""
    import fcntl
    import threading
    import time

    os.makedirs("data", exist_ok=True)
    fh = open("data/.worker.lock", "w")
    try:
        fcntl.flock(fh, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except OSError:
        fh.close()
        return  # another worker process runs the background jobs

    def loop():
        n = 0
        while True:
            db = SessionLocal()
            try:
                r = routing.tick(db)
                if any(r.values()):
                    log.info("worker.tick %s", " ".join(f"{k}={v}" for k, v in r.items()))
                if n % 3 == 0:
                    try:
                        got = channels.email_fetch(db)
                        if got:
                            chatlog.conn_event("email.fetch", channel="email", proto="imap", new_messages=got)
                    except Exception as e:
                        log.warning("email fetch failed: %s", e)
                        chatlog.conn_event("api.call", 40, channel="email", proto="imap", status="error",
                                           error=f"{type(e).__name__}: {e}"[:300])
            except Exception:
                log.exception("background tick failed")  # → service/error.log
                db.rollback()
            finally:
                db.close()
            n += 1
            time.sleep(20)

    threading.Thread(target=loop, name="crm-worker", daemon=True).start()
    start_worker.lock = fh  # keep the lock for the life of the process
