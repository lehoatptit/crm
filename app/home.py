"""Bảng điều khiển (màn hình đầu tiên sau khi đăng nhập).

Một API trả về mọi số liệu nghiệp vụ cần cho trang chủ, khác nhau theo vai trò:
- Nhân viên: trạng thái của tôi, hàng chờ của tôi, khách đang chờ nhận, KPI hôm nay của tôi, việc cần làm.
- Quản lý (admin / manager / leader): tình hình vận hành trực tiếp (nhân viên, hàng chờ, SLA), cảnh báo,
  KPI cả đội hôm nay so với hôm qua, bảng xếp hạng nhân viên, xu hướng 7 ngày, số liệu kinh doanh.
"""
from datetime import date, datetime, timedelta

from fastapi import APIRouter, Depends
from sqlalchemy import func, or_, select
from sqlalchemy.orm import Session

from . import reports, routing
from .auth import current_user, sees_all
from .channels import CHANNEL_LABEL
from .db import Conversation, ConversationSession, Deal, Message, PresenceLog, Survey, Task, User, get_db

router = APIRouter(prefix="/api")
TZ = routing.TZ_OFFSET
BUSY_ALERT_MIN = 30  # cảnh báo nhân viên Bận quá lâu


def _local_midnight(now: datetime, days_back: int = 0) -> datetime:
    """UTC instant of 00:00 Vietnam time, `days_back` days ago."""
    return (now + TZ).replace(hour=0, minute=0, second=0, microsecond=0) - TZ - timedelta(days=days_back)


def _conv(c: Conversation, now: datetime, names: dict) -> dict:
    return {"id": c.id, "name": c.name or "Khách", "avatar": c.avatar, "channel": c.channel, "channel_label": CHANNEL_LABEL.get(c.channel, c.channel),
            "last_text": c.last_text, "unread": c.unread or 0, "vip": bool(c.vip), "priority": c.priority or 1,
            "owner_name": names.get(c.owner_id),
            "wait_sec": int((now - c.waiting_since).total_seconds()) if c.waiting_since else None,
            "sla_left_sec": int((c.sla_due_at - now).total_seconds()) if c.sla_due_at else None,
            "last_message_at": c.last_message_at}


def _presence_today(db: Session, uid: int, day: datetime, now: datetime) -> dict:
    t = {"online": 0, "busy": 0, "offline": 0}
    for r in db.scalars(select(PresenceLog).where(PresenceLog.user_id == uid,
                                                  (PresenceLog.ended_at.is_(None)) | (PresenceLog.ended_at >= day))):
        t[r.status] = t.get(r.status, 0) + int(max(0, ((r.ended_at or now) - max(r.started_at, day)).total_seconds()))
    return t


def _brief(k: dict) -> dict:
    keys = ("cases", "closed", "open", "resolution_rate", "avg_wait_sec", "avg_first_response_sec", "avg_handle_sec",
            "sla_met_rate", "csat_avg", "csat_rate", "surveys_answered", "msgs_in", "msgs_out", "transfer_rate", "no_response")
    return {x: k.get(x) for x in keys}


@router.get("/home")
def home(user: User = Depends(current_user), db: Session = Depends(get_db)):
    now = datetime.utcnow()
    lead = sees_all(user)
    c = routing.cfg(db)
    sla = routing._int(c, "sla_minutes") * 60
    names = {u.id: u.name for u in db.scalars(select(User))}
    today_d = (now + TZ).date()
    day, yday, week = _local_midnight(now), _local_midnight(now, 1), _local_midnight(now, 6)

    # --- case KPI: hôm nay / hôm qua cùng giờ / 7 ngày (phạm vi: của tôi hoặc toàn hệ thống)
    f = {"agent_id": "" if lead else str(user.id)}
    rows7 = reports._rows(db, user, {**f, "date_from": (today_d - timedelta(days=6)).isoformat()})
    today = [r for r in rows7 if r["opened_at"] >= day]
    same_time_yday = now - timedelta(days=1)
    yrows = [r for r in rows7 if yday <= r["opened_at"] < same_time_yday]
    k_today, k_yday = reports._kpi(today, sla), reports._kpi(yrows, sla)
    trend = []
    for i in range(6, -1, -1):
        d = (today_d - timedelta(days=i)).isoformat()
        rs = [r for r in rows7 if r["day"] == d]
        k = reports._kpi(rs, sla)
        trend.append({"day": d, "cases": len(rs), "closed": k["closed"], "csat_avg": k["csat_avg"], "sla_met_rate": k["sla_met_rate"]})
    by_hour = [sum(1 for r in today if r["hour"] == h) for h in range(24)]
    by_hour_yday = [sum(1 for r in rows7 if yday <= r["opened_at"] < day and r["hour"] == h) for h in range(24)]
    by_channel = sorted(({"channel": ch, "label": CHANNEL_LABEL.get(ch, ch), "cases": len(rs)}
                         for ch, rs in reports._group(today, "channel", "").items()), key=lambda x: -x["cases"])
    feedback = sorted((r for r in rows7 if r["csat"] is not None), key=lambda r: r["closed_at"] or r["opened_at"], reverse=True)[:6]

    # --- hội thoại đang mở / hàng chờ
    open_q = select(Conversation).where(Conversation.status == "open")
    queue_convs = list(db.scalars(open_q.where(Conversation.owner_id.is_(None))
                                  .order_by(Conversation.waiting_since.is_(None), Conversation.waiting_since).limit(200)))
    queue = {"count": len(queue_convs),
             "oldest_wait_sec": max((int((now - x.waiting_since).total_seconds()) for x in queue_convs if x.waiting_since), default=None),
             "overdue": sum(1 for x in queue_convs if x.sla_due_at and x.sla_due_at < now),
             # tự động phân bổ: nhân viên chỉ thấy số lượng, không thấy nội dung khách chưa giao cho mình
             "items": [_conv(x, now, names) for x in queue_convs[:6]] if lead or routing.claim_mode(c) else []}

    # --- việc cần làm (CRM)
    tq = select(Task).where(Task.done.is_(False), Task.owner_id == user.id)
    tasks = list(db.scalars(tq.where(Task.due_date.is_not(None), Task.due_date <= today_d + timedelta(days=2))
                            .order_by(Task.due_date).limit(8)))
    tasks_out = [{"id": t.id, "title": t.title, "due_date": t.due_date, "priority": t.priority,
                  "overdue": bool(t.due_date and t.due_date < today_d), "related_type": t.related_type,
                  "related_id": t.related_id} for t in tasks]

    # --- kinh doanh (tháng này)
    month_start = datetime(today_d.year, today_d.month, 1) - TZ
    dq = select(Deal) if lead else select(Deal).where(or_(Deal.owner_id == user.id, Deal.owner_id.is_(None)))
    deals = list(db.scalars(dq))
    sales = {"won_month": sum(d.value or 0 for d in deals if d.stage == "won" and d.updated_at and d.updated_at >= month_start),
             "won_count": sum(1 for d in deals if d.stage == "won" and d.updated_at and d.updated_at >= month_start),
             "open_pipeline": sum(d.value or 0 for d in deals if d.stage not in ("won", "lost")),
             "open_deals": sum(1 for d in deals if d.stage not in ("won", "lost"))}

    out = {
        "now": now, "role": "lead" if lead else "agent", "sla_sec": sla or None,
        "claim_mode": routing.claim_mode(c), "in_business_hours": routing.in_business_hours(c),
        "kpi": _brief(k_today), "kpi_yday": _brief(k_yday), "csat_dist": k_today["csat_dist"],
        "trend": trend, "by_hour": by_hour, "by_hour_yday": by_hour_yday, "by_channel": by_channel,
        "feedback": [{"code": r["code"], "customer": r["customer"], "agent_name": r["agent_name"], "channel": r["channel"],
                      "score": r["csat"], "comment": r["csat_comment"], "conversation_id": r["conversation_id"],
                      "at": r["closed_at"] or r["opened_at"]} for r in feedback],
        "queue": queue, "tasks": tasks_out, "sales": sales,
    }

    if not lead:
        mine = list(db.scalars(open_q.where(Conversation.owner_id == user.id)
                               .order_by(Conversation.waiting_since.is_(None), Conversation.waiting_since, Conversation.last_message_at.desc())))
        # xếp hạng trong ngày theo số case đã đóng (đếm toàn hệ thống, chỉ trả về thứ hạng — không lộ dữ liệu người khác)
        closed_by = dict(db.execute(select(ConversationSession.agent_id, func.count())
                                    .where(ConversationSession.closed_at >= day,
                                           ConversationSession.agent_id.is_not(None))
                                    .group_by(ConversationSession.agent_id)).all())
        my_closed = closed_by.get(user.id, 0)
        rank = 1 + sum(1 for v in closed_by.values() if v > my_closed) if my_closed else None
        out["me"] = {
            "presence": user.presence or "offline", "reason": user.presence_reason, "since": user.presence_since,
            "max_chats": user.max_chats or 0, "accept_chats": user.accept_chats, "time": _presence_today(db, user.id, day, now),
            "rank": rank, "ranked": len(closed_by),
            "msgs_out_today": db.scalar(select(func.count()).select_from(Message).where(
                Message.direction == "out", Message.sender_user_id == user.id, Message.created_at >= day)) or 0,
        }
        out["mine"] = {"count": len(mine), "waiting": sum(1 for x in mine if x.waiting_since),
                       "overdue": sum(1 for x in mine if x.sla_due_at and x.sla_due_at < now),
                       "items": [_conv(x, now, names) for x in mine[:8]]}
        return out

    # ---------------- quản lý
    agents = list(db.scalars(select(User).where(User.active.is_(True), User.accept_chats.is_(True)).order_by(User.name)))
    open_by = dict(db.execute(select(Conversation.owner_id, func.count()).where(
        Conversation.status == "open", Conversation.owner_id.is_not(None)).group_by(Conversation.owner_id)).all())
    board = {a["agent_id"]: a for a in (
        {"agent_id": aid, **_brief(reports._kpi(rs, sla))} for aid, rs in reports._group(today, "agent_id", "").items())}
    team = []
    for u in agents:
        k = board.get(u.id, {})
        team.append({"id": u.id, "name": u.name, "role": u.role, "presence": u.presence or "offline", "reason": u.presence_reason,
                     "since": u.presence_since, "open": open_by.get(u.id, 0), "max_chats": u.max_chats or 0,
                     "cases": k.get("cases", 0), "closed": k.get("closed", 0), "avg_first_response_sec": k.get("avg_first_response_sec"),
                     "sla_met_rate": k.get("sla_met_rate"), "csat_avg": k.get("csat_avg"), "resolution_rate": k.get("resolution_rate")})
    pres = {p: sum(1 for t in team if t["presence"] == p) for p in ("online", "busy", "offline")}
    capacity = sum(t["max_chats"] for t in team if t["presence"] == "online")
    load = sum(t["open"] for t in team if t["presence"] == "online")
    all_open = list(db.scalars(open_q.where(Conversation.waiting_since.is_not(None))
                               .order_by(Conversation.sla_due_at.is_(None), Conversation.sla_due_at)))
    overdue = [x for x in all_open if x.sla_due_at and x.sla_due_at < now]

    alerts = []
    if overdue:
        alerts.append({"level": "bad", "icon": "clock", "title": f"{len(overdue)} khách quá hạn SLA phản hồi",
                       "text": ", ".join((x.name or "Khách") for x in overdue[:3]) + ("..." if len(overdue) > 3 else ""),
                       "href": f"#/inbox?c={overdue[0].id}"})
    if queue["count"] and not pres["online"]:
        alerts.append({"level": "bad", "icon": "users", "title": "Có khách chờ nhưng không nhân viên nào Sẵn sàng",
                       "text": f"{queue['count']} khách trong hàng chờ", "href": "#/monitor"})
    elif queue["oldest_wait_sec"] and sla and queue["oldest_wait_sec"] > sla:
        alerts.append({"level": "warn", "icon": "inbox", "title": "Hàng chờ đang bị dồn",
                       "text": f"{queue['count']} khách chưa có người nhận", "href": "#/routing"})
    for t in team:
        if t["presence"] == "busy" and t["since"] and (now - t["since"]).total_seconds() > BUSY_ALERT_MIN * 60:
            alerts.append({"level": "warn", "icon": "monitor", "title": f"{t['name']} Bận {int((now - t['since']).total_seconds() // 60)} phút",
                           "text": t["reason"] or "Không ghi lý do", "href": "#/monitor"})
    low = [r for r in today if r["csat"] is not None and r["csat"] <= 2]
    if low:
        alerts.append({"level": "bad", "icon": "star", "title": f"{len(low)} đánh giá không hài lòng hôm nay",
                       "text": "; ".join(f"{r['code']} · {r['csat']}★" + (f" — {r['agent_name']}" if r["agent_name"] else "") for r in low[:3]),
                       "href": "#/reports"})
    failed = db.scalar(select(func.count()).select_from(Message).where(
        Message.direction == "out", Message.status == "failed", Message.created_at >= day)) or 0
    if failed:
        alerts.append({"level": "warn", "icon": "send", "title": f"{failed} tin nhắn gửi lỗi hôm nay",
                       "text": "Kiểm tra kết nối kênh / token", "href": "#/channels"})
    pending_surveys = db.scalar(select(func.count()).select_from(Survey).where(
        Survey.sent_at >= day, Survey.send_status == "failed")) or 0
    if pending_surveys:
        alerts.append({"level": "warn", "icon": "star", "title": f"{pending_surveys} khảo sát gửi không thành công", "text": "", "href": "#/reports"})

    out.update({
        "presence": pres, "capacity": capacity, "load": load, "team": team,
        "live": {"open": db.scalar(select(func.count()).select_from(Conversation).where(Conversation.status == "open")) or 0,
                 "waiting": len(all_open), "overdue": len(overdue),
                 "at_risk": [_conv(x, now, names) for x in all_open[:6]]},
        "alerts": alerts,
    })
    return out
