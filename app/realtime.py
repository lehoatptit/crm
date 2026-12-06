"""Thông báo thời gian thực cho giao diện CRM (Server-Sent Events).

Trình duyệt mở một kết nối GET /api/stream lâu dài. Mỗi tiến trình (worker) uvicorn chạy MỘT vòng kiểm tra
"chữ ký" dữ liệu (id tin nhắn mới nhất, hàng chờ, trạng thái nhân viên...) mỗi giây — chỉ vài truy vấn MAX/COUNT
trên cột có chỉ mục — và đẩy sự kiện cho mọi trình duyệt đang kết nối khi có thay đổi.

Cách này chạy đúng với nhiều worker (không cần Redis): worker nhận webhook gọi poke() để kiểm tra ngay,
các worker khác thấy thay đổi trong vòng ~1 giây.
"""
import asyncio
import json
import logging

import jwt
from fastapi import APIRouter, HTTPException, Query, Request
from fastapi.responses import StreamingResponse
from sqlalchemy import func, select

from .auth import SECRET_KEY
from .db import (Conversation, ConversationSession, FbComment, InternalMessage, Message, PresenceLog, SessionLocal,
                 Survey, User)

router = APIRouter(prefix="/api")
log = logging.getLogger("crm.realtime")

INTERVAL = 1.0      # giây giữa hai lần kiểm tra khi có người đang kết nối
HEARTBEAT = 20.0    # gửi "ping" để proxy / Nginx không cắt kết nối rảnh

_subs: set[asyncio.Queue] = set()
_task: asyncio.Task | None = None
_wake: asyncio.Event | None = None
_loop: asyncio.AbstractEventLoop | None = None
_sig: dict = {}


def _signature() -> dict:
    db = SessionLocal()
    try:
        def one(q):
            v = db.scalar(q)
            return v.isoformat() if hasattr(v, "isoformat") else v
        open_q = select(func.count()).select_from(Conversation).where(Conversation.status == "open")
        return {
            "msg": one(select(func.max(Message.id))),
            "conv": one(select(func.max(Conversation.id))),
            "assign": one(select(func.max(Conversation.assigned_at))),
            "queue": one(open_q.where(Conversation.owner_id.is_(None))),
            "open": one(open_q),
            "session": one(select(func.max(ConversationSession.id))),
            "closed": one(select(func.max(ConversationSession.closed_at))),
            "presence": one(select(func.max(PresenceLog.id))),
            "internal": one(select(func.max(InternalMessage.id))),
            "fb": one(select(func.max(FbComment.id))),
            "survey": one(select(func.max(Survey.answered_at))),
        }
    finally:
        db.close()


async def _watch():
    global _sig, _task
    try:
        _sig = await asyncio.to_thread(_signature)
        while _subs:
            try:
                await asyncio.wait_for(_wake.wait(), INTERVAL)
            except asyncio.TimeoutError:
                pass
            _wake.clear()
            try:
                new = await asyncio.to_thread(_signature)
            except Exception:
                log.exception("realtime: lỗi đọc CSDL")
                await asyncio.sleep(5)
                continue
            changed = [k for k, v in new.items() if _sig.get(k) != v]
            _sig = new
            if changed:
                ev = json.dumps({"keys": changed})
                for q in list(_subs):
                    if q.qsize() < 50:
                        q.put_nowait(ev)
    finally:
        _task = None


def poke():
    """Gọi từ bất kỳ luồng nào sau khi ghi dữ liệu mới (webhook, tin nhắn) để kiểm tra ngay, không đợi 1 giây."""
    if _loop and _wake and _subs:
        try:
            _loop.call_soon_threadsafe(_wake.set)
        except RuntimeError:
            pass


def _user_id(token: str) -> int:
    try:
        uid = int(jwt.decode(token, SECRET_KEY, algorithms=["HS256"])["sub"])
    except (jwt.PyJWTError, KeyError, ValueError):
        raise HTTPException(401, "Phiên đăng nhập hết hạn")
    db = SessionLocal()
    try:
        u = db.get(User, uid)
        if not u or not u.active:
            raise HTTPException(401, "Tài khoản không hợp lệ")
        return uid
    finally:
        db.close()


@router.get("/stream")
async def stream(request: Request, token: str = Query(...)):
    """EventSource không gửi được header Authorization nên token đi kèm trên URL (chỉ qua HTTPS)."""
    global _task, _wake, _loop
    await asyncio.to_thread(_user_id, token)
    _loop = asyncio.get_running_loop()
    if _wake is None:
        _wake = asyncio.Event()
    q: asyncio.Queue = asyncio.Queue()
    _subs.add(q)
    if _task is None:
        _task = asyncio.create_task(_watch())

    async def gen():
        try:
            yield "retry: 3000\nevent: hello\ndata: {}\n\n"
            while True:
                try:
                    ev = await asyncio.wait_for(q.get(), HEARTBEAT)
                    yield f"event: change\ndata: {ev}\n\n"
                except asyncio.TimeoutError:
                    if await request.is_disconnected():
                        break
                    yield ": ping\n\n"
        finally:
            _subs.discard(q)

    return StreamingResponse(gen(), media_type="text/event-stream", headers={
        "Cache-Control": "no-cache, no-transform", "X-Accel-Buffering": "no", "Connection": "keep-alive"})
