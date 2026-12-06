import os
from datetime import datetime, date

import logging

from sqlalchemy import (Boolean, Date, DateTime, Float, ForeignKey, Integer,
                        String, Text, UniqueConstraint, create_engine, inspect, text)
from sqlalchemy.orm import (DeclarativeBase, Mapped, mapped_column,
                            sessionmaker)

DATABASE_URL = os.getenv("DATABASE_URL", "sqlite:///./data/crm.db")
if DATABASE_URL.startswith("sqlite"):
    os.makedirs("data", exist_ok=True)
    engine = create_engine(DATABASE_URL, connect_args={"check_same_thread": False, "timeout": 30})
else:
    engine = create_engine(DATABASE_URL, pool_pre_ping=True)

SessionLocal = sessionmaker(bind=engine, autoflush=False, expire_on_commit=False)


class Base(DeclarativeBase):
    pass


def now():
    return datetime.utcnow()


class User(Base):
    __tablename__ = "users"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    email: Mapped[str] = mapped_column(String(200), unique=True, index=True)
    name: Mapped[str] = mapped_column(String(200))
    password_hash: Mapped[str] = mapped_column(String(300))
    role: Mapped[str] = mapped_column(String(20), default="sales")  # admin | manager | leader | sales
    active: Mapped[bool] = mapped_column(Boolean, default=True)
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)
    # --- agent / routing profile
    accept_chats: Mapped[bool] = mapped_column(Boolean, default=True)  # receives routed interactions
    team_id: Mapped[int | None] = mapped_column(ForeignKey("teams.id", ondelete="SET NULL"))
    skills: Mapped[str | None] = mapped_column(String(400))  # comma separated, e.g. "zalo,bao-hanh,tieng-anh"
    max_chats: Mapped[int] = mapped_column(Integer, default=5)  # concurrent open conversations
    presence: Mapped[str] = mapped_column(String(10), default="offline")  # online | busy | offline
    presence_reason: Mapped[str | None] = mapped_column(String(120))  # why the agent is busy
    presence_since: Mapped[datetime | None] = mapped_column(DateTime)  # when the current status started
    presence_at: Mapped[datetime | None] = mapped_column(DateTime)  # last heartbeat
    last_assigned_at: Mapped[datetime | None] = mapped_column(DateTime)
    last_reply_at: Mapped[datetime | None] = mapped_column(DateTime)


class Customer(Base):
    __tablename__ = "customers"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    name: Mapped[str] = mapped_column(String(200), index=True)
    kind: Mapped[str] = mapped_column(String(20), default="person")  # person | company
    phone: Mapped[str | None] = mapped_column(String(50), index=True)
    email: Mapped[str | None] = mapped_column(String(200))
    company: Mapped[str | None] = mapped_column(String(200))
    address: Mapped[str | None] = mapped_column(String(400))
    source: Mapped[str | None] = mapped_column(String(100))
    tags: Mapped[str | None] = mapped_column(String(400))
    note: Mapped[str | None] = mapped_column(Text)
    owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)
    vip: Mapped[bool] = mapped_column(Boolean, default=False)


class Lead(Base):
    __tablename__ = "leads"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    name: Mapped[str] = mapped_column(String(200), index=True)
    phone: Mapped[str | None] = mapped_column(String(50), index=True)
    email: Mapped[str | None] = mapped_column(String(200))
    company: Mapped[str | None] = mapped_column(String(200))
    source: Mapped[str | None] = mapped_column(String(100))
    need: Mapped[str | None] = mapped_column(Text)
    status: Mapped[str] = mapped_column(String(20), default="new")  # new|contacted|qualified|lost|converted
    score: Mapped[int | None] = mapped_column(Integer)
    ai_reason: Mapped[str | None] = mapped_column(Text)
    owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class Deal(Base):
    __tablename__ = "deals"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    title: Mapped[str] = mapped_column(String(200))
    customer_id: Mapped[int | None] = mapped_column(ForeignKey("customers.id", ondelete="SET NULL"))
    value: Mapped[float] = mapped_column(Float, default=0)
    stage: Mapped[str] = mapped_column(String(20), default="prospect")  # prospect|proposal|negotiation|won|lost
    close_date: Mapped[date | None] = mapped_column(Date)
    note: Mapped[str | None] = mapped_column(Text)
    owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)
    updated_at: Mapped[datetime] = mapped_column(DateTime, default=now, onupdate=now)


class Task(Base):
    __tablename__ = "tasks"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    title: Mapped[str] = mapped_column(String(300))
    due_date: Mapped[date | None] = mapped_column(Date)
    priority: Mapped[str] = mapped_column(String(10), default="normal")  # low|normal|high
    done: Mapped[bool] = mapped_column(Boolean, default=False)
    related_type: Mapped[str | None] = mapped_column(String(20))  # customer|lead|deal
    related_id: Mapped[int | None] = mapped_column(Integer)
    owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class Activity(Base):
    __tablename__ = "activities"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    kind: Mapped[str] = mapped_column(String(20), default="note")  # note|call|email|meeting|system
    content: Mapped[str] = mapped_column(Text)
    related_type: Mapped[str] = mapped_column(String(20), index=True)
    related_id: Mapped[int] = mapped_column(Integer, index=True)
    user_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class Setting(Base):
    __tablename__ = "settings"
    key: Mapped[str] = mapped_column(String(100), primary_key=True)
    value: Mapped[str | None] = mapped_column(Text)


class Conversation(Base):
    __tablename__ = "conversations"
    __table_args__ = (UniqueConstraint("channel", "external_user_id"),)
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    channel: Mapped[str] = mapped_column(String(20))  # zalo|messenger|whatsapp|email|sms|web|app
    external_user_id: Mapped[str] = mapped_column(String(100))
    name: Mapped[str | None] = mapped_column(String(200))
    avatar: Mapped[str | None] = mapped_column(String(600))
    customer_id: Mapped[int | None] = mapped_column(ForeignKey("customers.id", ondelete="SET NULL"))
    lead_id: Mapped[int | None] = mapped_column(ForeignKey("leads.id", ondelete="SET NULL"))
    owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    last_text: Mapped[str | None] = mapped_column(String(300))
    last_message_at: Mapped[datetime] = mapped_column(DateTime, default=now, index=True)
    unread: Mapped[int] = mapped_column(Integer, default=0)
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)
    # --- routing / workflow
    status: Mapped[str] = mapped_column(String(10), default="open", index=True)  # open | closed
    priority: Mapped[int] = mapped_column(Integer, default=1)  # 0 thấp, 1 bình thường, 2 cao, 3 khẩn cấp
    vip: Mapped[bool] = mapped_column(Boolean, default=False)
    team_id: Mapped[int | None] = mapped_column(ForeignKey("teams.id", ondelete="SET NULL"))
    skill: Mapped[str | None] = mapped_column(String(100))
    tags: Mapped[str | None] = mapped_column(String(400))
    assigned_at: Mapped[datetime | None] = mapped_column(DateTime)
    last_owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))  # for last-agent routing
    skip_agent_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))  # agent it was taken from
    waiting_since: Mapped[datetime | None] = mapped_column(DateTime, index=True)  # customer waiting for reply
    sla_due_at: Mapped[datetime | None] = mapped_column(DateTime)
    first_response_at: Mapped[datetime | None] = mapped_column(DateTime)
    after_hours_replied_at: Mapped[datetime | None] = mapped_column(DateTime)
    subject: Mapped[str | None] = mapped_column(String(300))  # email thread subject
    contact: Mapped[str | None] = mapped_column(String(300))  # phone / email captured from the customer
    session_id: Mapped[int | None] = mapped_column(Integer, index=True)  # current ConversationSession


class Message(Base):
    __tablename__ = "messages"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    conversation_id: Mapped[int] = mapped_column(ForeignKey("conversations.id", ondelete="CASCADE"), index=True)
    direction: Mapped[str] = mapped_column(String(4))  # in | out | note (internal) | sys
    text: Mapped[str | None] = mapped_column(Text)
    attachments: Mapped[str | None] = mapped_column(Text)  # JSON list [{type,url}]
    external_id: Mapped[str | None] = mapped_column(String(200), index=True)
    sender_user_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    status: Mapped[str] = mapped_column(String(10), default="ok")  # ok | failed
    error: Mapped[str | None] = mapped_column(String(500))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)
    session_id: Mapped[int | None] = mapped_column(Integer, index=True)


class FbPost(Base):
    """A post published by the connected Facebook Page."""
    __tablename__ = "fb_posts"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    fb_id: Mapped[str] = mapped_column(String(100), unique=True, index=True)
    message: Mapped[str | None] = mapped_column(Text)
    picture: Mapped[str | None] = mapped_column(String(1000))
    permalink: Mapped[str | None] = mapped_column(String(500))
    created_time: Mapped[datetime] = mapped_column(DateTime, default=now, index=True)
    owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"))  # staff handling this post's comments
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class FbComment(Base):
    """A comment (or reply) on a Page post. Replies sent from the CRM are stored with is_page=True."""
    __tablename__ = "fb_comments"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    fb_id: Mapped[str] = mapped_column(String(100), unique=True, index=True)
    post_id: Mapped[int] = mapped_column(ForeignKey("fb_posts.id", ondelete="CASCADE"), index=True)
    parent_fb_id: Mapped[str | None] = mapped_column(String(100), index=True)  # None = top-level comment
    from_id: Mapped[str | None] = mapped_column(String(100))
    from_name: Mapped[str | None] = mapped_column(String(200))
    message: Mapped[str | None] = mapped_column(Text)
    attachment: Mapped[str | None] = mapped_column(String(1000))
    created_time: Mapped[datetime] = mapped_column(DateTime, default=now, index=True)
    is_page: Mapped[bool] = mapped_column(Boolean, default=False)
    status: Mapped[str] = mapped_column(String(10), default="new", index=True)  # new|replied|done|hidden|removed
    assignee_id: Mapped[int | None] = mapped_column(ForeignKey("users.id"), index=True)
    replied_by: Mapped[int | None] = mapped_column(ForeignKey("users.id"))
    replied_at: Mapped[datetime | None] = mapped_column(DateTime)
    lead_id: Mapped[int | None] = mapped_column(ForeignKey("leads.id", ondelete="SET NULL"))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class Team(Base):
    """A group of agents. Interactions routed to a team overflow to `overflow_team_id` when it is full."""
    __tablename__ = "teams"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    name: Mapped[str] = mapped_column(String(200))
    description: Mapped[str | None] = mapped_column(String(400))
    overflow_team_id: Mapped[int | None] = mapped_column(Integer)
    overflow_minutes: Mapped[int] = mapped_column(Integer, default=0)  # 0 = overflow as soon as team is full
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class RoutingRule(Base):
    """First matching rule (by position) sets team / skill / priority of a new interaction."""
    __tablename__ = "routing_rules"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    name: Mapped[str] = mapped_column(String(200))
    position: Mapped[int] = mapped_column(Integer, default=0)
    active: Mapped[bool] = mapped_column(Boolean, default=True)
    channel: Mapped[str | None] = mapped_column(String(20))  # empty = any
    keywords: Mapped[str | None] = mapped_column(String(500))  # comma separated; empty = any
    vip_only: Mapped[bool] = mapped_column(Boolean, default=False)
    team_id: Mapped[int | None] = mapped_column(ForeignKey("teams.id", ondelete="SET NULL"))
    skill: Mapped[str | None] = mapped_column(String(100))
    priority: Mapped[int | None] = mapped_column(Integer)


class QuickReply(Base):
    __tablename__ = "quick_replies"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    shortcut: Mapped[str] = mapped_column(String(50), index=True)
    title: Mapped[str] = mapped_column(String(200))
    content: Mapped[str] = mapped_column(Text)
    owner_id: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="CASCADE"))  # None = dùng chung
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class InternalMessage(Base):
    """Agent-to-agent chat. room: 'all' | 'team:<id>' | 'dm:<a>:<b>' (a < b)."""
    __tablename__ = "internal_messages"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    room: Mapped[str] = mapped_column(String(50), index=True)
    user_id: Mapped[int] = mapped_column(ForeignKey("users.id", ondelete="CASCADE"))
    text: Mapped[str] = mapped_column(Text)
    conversation_id: Mapped[int | None] = mapped_column(Integer)  # optional link to a customer conversation
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class InternalRead(Base):
    __tablename__ = "internal_reads"
    user_id: Mapped[int] = mapped_column(ForeignKey("users.id", ondelete="CASCADE"), primary_key=True)
    room: Mapped[str] = mapped_column(String(50), primary_key=True)
    last_id: Mapped[int] = mapped_column(Integer, default=0)


class ConversationSession(Base):
    """One support session: from the moment a conversation (re)opens until it is closed."""
    __tablename__ = "conversation_sessions"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    conversation_id: Mapped[int] = mapped_column(ForeignKey("conversations.id", ondelete="CASCADE"), index=True)
    seq: Mapped[int] = mapped_column(Integer, default=1)
    code: Mapped[str] = mapped_column(String(40), index=True)  # e.g. C12-S3 — the id written in the log files
    channel: Mapped[str] = mapped_column(String(20))
    opened_at: Mapped[datetime] = mapped_column(DateTime, default=now, index=True)
    opened_by: Mapped[str] = mapped_column(String(20), default="customer")  # customer | agent
    agent_id: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="SET NULL"), index=True)
    claimed_at: Mapped[datetime | None] = mapped_column(DateTime)
    first_response_at: Mapped[datetime | None] = mapped_column(DateTime)
    closed_at: Mapped[datetime | None] = mapped_column(DateTime, index=True)
    closed_by_id: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="SET NULL"))
    close_reason: Mapped[str | None] = mapped_column(String(40))  # agent | auto_idle
    msgs_in: Mapped[int] = mapped_column(Integer, default=0)
    msgs_out: Mapped[int] = mapped_column(Integer, default=0)
    transfers: Mapped[int] = mapped_column(Integer, default=0)


class PresenceLog(Base):
    """Agent status history (Sẵn sàng / Bận / Ngoại tuyến) for supervision."""
    __tablename__ = "presence_logs"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    user_id: Mapped[int] = mapped_column(ForeignKey("users.id", ondelete="CASCADE"), index=True)
    status: Mapped[str] = mapped_column(String(10))
    reason: Mapped[str | None] = mapped_column(String(120))
    started_at: Mapped[datetime] = mapped_column(DateTime, default=now, index=True)
    ended_at: Mapped[datetime | None] = mapped_column(DateTime, index=True)
    source: Mapped[str | None] = mapped_column(String(20))  # user | timeout | supervisor | login


class Upload(Base):
    """A stored file (sent by an agent or received from a customer). Served at /files/<token>/<name>."""
    __tablename__ = "uploads"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    token: Mapped[str] = mapped_column(String(40), unique=True, index=True)
    name: Mapped[str] = mapped_column(String(255))
    mime: Mapped[str] = mapped_column(String(120))
    kind: Mapped[str] = mapped_column(String(10))  # image | video | audio | text | file
    size: Mapped[int] = mapped_column(Integer, default=0)
    path: Mapped[str] = mapped_column(String(500))  # relative to the upload dir
    sha256: Mapped[str | None] = mapped_column(String(64))
    source: Mapped[str] = mapped_column(String(10), default="agent")  # agent | customer
    uploaded_by: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="SET NULL"))
    conversation_id: Mapped[int | None] = mapped_column(Integer, index=True)
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now)


class CaseTicket(Base):
    """Phiếu hỗ trợ: exactly one per support session (case), written when the case is closed."""
    __tablename__ = "case_tickets"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    code: Mapped[str | None] = mapped_column(String(30), unique=True, index=True)  # PH-261206-00012
    session_id: Mapped[int] = mapped_column(ForeignKey("conversation_sessions.id", ondelete="CASCADE"), unique=True)
    conversation_id: Mapped[int] = mapped_column(ForeignKey("conversations.id", ondelete="CASCADE"), index=True)
    channel: Mapped[str] = mapped_column(String(20), index=True)
    agent_id: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="SET NULL"), index=True)
    category: Mapped[str | None] = mapped_column(String(60))
    result: Mapped[str] = mapped_column(String(20), default="resolved")  # resolved|unresolved|follow_up|escalated|auto
    note: Mapped[str | None] = mapped_column(Text)
    created_by: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="SET NULL"))
    created_at: Mapped[datetime] = mapped_column(DateTime, default=now, index=True)
    updated_at: Mapped[datetime | None] = mapped_column(DateTime)
    updated_by: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="SET NULL"))


class Survey(Base):
    """Khảo sát mức độ hài lòng (CSAT 1–5) of one support session."""
    __tablename__ = "surveys"
    id: Mapped[int] = mapped_column(Integer, primary_key=True)
    token: Mapped[str] = mapped_column(String(40), unique=True, index=True)
    session_id: Mapped[int] = mapped_column(ForeignKey("conversation_sessions.id", ondelete="CASCADE"), unique=True)
    conversation_id: Mapped[int] = mapped_column(ForeignKey("conversations.id", ondelete="CASCADE"), index=True)
    channel: Mapped[str] = mapped_column(String(20))
    agent_id: Mapped[int | None] = mapped_column(ForeignKey("users.id", ondelete="SET NULL"), index=True)
    sent_at: Mapped[datetime] = mapped_column(DateTime, default=now, index=True)
    send_status: Mapped[str] = mapped_column(String(10), default="ok")  # ok | failed
    send_error: Mapped[str | None] = mapped_column(String(500))
    score: Mapped[int | None] = mapped_column(Integer)  # 1..5
    comment: Mapped[str | None] = mapped_column(Text)
    answered_at: Mapped[datetime | None] = mapped_column(DateTime, index=True)
    answered_via: Mapped[str | None] = mapped_column(String(10))  # link | reply | widget


def _migrate():
    """create_all() never alters existing tables: add any new column so upgrades keep old data."""
    insp = inspect(engine)
    log = logging.getLogger("crm.db")
    for table in Base.metadata.sorted_tables:
        if not insp.has_table(table.name):
            continue
        cols = {c["name"]: c for c in insp.get_columns(table.name)}
        have = set(cols)
        for col in table.columns:
            if col.name in have:
                old_len = getattr(cols[col.name]["type"], "length", None)
                new_len = getattr(col.type, "length", None)
                if engine.dialect.name != "sqlite" and old_len and new_len and new_len > old_len:
                    with engine.begin() as conn:  # widen VARCHAR (SQLite does not enforce lengths)
                        conn.execute(text(f"ALTER TABLE {table.name} ALTER COLUMN {col.name} TYPE VARCHAR({new_len})"))
                continue
            ddl = f'ALTER TABLE {table.name} ADD COLUMN {col.name} {col.type.compile(engine.dialect)}'
            d = col.default.arg if col.default is not None and not callable(col.default.arg) else None
            if isinstance(d, bool):
                ddl += f" DEFAULT {'TRUE' if d else 'FALSE'}" if engine.dialect.name != "sqlite" else f" DEFAULT {int(d)}"
            elif isinstance(d, (int, float)):
                ddl += f" DEFAULT {d}"
            elif isinstance(d, str):
                ddl += " DEFAULT '" + d.replace("'", "''") + "'"
            try:
                with engine.begin() as conn:
                    conn.execute(text(ddl))
                log.warning("Nâng cấp CSDL: thêm cột %s.%s", table.name, col.name)
            except Exception as e:  # another worker added it first
                log.info("skip %s.%s: %s", table.name, col.name, e)


def init_db():
    Base.metadata.create_all(engine)
    _migrate()
    with engine.begin() as conn:  # "away" (Tạm vắng) became "busy" (Bận)
        conn.execute(text("UPDATE users SET presence = 'busy' WHERE presence = 'away'"))


def get_db():
    db = SessionLocal()
    try:
        yield db
    finally:
        db.close()
