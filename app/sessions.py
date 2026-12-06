"""Phiên hội thoại (support session): từ lúc tương tác được mở (khách nhắn mới / nhắn lại, hoặc nhân viên
chủ động mở lại) cho tới khi đóng. Mỗi phiên có mã dạng C<id hội thoại>-S<số thứ tự>, ví dụ C12-S3 — mã này
xuất hiện trong giao diện và trong mọi dòng log nên tra soát rất nhanh."""
from datetime import datetime

from sqlalchemy import func, select
from sqlalchemy.orm import Session

from . import chatlog
from .db import Conversation, ConversationSession, User


def current(db: Session, conv: Conversation) -> ConversationSession | None:
    if not conv.session_id:
        return None
    s = db.get(ConversationSession, conv.session_id)
    return s if s and s.closed_at is None else None


def open_new(db: Session, conv: Conversation, by: str, reason: str, user: User | None = None) -> ConversationSession:
    db.flush()
    seq = (db.scalar(select(func.max(ConversationSession.seq)).where(ConversationSession.conversation_id == conv.id)) or 0) + 1
    s = ConversationSession(conversation_id=conv.id, seq=seq, code=f"C{conv.id}-S{seq}", channel=conv.channel,
                            opened_at=datetime.utcnow(), opened_by=by,
                            agent_id=conv.owner_id, claimed_at=datetime.utcnow() if conv.owner_id else None)
    db.add(s)
    db.flush()
    conv.session_id = s.id
    chatlog.event("session.open", conv=conv, sess=s, user=user, by=by, reason=reason, seq=seq,
                  owner=conv.owner_id)
    return s


def ensure(db: Session, conv: Conversation, by: str, reason: str, user: User | None = None) -> ConversationSession:
    return current(db, conv) or open_new(db, conv, by, reason, user)


def on_assign(db: Session, conv: Conversation, agent: User | None, how: str, actor: User | None = None):
    """Called whenever the owner changes. how: claim | auto | transfer | takeover | requeue."""
    s = current(db, conv)
    if s is None:
        return
    if agent is not None:
        if s.agent_id and s.agent_id != agent.id:
            s.transfers = (s.transfers or 0) + 1
        s.agent_id = agent.id
        s.claimed_at = s.claimed_at or datetime.utcnow()


def on_message(db: Session, conv: Conversation, direction: str, user: User | None = None):
    s = current(db, conv)
    if s is None:
        s = open_new(db, conv, "agent" if direction == "out" else "customer",
                     "agent_message" if direction == "out" else "customer_message", user)
    if direction == "in":
        s.msgs_in = (s.msgs_in or 0) + 1
    elif direction == "out":
        s.msgs_out = (s.msgs_out or 0) + 1
        if user is not None:
            s.first_response_at = s.first_response_at or datetime.utcnow()
    return s


def close(db: Session, conv: Conversation, user: User | None, reason: str):
    s = current(db, conv)
    if s is None:
        return
    now = datetime.utcnow()
    s.closed_at, s.closed_by_id, s.close_reason = now, user.id if user else None, reason
    agent = db.get(User, s.agent_id) if s.agent_id else None
    chatlog.event("session.close", conv=conv, sess=s, user=user, reason=reason,
                  handled_by=agent.email if agent else None,
                  duration_sec=int((now - s.opened_at).total_seconds()),
                  wait_to_claim_sec=int((s.claimed_at - s.opened_at).total_seconds()) if s.claimed_at else None,
                  first_response_sec=int((s.first_response_at - s.opened_at).total_seconds()) if s.first_response_at else None,
                  msgs_in=s.msgs_in, msgs_out=s.msgs_out, transfers=s.transfers)


def as_dict(s: ConversationSession, names: dict) -> dict:
    end = s.closed_at or datetime.utcnow()
    return {"id": s.id, "code": s.code, "seq": s.seq, "conversation_id": s.conversation_id, "channel": s.channel,
            "opened_at": s.opened_at, "opened_by": s.opened_by, "claimed_at": s.claimed_at,
            "first_response_at": s.first_response_at, "closed_at": s.closed_at, "close_reason": s.close_reason,
            "agent_id": s.agent_id, "agent_name": names.get(s.agent_id), "closed_by_name": names.get(s.closed_by_id),
            "msgs_in": s.msgs_in, "msgs_out": s.msgs_out, "transfers": s.transfers,
            "duration_sec": int((end - s.opened_at).total_seconds()),
            "first_response_sec": int((s.first_response_at - s.opened_at).total_seconds()) if s.first_response_at else None}
