"""Báo cáo case hỗ trợ: danh sách mọi case (phiên hội thoại) trên toàn hệ thống + chỉ số KPI / chất lượng.

Lọc theo kênh, nhân viên, khoảng ngày-giờ (giờ Việt Nam), khung giờ trong ngày, kết quả, điểm hài lòng.
"""
import csv
import io
from datetime import datetime, timedelta

from fastapi import APIRouter, Depends, HTTPException
from fastapi.responses import StreamingResponse
from sqlalchemy import select
from sqlalchemy.orm import Session

from . import cases, routing
from .auth import current_user, sees_all
from .channels import CHANNEL_LABEL
from .db import CaseTicket, Conversation, ConversationSession, Survey, User, get_db

router = APIRouter(prefix="/api/reports")
TZ = routing.TZ_OFFSET
MAX_ROWS = 50000


def _dt(v: str, end: bool = False) -> datetime | None:
    """'2026-12-06' or '2026-12-06T08:30' (Vietnam time) -> naive UTC. A bare end date includes the whole day."""
    if not v:
        return None
    try:
        if len(v) <= 10:
            d = datetime.strptime(v, "%Y-%m-%d") + (timedelta(days=1) if end else timedelta())
        else:
            d = datetime.fromisoformat(v[:16])
    except ValueError:
        raise HTTPException(400, f"Thời gian không hợp lệ: {v}")
    return d - TZ


def _hm(v: str) -> int | None:
    if not v:
        return None
    try:
        h, m = v.split(":")[:2]
        return int(h) * 60 + int(m)
    except ValueError:
        raise HTTPException(400, f"Giờ không hợp lệ: {v}")


def _sec(a, b):
    return int((b - a).total_seconds()) if a and b and b >= a else None


def _avg(xs):
    xs = [x for x in xs if x is not None]
    return round(sum(xs) / len(xs)) if xs else None


def _pct(a, b):
    return round(100 * a / b, 1) if b else None


def _p90(xs):
    xs = sorted(x for x in xs if x is not None)
    return xs[min(len(xs) - 1, int(len(xs) * 0.9))] if xs else None


def _rows(db: Session, user: User, f: dict) -> list[dict]:
    q = (select(ConversationSession, Conversation, CaseTicket, Survey)
         .join(Conversation, Conversation.id == ConversationSession.conversation_id)
         .outerjoin(CaseTicket, CaseTicket.session_id == ConversationSession.id)
         .outerjoin(Survey, Survey.session_id == ConversationSession.id))
    agent = f.get("agent_id")
    if not sees_all(user):
        agent = str(user.id)  # nhân viên chỉ xem case của mình
    if agent and agent.isdigit():
        q = q.where(ConversationSession.agent_id == int(agent))
    elif agent == "none":
        q = q.where(ConversationSession.agent_id.is_(None))
    if f.get("channel"):
        q = q.where(ConversationSession.channel == f["channel"])
    if (a := _dt(f.get("date_from", ""))) is not None:
        q = q.where(ConversationSession.opened_at >= a)
    if (b := _dt(f.get("date_to", ""), end=True)) is not None:
        q = q.where(ConversationSession.opened_at < b)
    if f.get("status") == "open":
        q = q.where(ConversationSession.closed_at.is_(None))
    elif f.get("status") == "closed":
        q = q.where(ConversationSession.closed_at.is_not(None))
    if f.get("result"):
        q = q.where(CaseTicket.result == f["result"])
    if f.get("category"):
        q = q.where(CaseTicket.category == f["category"])
    csat = f.get("csat")
    if csat == "answered":
        q = q.where(Survey.score.is_not(None))
    elif csat == "unanswered":
        q = q.where(Survey.id.is_not(None), Survey.score.is_(None))
    elif csat == "low":
        q = q.where(Survey.score <= 2)
    elif csat and csat.isdigit():
        q = q.where(Survey.score == int(csat))
    if f.get("q"):
        t = f["q"].strip()
        q = q.where(ConversationSession.code.ilike(t) | CaseTicket.code.ilike(t) | Conversation.name.ilike(f"%{t}%")
                    | Conversation.contact.ilike(f"%{t}%") | CaseTicket.note.ilike(f"%{t}%"))
    h1, h2 = _hm(f.get("hour_from", "")), _hm(f.get("hour_to", ""))
    names = {u.id: u.name for u in db.scalars(select(User))}
    out = []
    for s, conv, t, sv in db.execute(q.order_by(ConversationSession.opened_at.desc()).limit(MAX_ROWS)).all():
        local = s.opened_at + TZ
        mins = local.hour * 60 + local.minute
        if h1 is not None and h2 is not None:
            inside = h1 <= mins < h2 if h1 <= h2 else (mins >= h1 or mins < h2)  # 22:00–06:00 crosses midnight
            if not inside:
                continue
        elif h1 is not None and mins < h1 or h2 is not None and mins >= h2:
            continue
        out.append({
            "session_id": s.id, "code": s.code, "conversation_id": conv.id, "customer": conv.name, "contact": conv.contact,
            "channel": s.channel, "channel_label": CHANNEL_LABEL.get(s.channel, s.channel),
            "agent_id": s.agent_id, "agent_name": names.get(s.agent_id),
            "opened_at": s.opened_at, "opened_by": s.opened_by, "claimed_at": s.claimed_at,
            "first_response_at": s.first_response_at, "closed_at": s.closed_at, "close_reason": s.close_reason,
            "closed_by_name": names.get(s.closed_by_id),
            "wait_sec": _sec(s.opened_at, s.claimed_at), "first_response_sec": _sec(s.opened_at, s.first_response_at),
            "handle_sec": _sec(s.opened_at, s.closed_at), "msgs_in": s.msgs_in or 0, "msgs_out": s.msgs_out or 0,
            "transfers": s.transfers or 0,
            "ticket": cases.ticket_dict(t, names), "csat": sv.score if sv else None,
            "csat_comment": sv.comment if sv else None, "survey_sent": bool(sv), "survey_status": sv.send_status if sv else None,
            "hour": local.hour, "day": local.strftime("%Y-%m-%d"),
        })
    return out


def _kpi(rows: list[dict], sla_sec: int) -> dict:
    closed = [r for r in rows if r["closed_at"]]
    tickets = [r for r in rows if r["ticket"]]
    agent_tickets = [r for r in tickets if r["ticket"]["result"] != "auto"]
    answered = [r for r in rows if r["csat"] is not None]
    frt = [r["first_response_sec"] for r in rows]
    responded = [x for x in frt if x is not None]
    return {
        "cases": len(rows), "closed": len(closed), "open": len(rows) - len(closed),
        "tickets": len(tickets), "auto_closed": len(tickets) - len(agent_tickets),
        "resolved": sum(1 for r in agent_tickets if r["ticket"]["result"] == "resolved"),
        "resolution_rate": _pct(sum(1 for r in agent_tickets if r["ticket"]["result"] == "resolved"), len(agent_tickets)),
        "follow_up": sum(1 for r in agent_tickets if r["ticket"]["result"] in ("follow_up", "escalated", "unresolved")),
        "avg_wait_sec": _avg(r["wait_sec"] for r in rows), "avg_first_response_sec": _avg(frt), "p90_first_response_sec": _p90(frt),
        "avg_handle_sec": _avg(r["handle_sec"] for r in closed),
        "sla_sec": sla_sec or None,
        "sla_met_rate": _pct(sum(1 for x in responded if x <= sla_sec), len(responded)) if sla_sec else None,
        "no_response": sum(1 for r in closed if r["first_response_sec"] is None and r["msgs_in"]),
        "transfer_rate": _pct(sum(1 for r in rows if r["transfers"]), len(rows)),
        "msgs_in": sum(r["msgs_in"] for r in rows), "msgs_out": sum(r["msgs_out"] for r in rows),
        "surveys_sent": sum(1 for r in rows if r["survey_sent"]), "surveys_answered": len(answered),
        "survey_response_rate": _pct(len(answered), sum(1 for r in rows if r["survey_sent"])),
        "csat_avg": round(sum(r["csat"] for r in answered) / len(answered), 2) if answered else None,
        "csat_rate": _pct(sum(1 for r in answered if r["csat"] >= 4), len(answered)),
        "csat_dist": {str(i): sum(1 for r in answered if r["csat"] == i) for i in range(1, 6)},
    }


def _group(rows, key, label):
    groups: dict = {}
    for r in rows:
        groups.setdefault(r[key], []).append(r)
    return groups


@router.get("/cases")
def report_cases(channel: str = "", agent_id: str = "", date_from: str = "", date_to: str = "", hour_from: str = "",
                 hour_to: str = "", status: str = "", result: str = "", category: str = "", csat: str = "", q: str = "",
                 page: int = 1, size: int = 50, user: User = Depends(current_user), db: Session = Depends(get_db)):
    f = dict(channel=channel, agent_id=agent_id, date_from=date_from, date_to=date_to, hour_from=hour_from,
             hour_to=hour_to, status=status, result=result, category=category, csat=csat, q=q)
    rows = _rows(db, user, f)
    c = routing.cfg(db)
    sla = routing._int(c, "sla_minutes") * 60
    by_agent = []
    for aid, rs in _group(rows, "agent_id", "agent_name").items():
        k = _kpi(rs, sla)
        by_agent.append({"agent_id": aid, "agent_name": rs[0]["agent_name"] or "Chưa có người nhận", **k})
    by_agent.sort(key=lambda x: -x["cases"])
    by_channel = [{"channel": ch, "label": CHANNEL_LABEL.get(ch, ch), **_kpi(rs, sla)}
                  for ch, rs in _group(rows, "channel", "channel_label").items()]
    by_channel.sort(key=lambda x: -x["cases"])
    by_hour = [sum(1 for r in rows if r["hour"] == h) for h in range(24)]
    days = sorted(_group(rows, "day", "day").items())
    size = max(10, min(200, size))
    page = max(1, page)
    return {"total": len(rows), "page": page, "size": size, "truncated": len(rows) >= MAX_ROWS,
            "kpi": _kpi(rows, sla), "by_agent": by_agent, "by_channel": by_channel, "by_hour": by_hour,
            "by_day": [{"day": d, "cases": len(rs), "csat_avg": _kpi(rs, sla)["csat_avg"]} for d, rs in days],
            "items": rows[(page - 1) * size: page * size],
            "filters": {"categories": cases.categories(c), "results": cases.RESULTS, "channels": CHANNEL_LABEL,
                        "agents": [{"id": u.id, "name": u.name} for u in db.scalars(select(User).order_by(User.name))]
                        if sees_all(user) else [{"id": user.id, "name": user.name}],
                        "all_agents": sees_all(user)}}


def _fmt(d: datetime | None) -> str:
    return (d + TZ).strftime("%d/%m/%Y %H:%M:%S") if d else ""


@router.get("/cases.csv")
def report_cases_csv(channel: str = "", agent_id: str = "", date_from: str = "", date_to: str = "", hour_from: str = "",
                     hour_to: str = "", status: str = "", result: str = "", category: str = "", csat: str = "", q: str = "",
                     user: User = Depends(current_user), db: Session = Depends(get_db)):
    rows = _rows(db, user, dict(channel=channel, agent_id=agent_id, date_from=date_from, date_to=date_to,
                                hour_from=hour_from, hour_to=hour_to, status=status, result=result, category=category,
                                csat=csat, q=q))
    buf = io.StringIO()
    buf.write("﻿")  # Excel opens UTF-8 correctly
    w = csv.writer(buf)
    w.writerow(["Mã phiếu", "Mã phiên", "Khách hàng", "Liên hệ", "Kênh", "Nhân viên", "Mở lúc", "Nhận lúc", "Phản hồi đầu lúc",
                "Đóng lúc", "Chờ nhận (giây)", "Phản hồi đầu (giây)", "Thời gian xử lý (giây)", "Tin khách", "Tin nhân viên",
                "Số lần chuyển", "Phân loại", "Kết quả", "Ghi chú phiếu", "Điểm hài lòng", "Góp ý của khách"])
    for r in rows:
        t = r["ticket"] or {}
        w.writerow([t.get("code") or "", r["code"], r["customer"], r["contact"] or "", r["channel_label"], r["agent_name"] or "",
                    _fmt(r["opened_at"]), _fmt(r["claimed_at"]), _fmt(r["first_response_at"]), _fmt(r["closed_at"]),
                    r["wait_sec"] if r["wait_sec"] is not None else "", r["first_response_sec"] if r["first_response_sec"] is not None else "",
                    r["handle_sec"] if r["handle_sec"] is not None else "", r["msgs_in"], r["msgs_out"], r["transfers"],
                    t.get("category") or "", t.get("result_label") or "", t.get("note") or "",
                    r["csat"] if r["csat"] is not None else "", r["csat_comment"] or ""])
    name = f"bao-cao-case-{datetime.utcnow() + TZ:%Y%m%d-%H%M}.csv"
    return StreamingResponse(iter([buf.getvalue()]), media_type="text/csv; charset=utf-8",
                             headers={"Content-Disposition": f'attachment; filename="{name}"'})
