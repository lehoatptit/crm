"""Interaction routing — Digital ACD.

Every customer interaction (conversation) is either assigned to an agent or waits in the queue.
The dispatcher takes queued interactions in priority order (VIP, priority, SLA deadline, waiting time)
and hands each to the best available agent according to the configured strategy:

* round_robin   – agents take turns (the one assigned longest ago goes next)
* least_active  – agent with the fewest open interactions
* longest_idle  – agent idle the longest (last assignment / last reply)

Filters applied before the strategy: agent accepts chats, is online (optional), below capacity,
belongs to the interaction's team (with overflow to another team), has the required skill.
Last-agent routing prefers the agent who served the customer before.
A background tick handles presence timeouts, auto-reassignment, SLA and business hours.
"""
import logging
import re
import unicodedata
from datetime import datetime, timedelta, timezone

from sqlalchemy import func, select, update
from sqlalchemy.orm import Session

from . import chatlog, sessions
from .db import Conversation, Customer, Message, PresenceLog, RoutingRule, Setting, Team, User

log = logging.getLogger("crm.routing")

DEFAULTS = {
    "routing_mode": "claim",         # claim = mọi nhân viên cùng thấy, ai bấm Nhận trước thì xử lý; auto = Digital ACD
    "routing_enabled": "1",          # Digital ACD on; off = manual assignment only
    "routing_strategy": "least_active",
    "routing_skills": "1",
    "routing_last_agent": "1",
    "routing_vip": "1",
    "routing_require_online": "1",
    "sla_minutes": "15",
    "sla_vip_minutes": "5",
    "reassign_minutes": "10",       # 0 = off
    "reassign_offline": "1",
    "presence_timeout": "3",        # minutes without heartbeat => offline
    "bh_enabled": "0",
    "bh_days": "1,2,3,4,5,6",       # 1 = Monday … 7 = Sunday
    "bh_start": "08:00",
    "bh_end": "17:30",
    "bh_offhours_route": "0",       # 1 = still assign to online agents outside business hours
    "bh_message": "Cảm ơn anh/chị đã liên hệ! Hiện đã ngoài giờ làm việc, chúng em sẽ phản hồi ngay khi vào ca ạ.",
    "auto_close_hours": "0",        # 0 = off
}
STRATEGIES = {"round_robin": "Luân phiên", "least_active": "Ít tương tác nhất", "longest_idle": "Rảnh lâu nhất"}
TZ_OFFSET = timedelta(hours=7)  # Asia/Ho_Chi_Minh, no DST
FAR = datetime(9999, 1, 1)


def utcnow() -> datetime:
    return datetime.utcnow()


def cfg(db: Session) -> dict:
    rows = {s.key: s.value for s in db.scalars(select(Setting).where(Setting.key.in_(DEFAULTS)))}
    return {k: (rows.get(k) if rows.get(k) is not None else v) for k, v in DEFAULTS.items()}


def _int(c: dict, k: str) -> int:
    try:
        return int(c.get(k) or 0)
    except ValueError:
        return int(DEFAULTS[k])


def norm(s: str | None) -> str:
    s = unicodedata.normalize("NFD", (s or "").lower().replace("đ", "d"))
    return "".join(ch for ch in s if unicodedata.category(ch) != "Mn")


def kw_match(keyword: str, text: str) -> bool:
    """Whole-word match. Accent-sensitive ("hỏng" ≠ "không"), except when the customer typed
    without diacritics or the keyword has none — then compare unaccented."""
    k, t = keyword.lower().strip(), (text or "").lower()
    if not k:
        return False
    whole = lambda needle, hay: re.search(r"(?<!\w)" + re.escape(needle) + r"(?!\w)", hay) is not None
    if whole(k, t):
        return True
    if norm(t) == t.replace("đ", "d") or norm(k) == k.replace("đ", "d"):
        return whole(norm(k), norm(t))
    return False


def skills_of(u: User) -> set[str]:
    return {norm(x).strip() for x in (u.skills or "").split(",") if x.strip()}


# ---------------------------------------------------------------- business hours
def in_business_hours(c: dict, at: datetime | None = None) -> bool:
    if c.get("bh_enabled") != "1":
        return True
    local = (at or utcnow()) + TZ_OFFSET
    days = {int(d) for d in (c.get("bh_days") or "").split(",") if d.strip().isdigit()}
    if local.isoweekday() not in days:
        return False
    hm = local.strftime("%H:%M")
    return (c.get("bh_start") or "00:00") <= hm < (c.get("bh_end") or "23:59")


def claim_mode(c: dict) -> bool:
    return c.get("routing_mode", "claim") == "claim"


def may_dispatch(c: dict) -> bool:
    return not claim_mode(c) and c.get("routing_enabled") == "1" and (in_business_hours(c) or c.get("bh_offhours_route") == "1")


# ---------------------------------------------------------------- helpers
def sys_note(db: Session, conv: Conversation, text: str):
    db.add(Message(conversation_id=conv.id, direction="sys", text=text, session_id=conv.session_id))


PRESENCE_LABEL = {"online": "Sẵn sàng", "busy": "Bận", "offline": "Ngoại tuyến"}


def set_presence(db: Session, user: User, status: str, reason: str | None = None, source: str = "user") -> bool:
    """Change an agent's status, keep the history (PresenceLog) and write agents.log."""
    reason = ((reason or "").strip()[:120] or None) if status == "busy" else None
    if user.presence == status and (user.presence_reason or None) == reason and user.presence_since:
        return False
    now = utcnow()
    prev, prev_reason, since = user.presence, user.presence_reason, user.presence_since
    for row in db.scalars(select(PresenceLog).where(PresenceLog.user_id == user.id, PresenceLog.ended_at.is_(None))):
        row.ended_at = now
    db.add(PresenceLog(user_id=user.id, status=status, reason=reason, started_at=now, source=source))
    user.presence, user.presence_reason, user.presence_since = status, reason, now
    chatlog.agent_event("agent.status", user, **{"from": prev, "to": status, "reason": reason, "prev_reason": prev_reason,
                        "source": source, "prev_duration_sec": int((now - since).total_seconds()) if since else None})
    return True


def load(db: Session) -> dict[int, int]:
    """Open interactions per agent (capacity usage)."""
    return dict(db.execute(select(Conversation.owner_id, func.count()).where(
        Conversation.status == "open", Conversation.owner_id.is_not(None)).group_by(Conversation.owner_id)).all())


def set_sla(conv: Conversation, c: dict):
    if conv.waiting_since:
        mins = _int(c, "sla_vip_minutes") if conv.vip and _int(c, "sla_vip_minutes") else _int(c, "sla_minutes")
        conv.sla_due_at = conv.waiting_since + timedelta(minutes=mins) if mins else None
    else:
        conv.sla_due_at = None


def queue_key(conv: Conversation, c: dict, now: datetime):
    eff = conv.priority or 0
    if conv.vip and c.get("routing_vip") == "1":
        eff += 2
    if conv.sla_due_at and conv.sla_due_at <= now + timedelta(minutes=2):
        eff += 1  # SLA routing: about to breach
    return (-eff, conv.sla_due_at or FAR, conv.waiting_since or conv.created_at or now)


def apply_rules(db: Session, conv: Conversation, text: str | None):
    for r in db.scalars(select(RoutingRule).where(RoutingRule.active.is_(True)).order_by(RoutingRule.position, RoutingRule.id)):
        if r.channel and r.channel != conv.channel:
            continue
        if r.vip_only and not conv.vip:
            continue
        kws = [k for k in (r.keywords or "").split(",") if k.strip()]
        if kws and not any(kw_match(k, text or "") for k in kws):
            continue
        if r.team_id:
            conv.team_id = r.team_id
        if r.skill:
            conv.skill = r.skill.strip()
        if r.priority is not None:
            conv.priority = max(conv.priority or 0, r.priority)
        sys_note(db, conv, f"Áp dụng quy tắc phân bổ “{r.name}”")
        return r
    return None


# ---------------------------------------------------------------- agent selection
def pick_agent(db: Session, conv: Conversation | None = None, *, team_id=None, skill=None, exclude=None,
               prefer=None, capacity=True, c: dict | None = None) -> User | None:
    c = c or cfg(db)
    if conv is not None:
        team_id = conv.team_id if team_id is None else team_id
        skill = conv.skill if skill is None else skill
        exclude = conv.skip_agent_id if exclude is None else exclude
        prefer = conv.last_owner_id if prefer is None else prefer
    agents = list(db.scalars(select(User).where(User.active.is_(True), User.accept_chats.is_(True))))
    everyone = agents
    if c.get("routing_require_online") == "1":
        agents = [u for u in agents if u.presence == "online"]
    if exclude:
        agents = [u for u in agents if u.id != exclude]
    used = load(db)
    if capacity:
        agents = [u for u in agents if used.get(u.id, 0) < (u.max_chats or 5)]
    want = norm(skill).strip() if skill and c.get("routing_skills") == "1" else ""
    if want and not any(want in skills_of(u) for u in everyone):
        want = ""  # nobody has this skill at all: don't block the interaction forever
    tid, tried = team_id, set()
    while True:
        cand = [u for u in agents if tid is None or u.team_id == tid]
        if want and not tried:  # skill is required in the primary team; overflow teams take anyone
            cand = [u for u in cand if want in skills_of(u)]
        if cand:
            break
        if tid is None:
            return None
        team = db.get(Team, tid)
        tried.add(tid)
        nxt = team.overflow_team_id if team else None
        if team and team.overflow_minutes and conv is not None and conv.waiting_since:
            if utcnow() - conv.waiting_since < timedelta(minutes=team.overflow_minutes):
                return None  # wait for the primary team a little longer
        if not nxt or nxt in tried:
            return None
        tid = nxt
    if prefer and c.get("routing_last_agent") == "1":
        for u in cand:
            if u.id == prefer:
                return u
    old = datetime.min
    strategy = c.get("routing_strategy")
    if strategy == "round_robin":
        return min(cand, key=lambda u: (u.last_assigned_at or old, u.id))
    if strategy == "longest_idle":
        return min(cand, key=lambda u: (max(u.last_assigned_at or old, u.last_reply_at or old), u.id))
    return min(cand, key=lambda u: (used.get(u.id, 0), u.last_assigned_at or old, u.id))


def assign(db: Session, conv: Conversation, agent: User, note: str, how: str = "auto") -> bool:
    """Atomically take a queued interaction (safe with several workers). how: auto | claim | auto_reassign"""
    db.flush()
    res = db.execute(update(Conversation).where(Conversation.id == conv.id, Conversation.owner_id.is_(None))
                     .values(owner_id=agent.id, assigned_at=utcnow()))
    if not res.rowcount:
        db.refresh(conv)
        return False
    db.refresh(conv)
    agent.last_assigned_at = utcnow()
    sys_note(db, conv, note)
    sessions.on_assign(db, conv, agent, how)
    chatlog.event("conv.claim" if how == "claim" else "conv.assign", conv=conv, user=agent, how=how, note=note)
    return True


def set_owner(db: Session, conv: Conversation, user_id: int | None, actor: User):
    """Manual assignment / transfer."""
    if conv.owner_id == user_id:
        return
    old = conv.owner_id
    if old:
        conv.last_owner_id = old
    conv.owner_id = user_id
    conv.assigned_at = utcnow() if user_id else None
    conv.skip_agent_id = None
    old_u = db.get(User, old) if old else None
    if user_id:
        u = db.get(User, user_id)
        if u:
            u.last_assigned_at = utcnow()
        sys_note(db, conv, f"{actor.name} " + ("đã nhận xử lý" if user_id == actor.id else f"phân công cho {u.name if u else '?'}"))
        how = "takeover" if user_id == actor.id else "transfer"
        sessions.on_assign(db, conv, u, how, actor)
        chatlog.event("conv.transfer", conv=conv, user=actor, how=how, from_agent=old_u.email if old_u else None,
                      to_agent=u.email if u else user_id)
    else:
        sys_note(db, conv, f"{actor.name} đưa tương tác về hàng đợi")
        chatlog.event("conv.requeue", conv=conv, user=actor, from_agent=old_u.email if old_u else None, reason="manual")


def requeue(db: Session, conv: Conversation, note: str, skip: int | None = None):
    old = db.get(User, conv.owner_id) if conv.owner_id else None
    chatlog.event("conv.requeue", conv=conv, from_agent=old.email if old else None, reason=note)
    if conv.owner_id:
        conv.last_owner_id = conv.owner_id
    conv.owner_id, conv.assigned_at, conv.skip_agent_id = None, None, skip
    sys_note(db, conv, note)


# ---------------------------------------------------------------- events
def on_inbound(db: Session, conv: Conversation, text: str | None, when: datetime, is_new: bool) -> str | None:
    """Called after a customer message is stored. Returns an auto-reply text to send, if any."""
    c = cfg(db)
    if conv.customer_id and not conv.vip:
        cu = db.get(Customer, conv.customer_id)
        conv.vip = bool(cu and cu.vip)
    if conv.status == "closed":
        conv.status = "open"
        sessions.open_new(db, conv, "customer", "customer_returned")
        sys_note(db, conv, "Khách nhắn lại — mở lại tương tác")
        if conv.owner_id and claim_mode(c):
            requeue(db, conv, "Chờ nhân viên tiếp nhận")
        elif conv.owner_id and c.get("routing_enabled") == "1":
            requeue(db, conv, "Đưa vào hàng đợi (ưu tiên nhân viên đã hỗ trợ trước đó)")
    else:
        sessions.ensure(db, conv, "customer", "new" if is_new else "customer_message")
    if not conv.waiting_since:
        conv.waiting_since = when
    set_sla(conv, c)
    if is_new or (not conv.team_id and not conv.skill):
        apply_rules(db, conv, text)
    reply = None
    if not in_business_hours(c):
        last = conv.after_hours_replied_at
        if c.get("bh_message") and (not last or utcnow() - last > timedelta(hours=12)):
            conv.after_hours_replied_at = utcnow()
            reply = c["bh_message"]
    if conv.owner_id is None and may_dispatch(c):
        agent = pick_agent(db, conv, c=c)
        if agent:
            why = "nhân viên đã hỗ trợ trước đó" if agent.id == conv.last_owner_id and c.get("routing_last_agent") == "1" \
                else STRATEGIES.get(c.get("routing_strategy"), "")
            assign(db, conv, agent, f"Tự động phân bổ cho {agent.name} ({why.lower()})")
    return reply


def on_agent_reply(db: Session, conv: Conversation, user: User):
    now = utcnow()
    conv.waiting_since = conv.sla_due_at = None
    conv.first_response_at = conv.first_response_at or now
    conv.skip_agent_id = None
    user.last_reply_at = now
    if conv.status == "closed":
        conv.status = "open"
        sessions.open_new(db, conv, "agent", "agent_reply", user)
    if conv.owner_id is None:
        conv.owner_id, conv.assigned_at = user.id, now
        user.last_assigned_at = now
        sessions.on_assign(db, conv, user, "reply")


def close(db: Session, conv: Conversation, user: User):
    conv.status = "closed"
    conv.waiting_since = conv.sla_due_at = None
    if conv.owner_id:
        conv.last_owner_id = conv.owner_id
    sys_note(db, conv, f"{user.name} đã đóng tương tác")
    sessions.close(db, conv, user, "agent")


def dispatch(db: Session, c: dict | None = None) -> int:
    c = c or cfg(db)
    if not may_dispatch(c):
        return 0
    now = utcnow()
    queue = list(db.scalars(select(Conversation).where(Conversation.status == "open", Conversation.owner_id.is_(None))))
    queue.sort(key=lambda x: queue_key(x, c, now))
    n = 0
    for conv in queue:
        agent = pick_agent(db, conv, c=c)
        if agent and assign(db, conv, agent, f"Tự động phân bổ từ hàng đợi cho {agent.name}"):
            n += 1
            db.flush()
    return n


def tick(db: Session) -> dict:
    """Periodic housekeeping, run by exactly one worker."""
    c = cfg(db)
    now = utcnow()
    out = {"offline": 0, "reassigned": 0, "closed": 0, "dispatched": 0}
    # 1. presence timeout
    limit = now - timedelta(minutes=_int(c, "presence_timeout") or 3)
    for u in db.scalars(select(User).where(User.presence != "offline", (User.presence_at.is_(None)) | (User.presence_at < limit))):
        set_presence(db, u, "offline", source="timeout")
        out["offline"] += 1
        if c.get("reassign_offline") == "1" and (c.get("routing_enabled") == "1" or claim_mode(c)):
            for conv in db.scalars(select(Conversation).where(Conversation.owner_id == u.id, Conversation.status == "open",
                                                              Conversation.waiting_since.is_not(None))):
                requeue(db, conv, f"{u.name} đã ngoại tuyến — đưa về hàng đợi", skip=u.id)
                out["reassigned"] += 1
    db.flush()
    # 2. auto reassignment when the agent doesn't respond in time
    mins = _int(c, "reassign_minutes")
    if mins and (c.get("routing_enabled") == "1" or claim_mode(c)):
        for conv in db.scalars(select(Conversation).where(Conversation.status == "open", Conversation.owner_id.is_not(None),
                                                          Conversation.waiting_since.is_not(None))):
            since = max(conv.waiting_since, conv.assigned_at or conv.waiting_since)
            if now - since < timedelta(minutes=mins):
                continue
            if claim_mode(c):
                old = db.get(User, conv.owner_id)
                requeue(db, conv, f"{old.name if old else '?'} quá {mins} phút chưa phản hồi — đưa về chờ tiếp nhận", skip=conv.owner_id)
                out["reassigned"] += 1
                continue
            agent = pick_agent(db, conv, exclude=conv.owner_id, prefer=0, c=c)
            if agent:
                old = db.get(User, conv.owner_id)
                conv.last_owner_id, conv.owner_id = conv.owner_id, None
                assign(db, conv, agent, f"Tự động chuyển từ {old.name if old else '?'} sang {agent.name} "
                                        f"do quá {mins} phút chưa phản hồi", how="auto_reassign")
                out["reassigned"] += 1
    # 3. auto close idle interactions
    hours = _int(c, "auto_close_hours")
    to_survey = []
    if hours:
        for conv in db.scalars(select(Conversation).where(Conversation.status == "open", Conversation.waiting_since.is_(None),
                                                          Conversation.last_message_at < now - timedelta(hours=hours))):
            conv.status = "closed"
            if conv.owner_id:
                conv.last_owner_id = conv.owner_id
            sys_note(db, conv, f"Tự động đóng sau {hours} giờ không có tương tác")
            from . import cases  # lazy: cases imports routing
            sess = cases.auto_close_ticket(db, conv, hours)
            sessions.close(db, conv, None, "auto_idle")
            if sess and c.get("survey_on_auto_close") == "1" and c.get("survey_enabled") == "1":
                to_survey.append((conv.id, sess.id))
            out["closed"] += 1
    db.flush()
    out["dispatched"] = dispatch(db, c)
    db.commit()
    if to_survey:
        from . import cases
        from .db import ConversationSession
        for cid, sid in to_survey:
            try:
                cases.send_survey_msg(db, db.get(Conversation, cid), db.get(ConversationSession, sid), None)
            except Exception:
                logging.getLogger("crm.routing").exception("survey after auto close failed")
                db.rollback()
    return out


def stats(db: Session) -> dict:
    now = utcnow()
    c = cfg(db)
    open_q = select(func.count()).select_from(Conversation).where(Conversation.status == "open")
    today = (now + TZ_OFFSET).replace(hour=0, minute=0, second=0, microsecond=0) - TZ_OFFSET
    firsts = db.execute(select(Conversation.created_at, Conversation.first_response_at).where(
        Conversation.first_response_at.is_not(None), Conversation.first_response_at >= today)).all()
    avg = sum((b - a).total_seconds() for a, b in firsts if b >= a) / len(firsts) if firsts else None
    return {
        "queued": db.scalar(open_q.where(Conversation.owner_id.is_(None))) or 0,
        "open": db.scalar(open_q) or 0,
        "waiting": db.scalar(open_q.where(Conversation.waiting_since.is_not(None))) or 0,
        "overdue": db.scalar(open_q.where(Conversation.sla_due_at.is_not(None), Conversation.sla_due_at < now)) or 0,
        "avg_first_response_sec": round(avg) if avg is not None else None,
        "in_business_hours": in_business_hours(c),
        "routing_enabled": c.get("routing_enabled") == "1",
        "claim_mode": claim_mode(c),
    }


def tzinfo_note() -> str:
    return datetime.now(timezone.utc).astimezone(timezone(TZ_OFFSET)).strftime("%H:%M")
