"""Facebook Page posts & comments: sync, webhook ingest, assignment and replies.

Page posts arrive through the Page `feed` webhook (or the manual sync button), and every
comment becomes a work item that a manager/leader can assign to a staff member, who then
replies from the CRM. Replies are posted to Facebook as the Page.
"""
import logging
from datetime import datetime, timezone

from fastapi import APIRouter, Depends, HTTPException
from pydantic import BaseModel, Field
from sqlalchemy import func, or_, select
from sqlalchemy.orm import Session

from . import ai, channels, routing
from .auth import current_user, sees_all
from .db import Activity, FbComment, FbPost, Lead, User, get_db

log = logging.getLogger("crm.fbposts")
router = APIRouter(prefix="/api/fb")

POST_ITEMS = {"status", "post", "photo", "video", "share", "album", "link"}
OPEN = ("new",)  # statuses that still need a staff reply


# ---------------------------------------------------------------- helpers
def to_dict(obj) -> dict:
    return {c.name: getattr(obj, c.name) for c in obj.__table__.columns}


def parse_time(v) -> datetime:
    """Webhook sends unix seconds; Graph API sends '2026-12-06T10:00:00+0000'."""
    if v in (None, ""):
        return datetime.utcnow()
    if isinstance(v, (int, float)) or str(v).isdigit():
        return datetime.utcfromtimestamp(int(v))
    s = str(v)
    if len(s) > 5 and s[-5] in "+-" and s[-3] != ":":
        s = s[:-2] + ":" + s[-2:]
    try:
        return datetime.fromisoformat(s.replace("Z", "+00:00")).astimezone(timezone.utc).replace(tzinfo=None)
    except ValueError:
        return datetime.utcnow()


def page_id(db: Session) -> str | None:
    return channels.get_settings(db).get("fb_page_id")


def _graph(db: Session, method: str, path: str, params: dict | None = None, json: dict | None = None) -> dict:
    p = dict(params or {})
    p["access_token"] = channels._fb_token(db)
    with channels._http("facebook") as c:
        r = c.request(method, f"{channels.FB_GRAPH}/{path}", params=p, json=json)
    data = r.json() if r.content else {}
    err = data.get("error") if isinstance(data, dict) else None
    if r.status_code >= 400 or err:
        err = err or {}
        msg = err.get("message") or f"HTTP {r.status_code}"
        if err.get("code") in (10, 200) or "permission" in msg.lower():
            msg += " — Page Access Token cần thêm quyền pages_read_engagement, pages_read_user_content, pages_manage_engagement"
        raise channels.ChannelError(f"Facebook: {msg}")
    return data


# ---------------------------------------------------------------- ingest
def upsert_post(db: Session, fb_id: str, message=None, picture=None, permalink=None, created=None) -> FbPost:
    post = db.scalar(select(FbPost).where(FbPost.fb_id == fb_id))
    if post is None:
        post = FbPost(fb_id=fb_id, created_time=parse_time(created))
        db.add(post)
    if message is not None:
        post.message = message
    if picture:
        post.picture = picture
    if permalink:
        post.permalink = permalink
    db.flush()
    return post


def ensure_post(db: Session, fb_id: str) -> FbPost:
    post = db.scalar(select(FbPost).where(FbPost.fb_id == fb_id))
    if post:
        return post
    data = {}
    try:  # fetch details of a post we haven't seen yet (best effort)
        data = _graph(db, "GET", fb_id, {"fields": "message,full_picture,permalink_url,created_time"})
    except Exception as e:
        log.warning("cannot fetch post %s: %s", fb_id, e)
    return upsert_post(db, fb_id, data.get("message"), data.get("full_picture"), data.get("permalink_url"),
                       data.get("created_time"))


def upsert_comment(db: Session, post: FbPost, fb_id: str, parent_fb_id: str | None, from_id, from_name,
                   message, created, attachment=None) -> FbComment | None:
    c = db.scalar(select(FbComment).where(FbComment.fb_id == fb_id))
    if c:  # edit, or a reply we already stored when sending from the CRM
        if message is not None:
            c.message = message
        return c
    pid = page_id(db)
    is_page = bool(pid and from_id == pid)
    parent = None
    if parent_fb_id == post.fb_id:
        parent_fb_id = None  # top-level comment
    if parent_fb_id:
        parent = db.scalar(select(FbComment).where(FbComment.fb_id == parent_fb_id))
    c = FbComment(fb_id=fb_id, post_id=post.id, parent_fb_id=parent_fb_id, from_id=from_id,
                  from_name=from_name or ("Trang" if is_page else "Người dùng Facebook"), message=message,
                  attachment=attachment, created_time=parse_time(created), is_page=is_page,
                  status="replied" if is_page else "new")
    if not is_page:
        # Route to whoever handles the thread: the parent comment's assignee, else the post owner,
        # else (Digital ACD on) the available agent with the fewest pending comments.
        c.assignee_id = (parent.assignee_id if parent and parent.assignee_id else None) or post.owner_id \
            or auto_agent(db)
    elif parent and parent.status == "new":
        parent.status = "replied"  # Page answered directly on Facebook
        parent.replied_at = c.created_time
    db.add(c)
    db.flush()
    return c


def auto_agent(db: Session) -> int | None:
    c = routing.cfg(db)
    if not routing.may_dispatch(c):
        return None
    agents = list(db.scalars(select(User).where(User.active.is_(True), User.accept_chats.is_(True))))
    if c.get("routing_require_online") == "1":
        agents = [u for u in agents if u.presence == "online"]
    if not agents:
        return None
    pending = dict(db.execute(select(FbComment.assignee_id, func.count()).where(
        FbComment.status.in_(OPEN), FbComment.assignee_id.is_not(None)).group_by(FbComment.assignee_id)).all())
    return min(agents, key=lambda u: (pending.get(u.id, 0), u.last_assigned_at or datetime.min, u.id)).id


def handle_feed(db: Session, entry: dict):
    """Process `changes` from a Page webhook entry (field = feed)."""
    pid = str(entry.get("id") or "")
    if pid and not page_id(db):
        channels.set_setting(db, "fb_page_id", pid)
    for ch in entry.get("changes", []) or []:
        if ch.get("field") != "feed":
            continue
        v = ch.get("value") or {}
        item, verb = v.get("item"), v.get("verb")
        frm = v.get("from") or {}
        try:
            if item in POST_ITEMS and v.get("post_id"):
                if pid and frm.get("id") and frm.get("id") != pid:
                    continue  # visitor post on the Page wall — not tracked
                if verb == "remove":
                    post = db.scalar(select(FbPost).where(FbPost.fb_id == v["post_id"]))
                    if post:
                        db.delete(post)
                else:
                    pic = v.get("link") if item == "photo" else None
                    upsert_post(db, v["post_id"], v.get("message"), pic, (v.get("post") or {}).get("permalink_url"),
                                v.get("created_time"))
            elif item == "comment" and v.get("comment_id"):
                if verb == "remove":
                    c = db.scalar(select(FbComment).where(FbComment.fb_id == v["comment_id"]))
                    if c:
                        c.status = "removed"
                elif verb in ("hide", "unhide"):
                    c = db.scalar(select(FbComment).where(FbComment.fb_id == v["comment_id"]))
                    if c:
                        c.status = "hidden" if verb == "hide" else "new"
                else:
                    post = ensure_post(db, v["post_id"])
                    upsert_comment(db, post, v["comment_id"], v.get("parent_id"), frm.get("id"), frm.get("name"),
                                   v.get("message"), v.get("created_time"), v.get("photo") or v.get("video"))
            db.commit()
        except Exception:
            log.exception("feed change failed: %s", v)
            db.rollback()


def sync(db: Session, limit_posts: int = 25) -> dict:
    me = _graph(db, "GET", "me", {"fields": "id,name"})
    channels.set_setting(db, "fb_page_id", me["id"])
    posts = _graph(db, "GET", "me/posts", {"fields": "id,message,full_picture,permalink_url,created_time",
                                           "limit": limit_posts}).get("data", [])
    n_posts = n_comments = 0
    for p in posts:
        post = upsert_post(db, p["id"], p.get("message"), p.get("full_picture"), p.get("permalink_url"),
                           p.get("created_time"))
        n_posts += 1
        after = None
        for _ in range(10):  # up to 1000 comments per post
            params = {"fields": "id,message,from,created_time,parent{id},attachment{url,media}",
                      "filter": "stream", "order": "chronological", "limit": 100}
            if after:
                params["after"] = after
            res = _graph(db, "GET", f"{p['id']}/comments", params)
            for c in res.get("data", []):
                frm = c.get("from") or {}
                att = (c.get("attachment") or {}).get("url")
                upsert_comment(db, post, c["id"], (c.get("parent") or {}).get("id"), frm.get("id"),
                               frm.get("name"), c.get("message"), c.get("created_time"), att)
                n_comments += 1
            after = ((res.get("paging") or {}).get("cursors") or {}).get("after")
            if not (res.get("paging") or {}).get("next"):
                break
        db.commit()
    db.commit()
    return {"page": me.get("name"), "posts": n_posts, "comments": n_comments}


# ---------------------------------------------------------------- permissions
def visible_posts(user: User):
    s = select(FbPost)
    if not sees_all(user):
        mine = select(FbComment.post_id).where(FbComment.assignee_id == user.id)
        s = s.where(or_(FbPost.owner_id == user.id, FbPost.id.in_(mine)))
    return s


def can_handle(c: FbComment, user: User, db: Session):
    if sees_all(user) or c.assignee_id == user.id:
        return
    post = db.get(FbPost, c.post_id)
    if post and post.owner_id == user.id and c.assignee_id is None:
        return
    raise HTTPException(403, "Bình luận này chưa được giao cho bạn")


def require_lead(user: User):
    if not sees_all(user):
        raise HTTPException(403, "Chỉ quản lý hoặc trưởng nhóm được phân bổ")


def names(db: Session) -> dict:
    return {u.id: u.name for u in db.scalars(select(User))}


def comment_dict(c: FbComment, nm: dict) -> dict:
    d = to_dict(c)
    d["assignee_name"] = nm.get(c.assignee_id)
    d["replied_by_name"] = nm.get(c.replied_by)
    return d


def post_stats(db: Session, post_ids: list[int], user: User) -> dict:
    if not post_ids:
        return {}
    base = select(FbComment.post_id, func.count()).where(FbComment.post_id.in_(post_ids), FbComment.is_page.is_(False))
    total = dict(db.execute(base.group_by(FbComment.post_id)).all())
    pq = base.where(FbComment.status.in_(OPEN))
    pending = dict(db.execute(pq.group_by(FbComment.post_id)).all())
    unassigned = dict(db.execute(pq.where(FbComment.assignee_id.is_(None)).group_by(FbComment.post_id)).all())
    mine = dict(db.execute(pq.where(FbComment.assignee_id == user.id).group_by(FbComment.post_id)).all())
    return {i: {"comments": total.get(i, 0), "pending": pending.get(i, 0), "unassigned": unassigned.get(i, 0),
                "mine": mine.get(i, 0)} for i in post_ids}


# ---------------------------------------------------------------- API
class AssignIn(BaseModel):
    assignee_id: int | None = None


class BulkAssignIn(BaseModel):
    ids: list[int] = Field(min_length=1, max_length=500)
    assignee_id: int | None = None


class ReplyIn(BaseModel):
    text: str = Field(min_length=1, max_length=8000)


class StatusIn(BaseModel):
    status: str = Field(pattern="^(new|done)$")


@router.get("/counts")
def counts(user: User = Depends(current_user), db: Session = Depends(get_db)):
    q = select(func.count()).select_from(FbComment).where(FbComment.status.in_(OPEN), FbComment.is_page.is_(False))
    mine = db.scalar(q.where(FbComment.assignee_id == user.id)) or 0
    unassigned = db.scalar(q.where(FbComment.assignee_id.is_(None))) or 0 if sees_all(user) else 0
    return {"mine": mine, "unassigned": unassigned, "badge": mine + unassigned}


@router.get("/posts")
def list_posts(filter: str = "", q: str = "", user: User = Depends(current_user), db: Session = Depends(get_db)):
    s = visible_posts(user)
    if q:
        s = s.where(FbPost.message.ilike(f"%{q}%"))
    if filter == "unowned":
        s = s.where(FbPost.owner_id.is_(None))
    elif filter == "mine":
        mine = select(FbComment.post_id).where(FbComment.assignee_id == user.id)
        s = s.where(or_(FbPost.owner_id == user.id, FbPost.id.in_(mine)))
    posts = list(db.scalars(s.order_by(FbPost.created_time.desc()).limit(200)))
    stats = post_stats(db, [p.id for p in posts], user)
    nm = names(db)
    out = []
    for p in posts:
        d = {**to_dict(p), **stats.get(p.id, {}), "owner_name": nm.get(p.owner_id)}
        if filter == "pending" and not d.get("pending"):
            continue
        out.append(d)
    return out


@router.get("/posts/{pid}")
def get_post(pid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    post = db.get(FbPost, pid)
    if not post:
        raise HTTPException(404, "Không tìm thấy bài viết")
    full = sees_all(user) or post.owner_id == user.id
    cs = list(db.scalars(select(FbComment).where(FbComment.post_id == pid).order_by(FbComment.created_time)))
    if not full:
        mine = {c.fb_id for c in cs if c.assignee_id == user.id}
        if not mine:
            raise HTTPException(403, "Bạn không được giao bài viết này")
        keep = mine | {c.parent_fb_id for c in cs if c.fb_id in mine and c.parent_fb_id}
        cs = [c for c in cs if c.fb_id in keep or c.parent_fb_id in keep]
    nm = names(db)
    d = {**to_dict(post), **post_stats(db, [pid], user).get(pid, {}), "owner_name": nm.get(post.owner_id),
         "comments": [comment_dict(c, nm) for c in cs], "full_access": full}
    return d


@router.patch("/posts/{pid}")
def assign_post(pid: int, data: AssignIn, apply_existing: bool = True, user: User = Depends(current_user),
                db: Session = Depends(get_db)):
    require_lead(user)
    post = db.get(FbPost, pid)
    if not post:
        raise HTTPException(404)
    post.owner_id = data.assignee_id
    n = 0
    if apply_existing and data.assignee_id:
        for c in db.scalars(select(FbComment).where(FbComment.post_id == pid, FbComment.assignee_id.is_(None),
                                                    FbComment.is_page.is_(False), FbComment.status.in_(OPEN))):
            c.assignee_id = data.assignee_id
            n += 1
    db.commit()
    return {"ok": True, "assigned_comments": n}


@router.get("/comments")
def comment_queue(scope: str = "pending", user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Work queue of comments still waiting for a reply."""
    s = select(FbComment).where(FbComment.is_page.is_(False))
    if scope != "all":
        s = s.where(FbComment.status.in_(OPEN))
    if scope == "unassigned":
        require_lead(user)
        s = s.where(FbComment.assignee_id.is_(None))
    elif scope == "mine" or not sees_all(user):
        s = s.where(FbComment.assignee_id == user.id)
    cs = list(db.scalars(s.order_by(FbComment.created_time.desc()).limit(300)))
    posts = {p.id: p for p in db.scalars(select(FbPost).where(FbPost.id.in_({c.post_id for c in cs})))}
    nm = names(db)
    out = []
    for c in cs:
        d = comment_dict(c, nm)
        p = posts.get(c.post_id)
        d["post"] = {"id": p.id, "message": (p.message or "")[:200], "picture": p.picture} if p else None
        out.append(d)
    return out


@router.post("/comments/assign")
def bulk_assign(data: BulkAssignIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    if data.assignee_id and not db.get(User, data.assignee_id):
        raise HTTPException(400, "Nhân viên không tồn tại")
    n = 0
    for c in db.scalars(select(FbComment).where(FbComment.id.in_(data.ids), FbComment.is_page.is_(False))):
        c.assignee_id = data.assignee_id
        n += 1
    db.commit()
    return {"assigned": n}


@router.post("/comments/distribute")
def distribute(user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Share unassigned pending comments evenly among active sales staff (fewest open items first)."""
    require_lead(user)
    staff = list(db.scalars(select(User).where(User.active.is_(True), User.accept_chats.is_(True), User.role.in_(("sales", "leader")))))
    if not staff:
        raise HTTPException(400, "Chưa có nhân viên nào đang nhận tương tác")
    load = dict(db.execute(select(FbComment.assignee_id, func.count()).where(
        FbComment.status.in_(OPEN), FbComment.assignee_id.is_not(None)).group_by(FbComment.assignee_id)).all())
    load = {u.id: load.get(u.id, 0) for u in staff}
    n = 0
    for c in db.scalars(select(FbComment).where(FbComment.assignee_id.is_(None), FbComment.is_page.is_(False),
                                                FbComment.status.in_(OPEN)).order_by(FbComment.created_time)):
        uid = min(load, key=load.get)
        c.assignee_id = uid
        load[uid] += 1
        n += 1
    db.commit()
    return {"assigned": n}


@router.patch("/comments/{cid}")
def update_comment(cid: int, data: dict, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = db.get(FbComment, cid)
    if not c:
        raise HTTPException(404)
    if "assignee_id" in data:
        require_lead(user)
        c.assignee_id = int(data["assignee_id"]) if data["assignee_id"] else None
    if "status" in data:
        can_handle(c, user, db)
        if data["status"] not in ("new", "done"):
            raise HTTPException(400, "Trạng thái không hợp lệ")
        c.status = data["status"]
    db.commit()
    return comment_dict(c, names(db))


def _target(cid: int, user: User, db: Session) -> FbComment:
    c = db.get(FbComment, cid)
    if not c:
        raise HTTPException(404, "Không tìm thấy bình luận")
    can_handle(c, user, db)
    return c


@router.post("/comments/{cid}/reply")
def reply(cid: int, data: ReplyIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = _target(cid, user, db)
    try:
        res = _graph(db, "POST", f"{c.fb_id}/comments", json={"message": data.text})
    except channels.ChannelError as e:
        raise HTTPException(400, str(e))
    now = datetime.utcnow()
    thread_parent = c.parent_fb_id or c.fb_id  # Facebook keeps replies 1 level deep
    r = FbComment(fb_id=res.get("id") or f"local-{now.timestamp()}", post_id=c.post_id, parent_fb_id=thread_parent,
                  from_id=page_id(db), from_name="Trang", message=data.text, created_time=now, is_page=True,
                  status="replied", replied_by=user.id)
    db.add(r)
    c.status, c.replied_by, c.replied_at = "replied", user.id, now
    if c.assignee_id is None:
        c.assignee_id = user.id
    db.commit()
    return {"ok": True, "reply": comment_dict(r, names(db))}


@router.post("/comments/{cid}/private-reply")
def private_reply(cid: int, data: ReplyIn, user: User = Depends(current_user), db: Session = Depends(get_db)):
    """Send a Messenger message to the commenter (allowed once per comment, within 7 days)."""
    c = _target(cid, user, db)
    try:
        res = _graph(db, "POST", "me/messages", json={"recipient": {"comment_id": c.fb_id},
                                                      "message": {"text": data.text}})
    except channels.ChannelError as e:
        raise HTTPException(400, str(e))
    conv_id = None
    psid = res.get("recipient_id")
    if psid:
        existed = db.scalar(select(channels.Conversation.id).where(channels.Conversation.channel == "messenger",
                                                                   channels.Conversation.external_user_id == psid))
        channels.ingest(db, "messenger", psid, data.text, [], res.get("message_id"), None, direction="out")
        conv = db.scalar(select(channels.Conversation).where(channels.Conversation.channel == "messenger",
                                                             channels.Conversation.external_user_id == psid))
        if conv:
            if not existed or not conv.owner_id:
                conv.owner_id = c.assignee_id or user.id  # whoever handles the comment keeps the chat
            if c.from_name and conv.name and conv.name.startswith("Khách "):
                conv.name = c.from_name
            if c.lead_id and not conv.lead_id:
                conv.lead_id = c.lead_id
            conv_id = conv.id
    if c.status == "new":
        c.status, c.replied_by, c.replied_at = "replied", user.id, datetime.utcnow()
    db.commit()
    return {"ok": True, "conversation_id": conv_id}


@router.post("/comments/{cid}/hide")
def hide(cid: int, hidden: bool = True, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = _target(cid, user, db)
    try:
        _graph(db, "POST", c.fb_id, {"is_hidden": "true" if hidden else "false"})
    except channels.ChannelError as e:
        raise HTTPException(400, str(e))
    c.status = "hidden" if hidden else "new"
    db.commit()
    return {"ok": True}


@router.post("/comments/{cid}/lead")
def comment_to_lead(cid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = _target(cid, user, db)
    if c.lead_id:
        return {"lead_id": c.lead_id}
    lead = Lead(name=c.from_name or "Khách bình luận", source="Facebook", need=c.message,
                owner_id=c.assignee_id or user.id)
    db.add(lead)
    db.flush()
    c.lead_id = lead.id
    db.add(Activity(kind="system", related_type="lead", related_id=lead.id, user_id=user.id,
                    content=f"Tạo từ bình luận Facebook: {(c.message or '')[:300]}"))
    db.commit()
    return {"lead_id": lead.id}


@router.post("/comments/{cid}/suggest")
def suggest(cid: int, user: User = Depends(current_user), db: Session = Depends(get_db)):
    c = _target(cid, user, db)
    post = db.get(FbPost, c.post_id)
    thread = db.scalars(select(FbComment).where(or_(FbComment.fb_id == (c.parent_fb_id or c.fb_id),
                                                    FbComment.parent_fb_id == (c.parent_fb_id or c.fb_id)))
                        .order_by(FbComment.created_time))
    ctx = {"bai_viet": (post.message or "")[:1500] if post else "",
           "chuoi_binh_luan": [{"tu": "trang" if x.is_page else (x.from_name or "khach"), "noi_dung": x.message}
                               for x in thread],
           "can_tra_loi": c.message}
    try:
        return {"text": ai.suggest_comment_reply(ctx)}
    except ai.AIError as e:
        raise HTTPException(400, str(e))


@router.post("/sync")
def sync_now(user: User = Depends(current_user), db: Session = Depends(get_db)):
    require_lead(user)
    try:
        return sync(db)
    except channels.ChannelError as e:
        raise HTTPException(400, str(e))
