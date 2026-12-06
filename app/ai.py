"""AI helpers powered by the Claude API. Disabled gracefully when no key is set."""
import json
import os

MODEL = os.getenv("AI_MODEL", "claude-opus-5-5")

_client = None


def enabled() -> bool:
    return bool(os.getenv("ANTHROPIC_API_KEY") or os.getenv("ANTHROPIC_AUTH_TOKEN"))


def _get_client():
    global _client
    if _client is None:
        import anthropic
        _client = anthropic.Anthropic()
    return _client


class AIError(Exception):
    pass


def _ask(system: str, prompt: str, max_tokens: int = 4000, schema: dict | None = None) -> str:
    if not enabled():
        raise AIError("Chưa cấu hình ANTHROPIC_API_KEY trên server")
    import anthropic
    output_config = {"effort": "low"}
    if schema:
        output_config["format"] = {"type": "json_schema", "schema": schema}
    try:
        resp = _get_client().beta.messages.create(
            model=MODEL,
            max_tokens=max_tokens,
            system=system,
            messages=[{"role": "user", "content": prompt}],
            output_config=output_config,
            betas=["server-side-fallback-2026-07-01"],
            fallbacks="default",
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
