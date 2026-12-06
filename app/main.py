import csv
import io
import json
import logging
import os
import secrets
import time
from datetime import date, datetime, timedelta

from fastapi import (APIRouter, Depends, FastAPI, File, Header, HTTPException,
                     Request, UploadFile)
from fastapi.responses import FileResponse, HTMLResponse, JSONResponse, PlainTextResponse, StreamingResponse
from fastapi.staticfiles import StaticFiles
from pydantic import ValidationError
from sqlalchemy import func, or_, select
from sqlalchemy.exc import IntegrityError, OperationalError
from sqlalchemy.orm import Session

from starlette.concurrency import run_in_threadpool

from . import ai, cases, channels, chatlog, fbposts, files, home, omni, realtime, reports, routing, sessions
from .auth import (create_token, current_user, hash_password, require_admin,
                   sees_all, verify_password)
from .db import (Activity, CaseTicket, Conversation, ConversationSession, Customer, Deal, Lead, Message,
                 SessionLocal, Survey, Task, Upload, User, get_db, init_db)
from .schemas import (ActivityIn, AskIn, CustomerIn, DealIn, EmailIn, LeadIn,
                      CloseIn, LoginIn, PasswordIn, PublicLeadIn, SendIn, SurveyIn, TaskIn, TicketIn,
                      UserIn)

log = logging.getLogger("crm")
app = FastAPI(title="OMINI-CRM", version="1.0.0")
api = APIRouter(prefix="/api")

MODELS = {"customer": Customer, "lead": Lead, "deal": Deal, "task": Task}


def to_dict(obj) -> dict:
    d = {c.name: getattr(obj, c.name) for c in obj.__table__.columns}
    d.pop("password_hash", None)
    return d


def user_names(db: Session) -> dict[int, str]:
    return {u.id: u.name for u in db.scalars(select(User))}


def log_activity(db: Session, rtype: str, rid: int, content: str, user: User | None, kind="system"):
    db.add(Activity(kind=kind, content=content, related_type=rtype, related_id=rid,
                    user_id=user.id if user else None))


def check_access(obj, user: User):
    if obj is None:
        raise HTTPException(404, "Không tìm thấy")
    if not sees_all(user) and getattr(obj, "owner_id", None) not in (None, user.id):
        raise HTTPException(403, "Bạn không có quyền với bản ghi này")


# ---------------------------------------------------------------- auth/users
@api.post("/auth/login")
def login(data: LoginIn, request: Request, db: Session = Depends(get_db)):
    user = db.scalar(select(User).where(User.email == data.email.lower().strip()))
    if not user or not user.active or not verify_password(data.password, user.password_hash):
        chatlog.agent_log.warning(chatlog._line("agent.login_failed", {"email": data.email.lower().strip()[:200],
                                                                         "ip": request.client.host if request.client else None}))
        raise HTTPException(401, "Sai email hoặc mật khẩu")
    chatlog.agent_event("agent.login", user, ip=request.client.host if request.client else None,
                        ua=(request.headers.get("user-agent") or "")[:120])
    return {"token": create_token(user), "user": to_dict(user)}


@api.get("/auth/me")
def me(user: User = Depends(current_user), db: Session = Depends(get_db)):
    return {**to_dict(user), "ai_enabled": ai.enabled(), "claim_mode": routing.claim_mode(routing.cfg(db))}


@api.post("/auth/password")
def change_password(data: PasswordIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    if not verify_password(data.old_password, user.password_hash):
        raise HTTPException(400, "Mật khẩu cũ không đúng")
    user.password_hash = hash_password(data.new_password)
    db.merge(user)
    db.commit()
    return {"ok": True}


@api.get("/users")
def list_users(user: User = Depends(current_user), db: Session = Depends(get_db)):
    return [to_dict(u) for u in db.scalars(select(User).order_by(User.id))]


@api.post("/users")
def create_user(data: UserIn, _: User = Depends(require_admin), db: Session = Depends(get_db)):
    if not data.password or len(data.password) < 6:
        raise HTTPException(400, "Mật khẩu tối thiểu 6 ký tự")
    email = data.email.lower().strip()
    if db.scalar(select(User).where(User.email == email)):
        raise HTTPException(400, "Email đã tồn tại")
    u = User(email=email, name=data.name, role=data.role, active=data.active,
             password_hash=hash_password(data.password), team_id=data.team_id, skills=data.skills,
             max_chats=data.max_chats or 5, accept_chats=True if data.accept_chats is None else data.accept_chats)
    db.add(u)
    db.commit()
    return to_dict(u)


@api.put("/users/{uid}")
def update_user(uid: int, data: UserIn, admin: User = Depends(require_admin), db: Session = Depends(get_db)):
    u = db.get(User, uid)
    if not u:
        raise HTTPException(404, "Không tìm thấy")
    if u.id == admin.id and (data.role != "admin" or not data.active):
        raise HTTPException(400, "Không thể tự hạ quyền hoặc khóa chính mình")
    u.email, u.name, u.role, u.active = data.email.lower().strip(), data.name, data.role, data.active
    u.team_id, u.skills = data.team_id, (data.skills or "").strip() or None
    if data.max_chats:
        u.max_chats = data.max_chats
    if data.accept_chats is not None:
        u.accept_chats = data.accept_chats
    if data.password:
        if len(data.password) < 6:
            raise HTTPException(400, "Mật khẩu tối thiểu 6 ký tự")
        u.password_hash = hash_password(data.password)
    db.commit()
    return to_dict(u)


# ---------------------------------------------------------------- generic CRUD
def register_crud(name: str, Model, Schema, search_cols: list, filter_cols: list):
    path = f"/{name}s"

    @api.get(path, name=f"list_{name}")
    def list_items(request: Request, q: str = "", page: int = 1, size: int = 50,
                   user: User = Depends(current_user), db: Session = Depends(get_db)):
        stmt = select(Model)
        if not sees_all(user):
            stmt = stmt.where(or_(Model.owner_id == user.id, Model.owner_id.is_(None)))
        if q:
            like = f"%{q}%"
            stmt = stmt.where(or_(*[getattr(Model, c).ilike(like) for c in search_cols]))
        for col in filter_cols + ["owner_id"]:
            val = request.query_params.get(col)
            if val not in (None, ""):
                column = getattr(Model, col)
                if col == "done":
                    val = val in ("1", "true")
                elif col.endswith("_id"):
                    val = int(val)
                stmt = stmt.where(column == val)
        total = db.scalar(select(func.count()).select_from(stmt.subquery()))
        size = max(1, min(size, 1000))
        rows = db.scalars(stmt.order_by(Model.id.desc()).offset((max(page, 1) - 1) * size).limit(size))
        names = user_names(db)
        items = []
        for r in rows:
            d = to_dict(r)
            d["owner_name"] = names.get(r.owner_id)
            items.append(d)
        if name == "deal":
            cust = {c.id: c.name for c in db.scalars(select(Customer).where(
                Customer.id.in_([i["customer_id"] for i in items if i["customer_id"]])))}
            for i in items:
                i["customer_name"] = cust.get(i["customer_id"])
        return {"items": items, "total": total, "page": page, "size": size}

    @api.get(path + "/{item_id}", name=f"get_{name}")
    def get_item(item_id: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
        obj = db.get(Model, item_id)
        check_access(obj, user)
        d = to_dict(obj)
        names = user_names(db)
        d["owner_name"] = names.get(obj.owner_id)
        if name in ("customer", "lead", "deal"):
            acts = db.scalars(select(Activity).where(Activity.related_type == name,
                                                     Activity.related_id == item_id)
                              .order_by(Activity.id.desc()).limit(200))
            d["activities"] = [{**to_dict(a), "user_name": names.get(a.user_id)} for a in acts]
            d["tasks"] = [to_dict(t) for t in db.scalars(select(Task).where(
                Task.related_type == name, Task.related_id == item_id).order_by(Task.done, Task.due_date))]
        if name in ("customer", "lead"):
            col = Conversation.customer_id if name == "customer" else Conversation.lead_id
            d["conversations"] = [{"id": c.id, "channel": c.channel, "name": c.name, "last_text": c.last_text}
                                  for c in db.scalars(select(Conversation).where(col == item_id))]
        if name == "customer":
            d["deals"] =[to_dict(x) for x in db.scalars(select(Deal).where(Deal.customer_id == item_id))]
        if name == "deal" and obj.customer_id:
            c = db.get(Customer, obj.customer_id)
            d["customer_name"] = c.name if c else None
        return d

    @api.post(path, name=f"create_{name}")
    def create_item(data: Schema, user: User = Depends(current_user), db: Session = Depends(get_db)):
        vals = data.model_dump()
        vals["owner_id"] = (vals.get("owner_id") if sees_all(user) else None) or user.id
        obj = Model(**vals)
        db.add(obj)
        db.flush()
        if name in ("customer", "lead", "deal"):
            log_activity(db, name, obj.id, f"{user.name} đã tạo bản ghi", user)
        db.commit()
        return to_dict(obj)

    @api.patch(path + "/{item_id}", name=f"update_{name}")
    def update_item(item_id: int, patch: dict, user: User = Depends(current_user), db: Session = Depends(get_db)):
        obj = db.get(Model, item_id)
        check_access(obj, user)
        current = {k: v for k, v in to_dict(obj).items() if k in Schema.model_fields}
        try:
            data = Schema(**{**current, **patch}).model_dump()
        except ValidationError as e:
            raise HTTPException(422, e.errors(include_url=False, include_context=False))
        if not sees_all(user):
            data["owner_id"] = obj.owner_id or user.id
        changes = []
        for k, v in data.items():
            if getattr(obj, k) != v:
                if k in ("status", "stage", "value", "owner_id"):
                    changes.append(f"{k}: {getattr(obj, k)} → {v}")
                setattr(obj, k, v)
        if changes and name in ("customer", "lead", "deal"):
            log_activity(db, name, obj.id, f"{user.name} cập nhật " + ", ".join(changes), user)
        db.commit()
        return to_dict(obj)

    @api.delete(path + "/{item_id}", name=f"delete_{name}")
    def delete_item(item_id: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
        obj = db.get(Model, item_id)
        check_access(obj, user)
        if name in ("customer", "lead", "deal"):
            db.query(Activity).filter(Activity.related_type == name, Activity.related_id == item_id).delete()
        db.delete(obj)
        db.commit()
        return {"ok": True}


register_crud("customer", Customer, CustomerIn, ["name", "phone", "email", "company", "tags"], ["kind", "source"])
register_crud("lead", Lead, LeadIn, ["name", "phone", "email", "company", "need"], ["status", "source"])
register_crud("deal", Deal, DealIn, ["title", "note"], ["stage", "customer_id"])
register_crud("task", Task, TaskIn, ["title"], ["done", "priority", "related_type", "related_id"])


# ---------------------------------------------------------------- activities
@api.post("/activities")
def add_activity(data: ActivityIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    check_access(db.get(MODELS[data.related_type], data.related_id), user)
    a = Activity(**data.model_dump(), user_id=user.id)
    db.add(a)
    db.commit()
    return {**to_dict(a), "user_name": user.name}


# ---------------------------------------------------------------- lead convert
@api.post("/leads/{lead_id}/convert")
def convert_lead(lead_id: int, create_deal: bool = True, deal_value: float = 0,
                 user: User = Depends(current_user), db: Session = Depends(get_db)):
    lead = db.get(Lead, lead_id)
    check_access(lead, user)
    if lead.status == "converted":
        raise HTTPException(400, "Lead đã được chuyển đổi")
    cust = Customer(name=lead.name, phone=lead.phone, email=lead.email, company=lead.company,
                    source=lead.source, note=lead.need, owner_id=lead.owner_id or user.id,
                    kind="company" if lead.company and lead.company == lead.name else "person")
    db.add(cust)
    db.flush()
    deal = None
    if create_deal:
        deal = Deal(title=f"Cơ hội - {lead.name}", customer_id=cust.id, value=deal_value,
                    owner_id=cust.owner_id, note=lead.need)
        db.add(deal)
        db.flush()
        log_activity(db, "deal", deal.id, f"Tạo từ khách tiềm năng #{lead.id}", user)
    lead.status = "converted"
    for conv in db.scalars(select(Conversation).where(Conversation.lead_id == lead.id)):
        conv.customer_id = cust.id
    log_activity(db, "lead", lead.id, f"{user.name} chuyển đổi thành khách hàng #{cust.id}", user)
    log_activity(db, "customer", cust.id, f"Chuyển đổi từ khách tiềm năng #{lead.id}", user)
    db.commit()
    return {"customer_id": cust.id, "deal_id": deal.id if deal else None}


# ---------------------------------------------------------------- dashboard
@api.get("/dashboard")
def dashboard(user: User = Depends(current_user), db: Session = Depends(get_db)):
    def scoped(Model):
        s = select(Model)
        return s if sees_all(user) else s.where(or_(Model.owner_id == user.id, Model.owner_id.is_(None)))

    def count(stmt):
        return db.scalar(select(func.count()).select_from(stmt.subquery())) or 0

    today = date.today()
    month_start = datetime(today.year, today.month, 1)
    deals = list(db.scalars(scoped(Deal)))
    leads = list(db.scalars(scoped(Lead)))
    by_stage = {}
    for d in deals:
        s = by_stage.setdefault(d.stage, {"count": 0, "value": 0})
        s["count"] += 1
        s["value"] += d.value or 0
    lead_status, lead_source = {}, {}
    for l in leads:
        lead_status[l.status] = lead_status.get(l.status, 0) + 1
        src = l.source or "Khác"
        lead_source[src] = lead_source.get(src, 0) + 1
    won_month = sum(d.value or 0 for d in deals if d.stage == "won" and d.updated_at and d.updated_at >= month_start)
    open_pipeline = sum(d.value or 0 for d in deals if d.stage not in ("won", "lost"))
    closed = [d for d in deals if d.stage in ("won", "lost")]
    win_rate = round(100 * sum(1 for d in closed if d.stage == "won") / len(closed)) if closed else 0

    # revenue last 6 months (won deals by updated_at)
    months = []
    for i in range(5, -1, -1):
        y, m = today.year, today.month - i
        while m <= 0:
            m += 12
            y -= 1
        months.append((y, m))
    revenue = [{"month": f"{m:02d}/{y}", "value": sum(d.value or 0 for d in deals if d.stage == "won"
                and d.updated_at and d.updated_at.year == y and d.updated_at.month == m)} for y, m in months]

    names = user_names(db)
    top = {}
    for d in deals:
        if d.stage == "won":
            top[d.owner_id] = top.get(d.owner_id, 0) + (d.value or 0)
    top_sales = sorted([{"name": names.get(k, "—"), "value": v} for k, v in top.items()],
                       key=lambda x: -x["value"])[:5]

    tasks_q = scoped(Task).where(Task.done.is_(False))
    upcoming = db.scalars(tasks_q.where(Task.due_date.is_not(None), Task.due_date <= today + timedelta(days=7))
                          .order_by(Task.due_date).limit(10))
    acts = db.scalars(select(Activity).order_by(Activity.id.desc()).limit(10)) if sees_all(user) else \
        db.scalars(select(Activity).where(Activity.user_id == user.id).order_by(Activity.id.desc()).limit(10))
    return {
        "customers": count(scoped(Customer)),
        "leads": len(leads),
        "new_leads_month": sum(1 for l in leads if l.created_at >= month_start),
        "open_deals": sum(1 for d in deals if d.stage not in ("won", "lost")),
        "open_pipeline": open_pipeline,
        "won_month": won_month,
        "win_rate": win_rate,
        "overdue_tasks": count(tasks_q.where(Task.due_date < today)),
        "by_stage": by_stage,
        "lead_status": lead_status,
        "lead_source": lead_source,
        "revenue": revenue,
        "top_sales": top_sales,
        "upcoming_tasks": [to_dict(t) for t in upcoming],
        "recent_activities": [{**to_dict(a), "user_name": names.get(a.user_id)} for a in acts],
    }


# ---------------------------------------------------------------- CSV import/export
CSV_FIELDS = {
    "customer": ["name", "kind", "phone", "email", "company", "address", "source", "tags", "note"],
    "lead": ["name", "phone", "email", "company", "source", "need", "status"],
}


@api.get("/export/{kind}")
def export_csv(kind: str, user: User = Depends(current_user), db: Session = Depends(get_db)):
    if kind not in CSV_FIELDS:
        raise HTTPException(404)
    Model = MODELS[kind]
    stmt = select(Model)
    if not sees_all(user):
        stmt = stmt.where(Model.owner_id == user.id)
    buf = io.StringIO()
    buf.write("﻿")  # BOM so Excel shows Vietnamese correctly
    w = csv.writer(buf)
    cols = ["id"] + CSV_FIELDS[kind] + ["created_at"]
    w.writerow(cols)
    for r in db.scalars(stmt):
        w.writerow([getattr(r, c) if getattr(r, c) is not None else "" for c in cols])
    buf.seek(0)
    return StreamingResponse(iter([buf.getvalue()]), media_type="text/csv; charset=utf-8",
                             headers={"Content-Disposition": f"attachment; filename={kind}s.csv"})


@api.post("/import/{kind}")
async def import_csv(kind: str, file: UploadFile = File(...), user: User = Depends(current_user),
                     db: Session = Depends(get_db)):
    if kind not in CSV_FIELDS:
        raise HTTPException(404)
    Schema = CustomerIn if kind == "customer" else LeadIn
    raw = (await file.read()).decode("utf-8-sig", errors="replace")
    reader = csv.DictReader(io.StringIO(raw))
    ok, errors = 0, []
    for i, row in enumerate(reader, start=2):
        vals = {k: (row.get(k) or "").strip() or None for k in CSV_FIELDS[kind]}
        vals = {k: v for k, v in vals.items() if v is not None}
        try:
            data = Schema(**vals).model_dump()
        except ValidationError as e:
            errors.append(f"Dòng {i}: {e.errors()[0]['loc'][0]} không hợp lệ")
            continue
        data["owner_id"] = user.id
        db.add(MODELS[kind](**data))
        ok += 1
    db.commit()
    return {"imported": ok, "errors": errors[:50]}


# ---------------------------------------------------------------- public lead capture
pick_owner = channels.pick_owner


@api.post("/public/leads")
def public_lead(data: PublicLeadIn, x_api_key: str = Header(""), db: Session = Depends(get_db)):
    key = os.getenv("PUBLIC_LEAD_KEY", "")
    if not key or not secrets.compare_digest(x_api_key, key):
        raise HTTPException(401, "API key không hợp lệ")
    lead = Lead(**data.model_dump(), owner_id=pick_owner(db))
    db.add(lead)
    db.flush()
    log_activity(db, "lead", lead.id, f"Khách tiềm năng mới từ nguồn {data.source}", None)
    db.commit()
    return {"id": lead.id}


# ---------------------------------------------------------------- AI
def ai_call(fn, *args):
    try:
        return fn(*args)
    except ai.AIError as e:
        raise HTTPException(400, str(e))


def context_for(rtype: str, rid: int, user: User, db: Session) -> dict:
    obj = db.get(MODELS[rtype], rid)
    check_access(obj, user)
    d = to_dict(obj)
    for k in ("owner_id", "ai_reason"):
        d.pop(k, None)
    acts = db.scalars(select(Activity).where(Activity.related_type == rtype, Activity.related_id == rid)
                      .order_by(Activity.id.desc()).limit(30))
    d["lich_su_tuong_tac"] = [{"loai": a.kind, "noi_dung": a.content, "luc": a.created_at} for a in acts]
    if rtype == "customer":
        d["co_hoi"] = [{"ten": x.title, "gia_tri": x.value, "giai_doan": x.stage}
                       for x in db.scalars(select(Deal).where(Deal.customer_id == rid))]
    if rtype == "deal" and obj.customer_id:
        c = db.get(Customer, obj.customer_id)
        if c:
            d["khach_hang"] = {"ten": c.name, "cong_ty": c.company, "email": c.email}
    return d


@api.post("/ai/score-lead/{lead_id}")
def ai_score(lead_id: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    ctx = context_for("lead", lead_id, user, db)
    res = ai_call(ai.score_lead, ctx)
    lead = db.get(Lead, lead_id)
    lead.score = res["score"]
    lead.ai_reason = f"{res['reason']}\nĐề xuất: {res['next_action']}"
    log_activity(db, "lead", lead_id, f"AI chấm điểm {res['score']}/100", user)
    db.commit()
    return res


@api.post("/ai/email/{rtype}/{rid}")
def ai_email(rtype: str, rid: int, data: EmailIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    if rtype not in ("customer", "lead", "deal"):
        raise HTTPException(404)
    return {"text": ai_call(ai.draft_email, context_for(rtype, rid, user, db), data.purpose)}


@api.post("/ai/summary/{rtype}/{rid}")
def ai_summary(rtype: str, rid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    if rtype not in ("customer", "lead", "deal"):
        raise HTTPException(404)
    return {"text": ai_call(ai.summarize, context_for(rtype, rid, user, db))}


@api.post("/ai/ask")
def ai_ask(data: AskIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    snap = dashboard(user, db)
    snap.pop("recent_activities", None)
    return {"text": ai_call(ai.ask_assistant, data.question, snap)}



# ---------------------------------------------------------------- omnichannel inbox
def conv_dict(c: Conversation, names: dict, teams: dict | None = None) -> dict:
    d = to_dict(c)
    d["owner_name"] = names.get(c.owner_id)
    d["last_owner_name"] = names.get(c.last_owner_id)
    if teams is not None:
        d["team_name"] = teams.get(c.team_id)
    return d


def team_names(db: Session) -> dict[int, str]:
    from .db import Team
    return {t.id: t.name for t in db.scalars(select(Team))}


def msg_dict(m: Message, names: dict) -> dict:
    d = to_dict(m)
    d["attachments"] = json.loads(m.attachments) if m.attachments else []
    d["sender_name"] = names.get(m.sender_user_id)
    return d


def is_claim(db: Session) -> bool:
    return routing.claim_mode(routing.cfg(db))


def get_conv(cid: int, user: User, db: Session) -> Conversation:
    c = db.get(Conversation, cid)
    if c is not None and c.status == "open" and is_claim(db):
        return c  # claim mode: every agent sees every open interaction (read-only unless they claim it)
    check_access(c, user)
    return c


def conv_scope(user: User, db: Session):
    s = select(Conversation)
    if not sees_all(user):
        if is_claim(db):  # own interactions + every open interaction
            s = s.where(or_(Conversation.owner_id == user.id, Conversation.status == "open"))
        else:  # own interactions + the shared queue
            s = s.where(or_(Conversation.owner_id == user.id,
                            (Conversation.owner_id.is_(None)) & (Conversation.status == "open")))
    return s


@api.get("/conversations")
def list_conversations(q: str = "", channel: str = "", unread: bool = False, mine: bool = False, view: str = "",
                       user: User = Depends(current_user), db: Session = Depends(get_db)):
    """view: mine | queue | waiting | overdue | open | closed | all"""
    s = conv_scope(user, db)
    if q:
        s = s.where(or_(Conversation.name.ilike(f"%{q}%"), Conversation.last_text.ilike(f"%{q}%"),
                        Conversation.contact.ilike(f"%{q}%"), Conversation.external_user_id.ilike(f"%{q}%")))
    if channel:
        s = s.where(Conversation.channel == channel)
    if unread:
        s = s.where(Conversation.unread > 0)
    if mine or view == "mine":
        s = s.where(Conversation.owner_id == user.id, Conversation.status == "open")
    elif view == "queue":
        s = s.where(Conversation.owner_id.is_(None), Conversation.status == "open")
    elif view == "waiting":
        s = s.where(Conversation.waiting_since.is_not(None), Conversation.status == "open")
    elif view == "overdue":
        s = s.where(Conversation.sla_due_at < datetime.utcnow(), Conversation.status == "open")
    elif view == "open":
        s = s.where(Conversation.status == "open")
    elif view == "closed":
        s = s.where(Conversation.status == "closed")
    names, teams = user_names(db), team_names(db)
    return [conv_dict(c, names, teams) for c in db.scalars(s.order_by(Conversation.last_message_at.desc()).limit(300))]


@api.get("/conversations/unread")
def unread_count(user: User = Depends(current_user), db: Session = Depends(get_db)):
    claim = is_claim(db)
    s = conv_scope(user, db).where(Conversation.unread > 0)
    if claim and not sees_all(user):  # others' interactions don't count as new for me
        s = s.where(or_(Conversation.owner_id.is_(None), Conversation.owner_id == user.id))
    base = select(func.count()).select_from(Conversation).where(Conversation.status == "open")
    # alerts: customers waiting for someone to pick them up, and new messages in my own interactions
    alerts = db.scalars(select(Conversation).where(
        Conversation.status == "open", Conversation.unread > 0,
        or_(Conversation.owner_id.is_(None), Conversation.owner_id == user.id))
        .order_by(Conversation.last_message_at.desc()).limit(10))
    return {"count": db.scalar(select(func.count()).select_from(s.subquery())) or 0,
            "mine": db.scalar(base.where(Conversation.owner_id == user.id)) or 0,
            "queue": db.scalar(base.where(Conversation.owner_id.is_(None))) or 0,
            "presence": user.presence, "claim_mode": claim,
            "alerts": [{"id": c.id, "name": c.name, "channel": c.channel, "text": c.last_text, "mine": c.owner_id == user.id,
                        "key": f"{c.id}:{c.last_message_at}"} for c in alerts]}


@api.get("/conversations/{cid}")
def get_conversation(cid: int, after: int = 0, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = get_conv(cid, user, db)
    names = user_names(db)
    msgs = db.scalars(select(Message).where(Message.conversation_id == cid, Message.id > after)
                      .order_by(Message.id.desc()).limit(500))
    if c.unread and (c.owner_id == user.id or (not is_claim(db) and (sees_all(user) or c.owner_id is None))):
        c.unread = 0
        db.commit()
    d = conv_dict(c, names, team_names(db))
    d["messages"] = [msg_dict(m, names) for m in reversed(list(msgs))]
    d["claim_mode"] = is_claim(db)
    from .db import ConversationSession
    ss = list(db.scalars(select(ConversationSession).where(ConversationSession.conversation_id == c.id)
                         .order_by(ConversationSession.id.desc()).limit(30)))
    tks = {t.session_id: t for t in db.scalars(select(CaseTicket).where(CaseTicket.session_id.in_([x.id for x in ss])))} if ss else {}
    svs = {v.session_id: v for v in db.scalars(select(Survey).where(Survey.session_id.in_([x.id for x in ss])))} if ss else {}
    d["sessions"] = [{**sessions.as_dict(x, names), "ticket": cases.ticket_dict(tks.get(x.id), names),
                      "survey": cases.survey_dict(svs.get(x.id))} for x in ss]
    cc = routing.cfg(db)
    d["close_options"] = {"categories": cases.categories(cc), "results": {k: v for k, v in cases.RESULTS.items() if k != "auto"},
                          "note_required": cc.get("ticket_note_required", "1") == "1",
                          "survey_enabled": cc.get("survey_enabled") == "1"}
    cur = next((x for x in ss if x.id == c.session_id), None)
    d["session_code"] = cur.code if cur else None
    if c.lead_id and (l := db.get(Lead, c.lead_id)):
        d["lead"] = {"id": l.id, "name": l.name, "status": l.status, "score": l.score}
    if c.customer_id and (cu := db.get(Customer, c.customer_id)):
        d["customer"] = {"id": cu.id, "name": cu.name, "phone": cu.phone, "email": cu.email, "vip": cu.vip}
    if after == 0:  # other interactions of the same person (interaction history across channels)
        conds = []
        if c.customer_id:
            conds.append(Conversation.customer_id == c.customer_id)
        if c.lead_id:
            conds.append(Conversation.lead_id == c.lead_id)
        if c.contact:
            conds.append(Conversation.contact == c.contact)
        d["related"] = [{"id": x.id, "channel": x.channel, "name": x.name, "status": x.status, "last_text": x.last_text,
                         "last_message_at": x.last_message_at, "owner_name": names.get(x.owner_id)}
                        for x in db.scalars(select(Conversation).where(or_(*conds), Conversation.id != c.id)
                                            .order_by(Conversation.last_message_at.desc()).limit(20))] if conds else []
    return d


@api.post("/conversations/{cid}/messages")
def send_message(cid: int, data: SendIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = get_conv(cid, user, db)
    blocked = None
    if is_claim(db):
        if c.owner_id is None:
            blocked = (409, "Hãy bấm «Nhận xử lý» trước khi trả lời khách")
        elif c.owner_id != user.id:
            blocked = (403, f"{user_names(db).get(c.owner_id, 'Nhân viên khác')} đang xử lý tương tác này")
    elif c.owner_id and c.owner_id != user.id and not sees_all(user):
        blocked = (403, "Tương tác này đã giao cho nhân viên khác")
    if blocked:
        chatlog.event("msg.blocked", conv=c, user=user, level=logging.WARNING, owner=c.owner_id, reason=blocked[1])
        raise HTTPException(*blocked)
    text = data.text.strip()
    ups = _my_uploads(db, data.attachments, user)
    if not text and not ups:
        raise HTTPException(400, "Nhập tin nhắn hoặc chọn tệp đính kèm")
    for up in ups:
        up.conversation_id = c.id
    atts = [files.att(up) for up in ups]
    m = Message(conversation_id=c.id, direction="out", text=text or None, sender_user_id=user.id,
                attachments=json.dumps(atts, ensure_ascii=False) if atts else None)
    t0 = time.monotonic()
    try:
        m.external_id = channels.send(db, c, text, ups)
    except (channels.ChannelError, Exception) as e:  # network errors included
        m.status, m.error = "failed", str(e)[:500]
    latency = int((time.monotonic() - t0) * 1000)
    db.add(m)
    if m.status != "failed":
        c.last_text, c.last_message_at = channels.preview(text, atts), datetime.utcnow()
        routing.on_agent_reply(db, c, user)
        sess = sessions.on_message(db, c, "out", user)
    else:
        sess = sessions.current(db, c)
    m.session_id = sess.id if sess else c.session_id
    chatlog.event("msg.out", conv=c, sess=sess, user=user, source="crm", status=m.status or "ok", error=m.error,
                  ext_msg=m.external_id, latency_ms=latency, len=len(text), text=chatlog.text_field(text),
                  files=",".join(f"{up.name}({up.size}B)" for up in ups) or None,
                  level=logging.ERROR if m.status == "failed" else logging.INFO)
    db.commit()
    return msg_dict(m, user_names(db))


@api.post("/conversations/{cid}/notes")
def add_note(cid: int, data: SendIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Internal note visible to agents only (never sent to the customer)."""
    c = get_conv(cid, user, db)
    if not data.text.strip():
        raise HTTPException(400, "Nhập nội dung ghi chú")
    m = Message(conversation_id=c.id, direction="note", text=data.text, sender_user_id=user.id, session_id=c.session_id)
    db.add(m)
    chatlog.event("note.add", conv=c, user=user, len=len(data.text), text=chatlog.text_field(data.text))
    db.commit()
    return msg_dict(m, user_names(db))


def _my_uploads(db: Session, ids: list[int], user: User) -> list[Upload]:
    ups = []
    for i in dict.fromkeys(ids or []):
        up = db.get(Upload, i)
        if not up or up.uploaded_by != user.id:
            raise HTTPException(400, "Tệp đính kèm không hợp lệ, hãy tải lên lại")
        ups.append(up)
    return ups


@api.post("/uploads")
async def upload_file(request: Request, file: UploadFile = File(...), user: User = Depends(current_user)):
    files.remember_base(str(request.base_url))
    data = await file.read(files.MAX_MB * 1024 * 1024 + 1)

    def work():
        db = SessionLocal()
        try:
            up = files.save(db, data, file.filename, file.content_type, user_id=user.id)
            db.commit()
            return {"id": up.id, **files.att(up)}
        finally:
            db.close()
    try:
        return await run_in_threadpool(work)
    except files.FileError as e:
        raise HTTPException(400, str(e))


def _can_close(c: Conversation, user: User, db: Session):
    if c.owner_id == user.id or sees_all(user):
        return
    if is_claim(db) or c.owner_id:
        raise HTTPException(403, "Chỉ người đang xử lý hoặc quản lý được đóng case")


@api.post("/conversations/{cid}/close")
def close_conversation(cid: int, data: CloseIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Close the case: write its (unique) support ticket, then send the satisfaction survey."""
    c = get_conv(cid, user, db)
    _can_close(c, user, db)
    try:
        t, sv = cases.close_case(db, c, user, category=data.category, result=data.result, note=data.note,
                                 send_survey=data.send_survey)
    except cases.CaseError as e:
        db.rollback()
        raise HTTPException(e.status, str(e))
    except IntegrityError:
        db.rollback()
        raise HTTPException(409, "Case này đã có phiếu hỗ trợ (vừa được lưu ở nơi khác)")
    names = user_names(db)
    return {"ticket": cases.ticket_dict(t, names), "survey": cases.survey_dict(sv),
            "conversation": conv_dict(c, names, team_names(db))}


@api.put("/tickets/{tid}")
def update_ticket(tid: int, data: TicketIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    t = db.get(CaseTicket, tid)
    if not t:
        raise HTTPException(404, "Không tìm thấy phiếu")
    if not (sees_all(user) or t.agent_id == user.id or t.created_by == user.id):
        raise HTTPException(403, "Bạn không sửa được phiếu này")
    if data.note is not None:
        if not data.note.strip() and routing.cfg(db).get("ticket_note_required", "1") == "1":
            raise HTTPException(400, "Ghi chú không được để trống")
        t.note = data.note.strip()
    if data.category is not None:
        t.category = data.category.strip()[:60] or None
    if data.result is not None and data.result in cases.RESULTS:
        t.result = data.result
    t.updated_at, t.updated_by = datetime.utcnow(), user.id
    conv = db.get(Conversation, t.conversation_id)
    chatlog.event("ticket.update", conv=conv, sess=db.get(ConversationSession, t.session_id), user=user, ticket=t.code,
                  category=t.category, result=t.result, note=chatlog.text_field(t.note))
    db.commit()
    return cases.ticket_dict(t, user_names(db))


@api.post("/conversations/{cid}/survey")
def resend_survey(cid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Send the survey for the last closed case (if it was not sent at close time)."""
    c = get_conv(cid, user, db)
    _can_close(c, user, db)
    sess = db.scalar(select(ConversationSession).where(ConversationSession.conversation_id == c.id,
                                                       ConversationSession.closed_at.is_not(None))
                     .order_by(ConversationSession.id.desc()))
    if not sess:
        raise HTTPException(400, "Chưa có case nào đã đóng")
    sv = cases.send_survey_msg(db, c, sess, user)
    if not sv:
        raise HTTPException(409, f"Case {sess.code} đã gửi khảo sát")
    return cases.survey_dict(sv)


@api.post("/survey/{token}")
def survey_answer(token: str, data: SurveyIn, db: Session = Depends(get_db)):
    try:
        sv = cases.answer(db, token, data.score, data.comment, "link")
    except cases.CaseError as e:
        raise HTTPException(e.status, str(e))
    return {"ok": True, "score": sv.score}


@api.get("/survey/{token}")
def survey_info(token: str, db: Session = Depends(get_db)):
    sv = db.scalar(select(Survey).where(Survey.token == token))
    if not sv:
        raise HTTPException(404, "Không tìm thấy khảo sát")
    agent = db.get(User, sv.agent_id) if sv.agent_id else None
    cfg = channels.get_settings(db)
    return {"agent": agent.name if agent else None, "score": sv.score, "comment": sv.comment,
            "brand": cfg.get("livechat_title") or "OMINI-CRM", "color": cfg.get("livechat_color") or "#4f46e5"}


@api.post("/conversations/{cid}/claim")
def claim(cid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = get_conv(cid, user, db)
    if c.owner_id == user.id and c.status == "open":
        return conv_dict(c, user_names(db), team_names(db))
    if c.owner_id and c.status == "open":
        chatlog.event("conv.claim_conflict", conv=c, user=user, level=logging.WARNING, owner=c.owner_id)
        raise HTTPException(409, f"{user_names(db).get(c.owner_id, 'Nhân viên khác')} đã nhận xử lý tương tác này")
    if c.status == "closed":
        c.status = "open"
        if c.owner_id:
            c.last_owner_id, c.owner_id = c.owner_id, None
        sessions.open_new(db, c, "agent", "agent_claim_closed", user)
    else:
        sessions.ensure(db, c, "customer", "claim")
    if not routing.assign(db, c, user, f"{user.name} đã nhận xử lý", how="claim"):  # someone else was faster
        db.rollback()
        c = db.get(Conversation, cid)
        chatlog.event("conv.claim_conflict", conv=c, user=user, level=logging.WARNING, owner=c.owner_id, race=True)
        raise HTTPException(409, f"{user_names(db).get(c.owner_id, 'Nhân viên khác')} vừa nhận xử lý tương tác này")
    c.skip_agent_id = None
    if c.unread:
        c.unread = 0
    db.commit()
    return conv_dict(c, user_names(db), team_names(db))


@api.patch("/conversations/{cid}")
def update_conversation(cid: int, patch: dict, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = get_conv(cid, user, db)
    mine = c.owner_id == user.id
    if "owner_id" in patch:  # manual assignment; agents may transfer their own interactions
        if not (sees_all(user) or mine):
            raise HTTPException(403, "Chỉ quản lý hoặc người đang xử lý được chuyển tương tác")
        target = int(patch["owner_id"]) if patch["owner_id"] else None
        if target and not db.get(User, target):
            raise HTTPException(400, "Nhân viên không tồn tại")
        routing.set_owner(db, c, target, user)
        if target is None:
            c.skip_agent_id = user.id if mine else None
    if "team_id" in patch:
        c.team_id = int(patch["team_id"]) if patch["team_id"] else None
        tn = team_names(db).get(c.team_id, "không nhóm")
        routing.sys_note(db, c, f"{user.name} chuyển sang nhóm {tn}")
        if patch.get("requeue") and c.owner_id:
            routing.requeue(db, c, "Đưa về hàng đợi để phân bổ trong nhóm mới")
    if "priority" in patch:
        c.priority = max(0, min(3, int(patch["priority"])))
    if "vip" in patch:
        c.vip = bool(patch["vip"])
        routing.set_sla(c, routing.cfg(db))
    if "skill" in patch:
        c.skill = (patch["skill"] or "").strip() or None
    if "tags" in patch:
        c.tags = (patch["tags"] or "").strip()[:400] or None
    if "status" in patch:
        if patch["status"] == "closed":
            _can_close(c, user, db)
            try:
                cases.close_case(db, c, user, category=patch.get("category"), result=patch.get("result"),
                                 note=patch.get("note"), send_survey=patch.get("send_survey"))
            except cases.CaseError as e:
                db.rollback()
                raise HTTPException(e.status, str(e))
        elif patch["status"] == "open" and c.status == "closed":
            c.status = "open"
            sessions.open_new(db, c, "agent", "agent_reopen", user)
            routing.sys_note(db, c, f"{user.name} mở lại tương tác")
    if "name" in patch and patch["name"]:
        c.name = str(patch["name"])[:200]
    for key, Model in (("customer_id", Customer), ("lead_id", Lead)):
        if key in patch:
            v = patch[key]
            if v:
                check_access(db.get(Model, int(v)), user)
            setattr(c, key, int(v) if v else None)
    db.commit()
    if c.owner_id is None:
        routing.dispatch(db)
        db.commit()
    return conv_dict(c, user_names(db), team_names(db))


@api.post("/conversations/{cid}/lead")
def conversation_to_lead(cid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = get_conv(cid, user, db)
    if c.lead_id:
        raise HTTPException(400, "Hội thoại đã gắn với khách tiềm năng")
    first = db.scalar(select(Message).where(Message.conversation_id == cid, Message.direction == "in")
                      .order_by(Message.id))
    lead = Lead(name=c.name or "Khách nhắn tin", source=channels.CHANNEL_LABEL[c.channel],
                need=first.text if first else None, owner_id=c.owner_id or user.id)
    db.add(lead)
    db.flush()
    c.lead_id = lead.id
    log_activity(db, "lead", lead.id, f"{user.name} tạo khách tiềm năng từ hội thoại {channels.CHANNEL_LABEL[c.channel]}", user)
    db.commit()
    return {"lead_id": lead.id}


@api.post("/ai/reply/{cid}")
def ai_reply(cid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = get_conv(cid, user, db)
    msgs = list(db.scalars(select(Message).where(Message.conversation_id == cid, Message.direction.in_(("in", "out")))
                           .order_by(Message.id.desc()).limit(30)))
    history = [{"tu": "khach" if m.direction == "in" else "nhan_vien", "noi_dung": m.text or "[đính kèm]"}
               for m in reversed(msgs)]
    return {"text": ai_call(ai.suggest_reply, {"khach": c.name, "kenh": c.channel, "hoi_thoai": history})}


# ---------------------------------------------------------------- channel settings (admin)
@api.get("/channels")
def get_channels(request: Request, _: User = Depends(require_admin), db: Session = Depends(get_db)):
    base = os.getenv("PUBLIC_URL") or str(request.base_url).rstrip("/")
    cfg = channels.get_settings(db)
    if not cfg.get("livechat_key"):
        channels.set_setting(db, "livechat_key", secrets.token_hex(10))
    if not cfg.get("sms_inbound_key"):
        channels.set_setting(db, "sms_inbound_key", secrets.token_hex(12))
    db.commit()
    cfg = channels.get_settings(db)
    return {**channels.public_view(cfg), "base_url": base,
            "zalo_webhook": f"{base}/api/webhooks/zalo", "messenger_webhook": f"{base}/api/webhooks/messenger",
            "whatsapp_webhook": f"{base}/api/webhooks/whatsapp", "sms_webhook": f"{base}/api/webhooks/sms",
            "sms_generic_webhook": f"{base}/api/webhooks/sms?key={cfg.get('sms_inbound_key')}"}


@api.put("/channels")
def save_channels(data: dict, _: User = Depends(require_admin), db: Session = Depends(get_db)):
    for k, v in data.items():
        if k in channels.SECRET_KEYS:
            if v and "••" not in str(v):  # masked value = unchanged
                channels.set_setting(db, k, str(v).strip())
                if k == "zalo_access_token":
                    channels.set_setting(db, "zalo_token_expires", None)
        elif k in channels.PUBLIC_KEYS:
            channels.set_setting(db, k, str(v).strip() if v is not None else None)
    for k in data.get("clear", []) or []:
        if k in channels.SECRET_KEYS:
            channels.set_setting(db, k, None)
    db.commit()
    return channels.public_view(channels.get_settings(db))


@api.post("/channels/{channel}/test")
def test_channel(channel: str, _: User = Depends(require_admin), db: Session = Depends(get_db)):
    if channel not in channels.TESTERS:
        raise HTTPException(404)
    try:
        return {"ok": True, "name": channels.TESTERS[channel](db)}
    except Exception as e:
        raise HTTPException(400, str(e))


@api.post("/channels/zalo/refresh")
def refresh_zalo(_: User = Depends(require_admin), db: Session = Depends(get_db)):
    try:
        channels.zalo_refresh(db)
    except channels.ChannelError as e:
        raise HTTPException(400, str(e))
    return {"ok": True}


# ---------------------------------------------------------------- webhooks (public)
@api.get("/webhooks/messenger")
def messenger_verify(request: Request, db: Session = Depends(get_db)):
    p = request.query_params
    token = channels.get_settings(db).get("fb_verify_token")
    if p.get("hub.mode") == "subscribe" and token and secrets.compare_digest(p.get("hub.verify_token", ""), token):
        return PlainTextResponse(p.get("hub.challenge", ""))
    raise HTTPException(403, "Verify token không khớp")


def _process(handler, body: dict):
    db = SessionLocal()
    t0 = time.monotonic()
    try:
        handler(db, body)
        realtime.poke()  # báo ngay cho trình duyệt đang mở CRM
        chatlog.webhook_event("webhook.processed", handler=handler.__name__, ms=int((time.monotonic() - t0) * 1000))
    except Exception as e:
        log.exception("webhook processing failed")
        chatlog.webhook_event("webhook.failed", logging.ERROR, handler=handler.__name__, error=f"{type(e).__name__}: {e}"[:300])
        db.rollback()
    finally:
        db.close()


@api.post("/webhooks/messenger")
async def messenger_webhook(request: Request):
    raw = await request.body()
    db = SessionLocal()
    try:
        secret = channels.get_settings(db).get("fb_app_secret")
    finally:
        db.close()
    if not secret or not channels.verify_messenger(raw, request.headers.get("x-hub-signature-256", ""), secret):
        raise HTTPException(403, "Chữ ký không hợp lệ")
    await run_in_threadpool(_process, channels.handle_messenger, json.loads(raw))
    return {"ok": True}


@api.post("/webhooks/zalo")
async def zalo_webhook(request: Request):
    raw = await request.body()
    db = SessionLocal()
    try:
        cfg = channels.get_settings(db)
    finally:
        db.close()
    if not (cfg.get("zalo_oa_secret_key") and cfg.get("zalo_app_id")) or not channels.verify_zalo(
            raw, request.headers.get("x-zevent-signature", ""), cfg["zalo_app_id"], cfg["zalo_oa_secret_key"]):
        raise HTTPException(403, "Chữ ký không hợp lệ")
    await run_in_threadpool(_process, channels.handle_zalo, json.loads(raw))
    return {"ok": True}

@api.get("/health")
def health():
    return {"ok": True}


app.include_router(api)
app.include_router(fbposts.router)
app.include_router(omni.router)


@app.middleware("http")
async def public_cors(request: Request, call_next):
    """The website chat widget and mobile apps call /api/livechat/* from other origins."""
    public = request.url.path.startswith(omni.PUBLIC_PREFIXES)
    if public and request.method == "OPTIONS":
        resp = PlainTextResponse("")
    else:
        resp = await call_next(request)
    if public:
        resp.headers["Access-Control-Allow-Origin"] = "*"
        resp.headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS"
        resp.headers["Access-Control-Allow-Headers"] = "Content-Type, X-App-Key"
        resp.headers["Access-Control-Max-Age"] = "86400"
    return resp


POLLS = ("/api/conversations/unread", "/api/livechat/messages", "/api/internal/unread", "/api/me/presence")


@app.middleware("http")
async def connection_and_access_log(request: Request, call_next):
    """connection/webhook.log: every platform webhook. service/access.log: writes, HTTP errors, slow requests."""
    p = request.url.path
    if not p.startswith("/api/"):
        return await call_next(request)
    t0 = time.monotonic()
    status, err = 500, None
    try:
        resp = await call_next(request)
        status = resp.status_code
        return resp
    except Exception as e:
        err = f"{type(e).__name__}: {e}"[:300]
        raise
    finally:
        ms = int((time.monotonic() - t0) * 1000)
        ip = request.headers.get("x-real-ip") or (request.client.host if request.client else None)
        if p.startswith("/api/webhooks/"):
            ch = p.split("/")[3]
            lvl = logging.ERROR if status >= 500 else logging.WARNING if status >= 400 else logging.INFO
            chatlog.webhook_event("webhook.in", lvl, channel=ch, method=request.method, status=status, ms=ms,
                                  bytes=request.headers.get("content-length"), ip=ip, error=err,
                                  reason={403: "sai chữ ký / verify token"}.get(status),
                                  ua=(request.headers.get("user-agent") or "")[:80])
        elif request.method != "GET" or status >= 400 or ms > 1500:
            if not (p.startswith(POLLS) and status < 400 and ms <= 1500):
                lvl = logging.ERROR if status >= 500 else logging.WARNING if status >= 400 or ms > 1500 else logging.INFO
                chatlog.access_event(lvl, method=request.method, path=p[:200], status=status, ms=ms, ip=ip, error=err,
                                     slow=1 if ms > 1500 else None)


@app.exception_handler(HTTPException)
async def http_error(_, exc: HTTPException):
    return JSONResponse({"detail": exc.detail}, status_code=exc.status_code)


@app.on_event("startup")
def startup():
    chatlog.setup()
    # Several uvicorn workers start at once: tolerate another worker winning the race.
    for attempt in range(5):
        try:
            init_db()
            break
        except OperationalError:
            time.sleep(0.5 + attempt)
    db = SessionLocal()
    try:
        if not db.scalar(select(func.count()).select_from(User)):
            email = os.getenv("ADMIN_EMAIL", "admin@example.com").lower()
            pw = os.getenv("ADMIN_PASSWORD", "admin123")
            db.add(User(email=email, name="Quản trị viên", role="admin", password_hash=hash_password(pw)))
            db.commit()
            log.warning("Đã tạo tài khoản admin %s — hãy đổi mật khẩu ngay sau khi đăng nhập", email)
    except IntegrityError:
        db.rollback()  # another worker created the admin first
    finally:
        db.close()
    omni.start_worker()


static_dir = os.path.join(os.path.dirname(os.path.dirname(__file__)), "static")


def _asset_version() -> str:
    """Changes whenever a front-end file changes, so browsers never run stale JS/CSS after an update."""
    m = 0.0
    for f in ("app.js", "omni.js", "home.js", "style.css", "index.html"):
        try:
            m = max(m, os.path.getmtime(os.path.join(static_dir, f)))
        except OSError:
            pass
    return str(int(m))


@app.get("/", include_in_schema=False)
@app.get("/index.html", include_in_schema=False)
def index_page():
    v = _asset_version()
    with open(os.path.join(static_dir, "index.html"), encoding="utf-8") as f:
        html = f.read()
    for asset in ("/style.css", "/omni.js", "/home.js", "/app.js"):
        html = html.replace(f'"{asset}"', f'"{asset}?v={v}"')
    return HTMLResponse(html, headers={"Cache-Control": "no-cache, no-store, must-revalidate"})


@app.middleware("http")
async def no_stale_assets(request: Request, call_next):
    resp = await call_next(request)
    p = request.url.path
    if not p.startswith("/api/") and p.endswith((".js", ".css", ".html")):
        resp.headers["Cache-Control"] = "no-cache"  # always revalidate (ETag → 304 when unchanged)
    return resp


@app.get("/files/{token}/{name}", include_in_schema=False)
def serve_file(token: str, name: str):
    db = SessionLocal()
    try:
        up = db.scalar(select(Upload).where(Upload.token == token))
    finally:
        db.close()
    if not up:
        raise HTTPException(404, "Không tìm thấy tệp")
    try:
        path = files.full_path(up)
    except files.FileError:
        raise HTTPException(404, "Không tìm thấy tệp")
    if not os.path.exists(path):
        raise HTTPException(404, "Tệp đã bị xóa")
    inline = files.is_inline(up.mime)
    return FileResponse(path, media_type=up.mime if inline else (up.mime if up.kind == "text" else "application/octet-stream"),
                        filename=up.name, content_disposition_type="inline" if inline else "attachment",
                        headers={"X-Content-Type-Options": "nosniff", "Content-Security-Policy": "sandbox",
                                 "Cache-Control": "private, max-age=86400"})


@app.get("/survey/{token}", include_in_schema=False)
def survey_page(token: str):
    with open(os.path.join(static_dir, "survey.html"), encoding="utf-8") as f:
        return HTMLResponse(f.read(), headers={"Cache-Control": "no-cache"})


app.include_router(reports.router)
app.include_router(home.router)
app.include_router(realtime.router)
app.mount("/", StaticFiles(directory=static_dir, html=True), name="static")
