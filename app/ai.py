"""AI helpers powered by the Claude API. Disabled gracefully when no key is set."""
import json
import os
import time

DEFAULT_MODEL = os.getenv("AI_MODEL", "claude-opus-5-5")
MODELS = {
    "claude-opus-5-5": "Claude Opus 5.5 — thông minh nhất (khuyên dùng)",
    "claude-sonnet-5-5": "Claude Sonnet 5.5 — cân bằng tốc độ & chi phí",
    "claude-haiku-5-5": "Claude Haiku 5.5 — nhanh, rẻ nhất",
}
# Models that support server-side refusal fallbacks.
_FALLBACK_MODELS = {"claude-opus-5-5", "claude-sonnet-5-5"}

# Settings are stored in the database (Kênh kết nối → AI) and fall back to .env.
# Cached briefly so every worker process picks up changes within a few seconds.
_cache = {"at": 0.0, "key": None, "model": None, "on": None}
_client = None
_client_key = None


def _conf() -> dict:
    now = time.monotonic()
    if now - _cache["at"] > 10:
        key = model = on = None
        try:
            from .db import SessionLocal, Setting
            with SessionLocal() as db:
                rows = {r.key: r.value for r in db.query(Setting).filter(Setting.key.in_(["ai_api_key", "ai_model", "ai_enabled"]))}
            key, model, on = rows.get("ai_api_key"), rows.get("ai_model"), rows.get("ai_enabled")
        except Exception:
            pass
        _cache.update(at=now, key=key, model=model, on=on)
    return _cache


def reload():
    _cache["at"] = 0.0


def api_key() -> str | None:
    return _conf()["key"] or os.getenv("ANTHROPIC_API_KEY")


def model() -> str:
    return _conf()["model"] or DEFAULT_MODEL


def source() -> str:
    """Where the credential comes from: 'crm', 'env' or ''."""
    if _conf()["key"]:
        return "crm"
    return "env" if (os.getenv("ANTHROPIC_API_KEY") or os.getenv("ANTHROPIC_AUTH_TOKEN")) else ""


def enabled() -> bool:
    if _conf()["on"] == "0":
        return False
    return bool(api_key() or os.getenv("ANTHROPIC_AUTH_TOKEN"))


def _get_client():
    global _client, _client_key
    key = api_key()
    if _client is None or key != _client_key:
        import anthropic
        from .chatlog import http_client  # each call is logged to connection/channel-api.log
        hc = http_client("ai", 600)
        _client = anthropic.Anthropic(api_key=key, http_client=hc) if key else anthropic.Anthropic(http_client=hc)
        _client_key = key
    return _client


class AIError(Exception):
    pass


def test() -> str:
    """Check the key and model without spending tokens (Models API)."""
    if not (api_key() or os.getenv("ANTHROPIC_AUTH_TOKEN")):
        raise AIError("Chưa nhập API key")
    import anthropic
    try:
        m = _get_client().models.retrieve(model())
    except anthropic.AuthenticationError:
        raise AIError("API key không hợp lệ")
    except anthropic.PermissionDeniedError:
        raise AIError("API key không có quyền dùng model này")
    except anthropic.NotFoundError:
        raise AIError(f"Không tìm thấy model {model()}")
    except anthropic.APIStatusError as e:
        raise AIError(f"Lỗi AI ({e.status_code})")
    except anthropic.APIConnectionError:
        raise AIError("Không kết nối được tới api.anthropic.com")
    return getattr(m, "display_name", None) or m.id


def _ask(system: str, prompt: str, max_tokens: int = 4000, schema: dict | None = None) -> str:
    if not enabled():
        raise AIError("AI chưa được bật — Quản trị viên vào Kênh kết nối → Trí tuệ nhân tạo để nhập API key")
    import anthropic
    output_config = {"effort": "low"}
    if schema:
        output_config["format"] = {"type": "json_schema", "schema": schema}
    mdl = model()
    extra = {"betas": ["server-side-fallback-2026-07-01"], "fallbacks": "default"} if mdl in _FALLBACK_MODELS else {}
    try:
        resp = _get_client().beta.messages.create(
            model=mdl,
            max_tokens=max_tokens,
            system=system,
            messages=[{"role": "user", "content": prompt}],
            output_config=output_config,
            **extra,
        )
    except anthropic.AuthenticationError:
        raise AIError("API key không hợp lệ")
    except anthropic.RateLimitError:
        raise AIError("Vượt giới hạn gọi AI, thử lại sau")
    except anthropic.APIStatusError as e:
        raise AIError(f"Lỗi AI ({e.status_code})")
    except anthropic.APIConnectionError:
        raise AIError("Không kết nối được tới dịch vụ AI")
    if resp.stop_reason == "refusal":
        raise AIError("AI từ chối xử lý yêu cầu này")
    return "".join(b.text for b in resp.content if b.type == "text").strip()


SYSTEM = ("Bạn là trợ lý bán hàng trong một phần mềm CRM tại Việt Nam. "
          "Luôn trả lời bằng tiếng Việt, ngắn gọn, thực tế.")


def score_lead(lead: dict) -> dict:
    schema = {
        "type": "object",
        "properties": {
            "score": {"type": "integer", "description": "0-100"},
            "reason": {"type": "string"},
            "next_action": {"type": "string"},
        },
        "required": ["score", "reason", "next_action"],
        "additionalProperties": False,
    }
    text = _ask(
        SYSTEM,
        "Chấm điểm khả năng chuyển đổi (0-100) của lead sau, giải thích lý do trong 1-2 câu "
        "và đề xuất hành động tiếp theo.\n\n" + json.dumps(lead, ensure_ascii=False, default=str),
        max_tokens=2000, schema=schema,
    )
    data = json.loads(text)
    data["score"] = max(0, min(100, int(data["score"])))
    return data


def draft_email(context: dict, purpose: str) -> str:
    return _ask(
        SYSTEM,
        f"Soạn email gửi khách hàng với mục đích: {purpose}\n"
        "Thông tin khách hàng và lịch sử tương tác:\n"
        + json.dumps(context, ensure_ascii=False, default=str)
        + "\n\nTrả về dòng đầu là 'Tiêu đề: ...', sau đó là nội dung email lịch sự, chuyên nghiệp.",
    )


def summarize(context: dict) -> str:
    return _ask(
        SYSTEM,
        "Tóm tắt tình hình khách hàng/cơ hội sau thành vài gạch đầu dòng, "
        "nêu rủi ro và bước tiếp theo nên làm:\n" + json.dumps(context, ensure_ascii=False, default=str),
    )


def ask_assistant(question: str, snapshot: dict) -> str:
    return _ask(
        SYSTEM,
        "Dữ liệu tổng quan CRM hiện tại:\n" + json.dumps(snapshot, ensure_ascii=False, default=str)
        + f"\n\nCâu hỏi của người dùng: {question}",
    )


def suggest_reply(context: dict) -> str:
    return _ask(
        SYSTEM + " Bạn đang giúp nhân viên trả lời tin nhắn khách trên Zalo/Messenger.",
        "Dựa vào hội thoại dưới đây, viết MỘT tin nhắn trả lời tiếp theo cho khách: thân thiện, "
        "ngắn gọn (tối đa 3 câu), xưng 'em' gọi 'anh/chị', không bịa giá hay thông tin không có. "
        "Chỉ trả về nội dung tin nhắn.\n\n" + json.dumps(context, ensure_ascii=False, default=str),
        max_tokens=1500,
    )


def suggest_comment_reply(context: dict) -> str:
    return _ask(
        SYSTEM + " Bạn đang giúp nhân viên trả lời bình luận công khai trên bài viết Fanpage Facebook.",
        "Dựa vào nội dung bài viết và chuỗi bình luận dưới đây, viết MỘT bình luận trả lời công khai cho khách: "
        "thân thiện, ngắn gọn (tối đa 2-3 câu), xưng 'em' gọi 'anh/chị', không bịa giá hay thông tin không có "
        "trong bài viết; nếu khách hỏi giá/thông tin riêng thì mời khách xem tin nhắn hoặc để lại số điện thoại. "
        "Chỉ trả về nội dung bình luận.\n\n" + json.dumps(context, ensure_ascii=False, default=str),
        max_tokens=1500,
    )
