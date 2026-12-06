"""Đóng case hỗ trợ: phiếu hỗ trợ (mỗi phiên đúng MỘT phiếu) + khảo sát mức độ hài lòng (CSAT 1–5).

- Phiếu (CaseTicket) gắn duy nhất với một phiên (ConversationSession) — ràng buộc UNIQUE ở CSDL, mã dạng PH-261206-00012.
- Khảo sát (Survey) gửi cho khách ngay sau khi đóng: khách trả lời một số 1–5, bấm sao trên khung chat website,
  hoặc mở liên kết /survey/<mã>. Kết quả lưu CSDL để lên báo cáo.
"""
import logging
import re
import secrets
from datetime import datetime, timedelta

from sqlalchemy import select
from sqlalchemy.orm import Session

from . import chatlog, routing, sessions
from .db import CaseTicket, Conversation, ConversationSession, Message, Survey, User

log = logging.getLogger("crm.cases")

RESULTS = {"resolved": "Đã giải quyết", "follow_up": "Cần theo dõi thêm", "escalated": "Chuyển bộ phận khác",
           "unresolved": "Chưa giải quyết", "auto": "Tự đóng (không hoạt động)"}
DEFAULTS = {
    "ticket_note_required": "1",
    "ticket_categories": "Tư vấn sản phẩm,Báo giá / đặt hàng,Hỗ trợ kỹ thuật,Bảo hành / đổi trả,Khiếu nại,Khác",
    "survey_enabled": "1",
    "survey_on_auto_close": "0",
    "survey_hours": "48",
    "survey_text": "Cảm ơn anh/chị đã liên hệ với chúng tôi. Anh/chị vui lòng đánh giá mức độ hài lòng với hỗ trợ của "
                   "{ten_nhan_vien} bằng cách trả lời một số từ 1 đến 5 (5 = rất hài lòng){lien_ket}.",
    "survey_thanks": "Cảm ơn anh/chị đã đánh giá! Ý kiến của anh/chị giúp chúng tôi phục vụ tốt hơn.",
}
routing.DEFAULTS.update({k: v for k, v in DEFAULTS.items() if k not in routing.DEFAULTS})
SCORE_RE = re.compile(r"^\s*([1-5])\s*(?:/\s*5)?\s*(?:sao|điểm|diem|đ|d|\*|⭐|★|️)*\s*[.!]*\s*$", re.I)


class CaseError(Exception):
    def __init__(self, msg: str, status: int = 400):
        super().__init__(msg)
        self.status = status


def cfg(db: Session) -> dict:
    return routing.cfg(db)  # cases settings live with the routing settings (DEFAULTS merged there)


def categories(c: dict) -> list[str]:
    return [x.strip() for x in (c.get("ticket_categories") or "").split(",") if x.strip()]


def _code(t: CaseTicket) -> str:
    vn = (t.created_at or datetime.utcnow()) + routing.TZ_OFFSET
    return f"PH-{vn:%y%m%d}-{t.id:05d}"


def ticket_dict(t: CaseTicket | None, names: dict) -> dict | None:
    if t is None:
        return None
    return {"id": t.id, "code": t.code, "session_id": t.session_id, "conversation_id": t.conversation_id,
            "channel": t.channel, "agent_id": t.agent_id, "agent_name": names.get(t.agent_id), "category": t.category,
            "result": t.result, "result_label": RESULTS.get(t.result, t.result), "note": t.note,
            "created_by": t.created_by, "created_by_name": names.get(t.created_by) or ("Hệ thống" if not t.created_by else None),
            "created_at": t.created_at, "updated_at": t.updated_at, "updated_by_name": names.get(t.updated_by)}


def survey_dict(s: Survey | None) -> dict | None:
    if s is None:
        return None
    return {"id": s.id, "score": s.score, "comment": s.comment, "sent_at": s.sent_at, "send_status": s.send_status,
            "send_error": s.send_error, "answered_at": s.answered_at, "answered_via": s.answered_via}


def _make_ticket(db: Session, conv: Conversation, sess: ConversationSession, user: User | None,
                 category: str | None, result: str, note: str | None) -> CaseTicket:
    if db.scalar(select(CaseTicket.id).where(CaseTicket.session_id == sess.id)):
        raise CaseError(f"Phiên {sess.code} đã có phiếu hỗ trợ", 409)
    t = CaseTicket(session_id=sess.id, conversation_id=conv.id, channel=conv.channel,
                   agent_id=sess.agent_id or conv.owner_id, category=category, result=result, note=note,
                   created_by=user.id if user else None, created_at=datetime.utcnow())
    db.add(t)
    db.flush()  # UNIQUE(session_id) protects against a double submit racing in another worker
    t.code = _code(t)
    db.flush()
    chatlog.event("ticket.create", conv=conv, sess=sess, user=user, ticket=t.code, category=category, result=result,
                  note=chatlog.text_field(note))
    return t


def close_case(db: Session, conv: Conversation, user: User, *, category: str | None, result: str | None,
               note: str | None, send_survey: bool | None = None) -> tuple[CaseTicket, Survey | None]:
    """Agent closes the case: write its ticket, close the session, then (optionally) survey the customer."""
    if conv.status != "open":
        raise CaseError("Tương tác đã đóng")
    c = cfg(db)
    note = (note or "").strip() or None
    result = result if result in RESULTS and result != "auto" else "resolved"
    category = (category or "").strip()[:60] or None
    if c.get("ticket_note_required", "1") == "1" and not note:
        raise CaseError("Vui lòng ghi chú nội dung hỗ trợ trước khi đóng case")
    sess = sessions.ensure(db, conv, "agent", "close_without_session", user)
    t = _make_ticket(db, conv, sess, user, category, result, note)
    routing.close(db, conv, user)
    routing.sys_note(db, conv, f"Đã lưu phiếu hỗ trợ {t.code} · {RESULTS[result]}" + (f" · {category}" if category else ""))
    db.commit()
    want = c.get("survey_enabled") == "1" if send_survey is None else send_survey
    sv = send_survey_msg(db, conv, sess, user) if want else None
    return t, sv


def auto_close_ticket(db: Session, conv: Conversation, hours: int):
    """Called by routing.tick() when an idle interaction is closed automatically."""
    sess = sessions.current(db, conv)
    if sess and not db.scalar(select(CaseTicket.id).where(CaseTicket.session_id == sess.id)):
        _make_ticket(db, conv, sess, None, None, "auto", f"Hệ thống tự đóng sau {hours} giờ không có tương tác")
    return sess


def _render(text: str, conv: Conversation, agent: User | None, link: str | None) -> str:
    return (text.replace("{ten_khach}", conv.name or "anh/chị")
            .replace("{ten_nhan_vien}", agent.name if agent else "nhân viên")
            .replace("{lien_ket}", f" hoặc bấm vào liên kết: {link}" if link else "")
            .replace("{link}", link or ""))


def send_survey_msg(db: Session, conv: Conversation, sess: ConversationSession, user: User | None) -> Survey | None:
    from . import channels, files
    if db.scalar(select(Survey.id).where(Survey.session_id == sess.id)):
        return None  # one survey per case
    c = cfg(db)
    agent = db.get(User, sess.agent_id) if sess.agent_id else user
    sv = Survey(token=secrets.token_urlsafe(18)[:24], session_id=sess.id, conversation_id=conv.id,
                channel=conv.channel, agent_id=agent.id if agent else None, sent_at=datetime.utcnow())
    db.add(sv)
    db.flush()
    base = files.public_base()
    link = f"{base}/survey/{sv.token}" if base and conv.channel not in ("web", "app") else None
    text = _render(c.get("survey_text") or DEFAULTS["survey_text"], conv, agent, link)
    if conv.channel in ("web", "app"):  # the widget shows clickable stars
        text = _render("Anh/chị hài lòng với hỗ trợ của {ten_nhan_vien} chứ? Vui lòng chọn số sao bên dưới.", conv, agent, None)
    m = Message(conversation_id=conv.id, direction="out", text=text, session_id=sess.id,
                attachments=f'[{{"type": "survey", "token": "{sv.token}"}}]')
    try:
        m.external_id = channels.send(db, conv, text)
    except Exception as e:
        m.status, m.error = "failed", str(e)[:500]
        sv.send_status, sv.send_error = "failed", m.error
    db.add(m)
    chatlog.event("survey.sent", conv=conv, sess=sess, user=user, status=sv.send_status, error=sv.send_error,
                  level=logging.WARNING if sv.send_status == "failed" else logging.INFO)
    db.commit()
    return sv


def _record(db: Session, sv: Survey, score: int, comment: str | None, via: str):
    sv.score = score
    if comment is not None:
        sv.comment = comment.strip()[:2000] or sv.comment
    sv.answered_at = sv.answered_at or datetime.utcnow()
    sv.answered_via = sv.answered_via or via
    conv = db.get(Conversation, sv.conversation_id)
    sess = db.get(ConversationSession, sv.session_id)
    chatlog.event("survey.answer", conv=conv, sess=sess, score=score, via=via, comment=chatlog.text_field(sv.comment))


def survey_reply(db: Session, conv: Conversation, msg: Message, text: str | None) -> bool:
    """Customer answered the survey with a bare number on a text channel: record it, don't reopen the case."""
    if not text:
        return False
    m = SCORE_RE.match(text)
    if not m:
        return False
    c = cfg(db)
    since = datetime.utcnow() - timedelta(hours=routing._int(c, "survey_hours") or 48)
    sv = db.scalar(select(Survey).where(Survey.conversation_id == conv.id, Survey.score.is_(None),
                                        Survey.sent_at >= since).order_by(Survey.id.desc()))
    if not sv:
        return False
    _record(db, sv, int(m.group(1)), None, "reply")
    msg.session_id = sv.session_id
    db.flush()
    thanks = c.get("survey_thanks") or DEFAULTS["survey_thanks"]
    out = Message(conversation_id=conv.id, direction="out", text=thanks, session_id=sv.session_id)
    from . import channels
    try:
        out.external_id = channels.send(db, conv, thanks)
    except Exception as e:
        out.status, out.error = "failed", str(e)[:500]
    db.add(out)
    routing.sys_note(db, conv, f"Khách đánh giá {sv.score}/5 sao")
    return True


def answer(db: Session, token: str, score: int, comment: str | None, via: str) -> Survey:
    sv = db.scalar(select(Survey).where(Survey.token == token))
    if not sv:
        raise CaseError("Không tìm thấy khảo sát", 404)
    if sv.sent_at < datetime.utcnow() - timedelta(days=14):
        raise CaseError("Khảo sát đã hết hạn", 410)
    if not 1 <= int(score) <= 5:
        raise CaseError("Điểm đánh giá từ 1 đến 5")
    first = sv.score is None
    _record(db, sv, int(score), comment, via)
    if first:
        conv = db.get(Conversation, sv.conversation_id)
        routing.sys_note(db, conv, f"Khách đánh giá {sv.score}/5 sao" + (f": “{sv.comment[:200]}”" if sv.comment else ""))
    db.commit()
    return sv
