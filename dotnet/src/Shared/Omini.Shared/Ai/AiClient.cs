using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Web;

namespace Omini.Shared.Ai;

public class AiError(string msg) : Exception(msg);

/// <summary>
/// Trợ lý AI (Claude API, SDK Anthropic chính thức). Khóa / model / bật-tắt lưu trong system.settings
/// (Kênh kết nối → Trí tuệ nhân tạo), dự phòng biến môi trường ANTHROPIC_API_KEY. Giống ai.py của bản Python.
/// </summary>
public class AiClient(AppDb db, IHttpClientFactory http)
{
    public static string DefaultModel => Environment.GetEnvironmentVariable("AI_MODEL") ?? "claude-opus-5-5";
    public static readonly Dictionary<string, string> Models = new()
    {
        ["claude-opus-5-5"] = "Claude Opus 5.5 — thông minh nhất (khuyên dùng)",
        ["claude-sonnet-5-5"] = "Claude Sonnet 5.5 — cân bằng tốc độ & chi phí",
        ["claude-haiku-5-5"] = "Claude Haiku 5.5 — nhanh, rẻ nhất",
    };
    static readonly HashSet<string> FallbackModels = ["claude-opus-5-5", "claude-sonnet-5-5"];

    public const string System = "Bạn là trợ lý bán hàng trong một phần mềm CRM tại Việt Nam. Luôn trả lời bằng tiếng Việt, ngắn gọn, thực tế.";

    Dictionary<string, string?>? _conf;

    async Task<Dictionary<string, string?>> Conf()
    {
        if (_conf is not null) return _conf;
        string[] keys = ["ai_api_key", "ai_model", "ai_enabled"];
        _conf = await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, s => s.Value);
        return _conf;
    }

    public async Task<string?> ApiKey() => (await Conf()).GetValueOrDefault("ai_api_key") is { Length: > 0 } k ? k : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
    public async Task<string> Model() => (await Conf()).GetValueOrDefault("ai_model") is { Length: > 0 } m ? m : DefaultModel;

    /// <summary>Nguồn khóa: "crm", "env" hoặc "".</summary>
    public async Task<string> Source()
    {
        if ((await Conf()).GetValueOrDefault("ai_api_key") is { Length: > 0 }) return "crm";
        return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN")) ? "env" : "";
    }

    public async Task<bool> Enabled()
    {
        if ((await Conf()).GetValueOrDefault("ai_enabled") == "0") return false;
        return !string.IsNullOrEmpty(await ApiKey()) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN"));
    }

    async Task<AnthropicClient> Client()
    {
        var key = await ApiKey();
        var hc = http.CreateClient("ai"); // mỗi lệnh gọi được ghi vào connection/channel-api.log
        return string.IsNullOrEmpty(key) ? new AnthropicClient { HttpClient = hc } : new AnthropicClient { ApiKey = key, HttpClient = hc };
    }

    /// <summary>Kiểm tra khóa và model mà không tốn token (Models API).</summary>
    public async Task<string> Test()
    {
        if (string.IsNullOrEmpty(await ApiKey()) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN")))
            throw new AiError("Chưa nhập API key");
        var model = await Model();
        try
        {
            var m = await (await Client()).Models.Retrieve(model);
            return string.IsNullOrEmpty(m.DisplayName) ? m.ID : m.DisplayName;
        }
        catch (AnthropicUnauthorizedException) { throw new AiError("API key không hợp lệ"); }
        catch (AnthropicForbiddenException) { throw new AiError("API key không có quyền dùng model này"); }
        catch (AnthropicNotFoundException) { throw new AiError($"Không tìm thấy model {model}"); }
        catch (AnthropicApiException e) { throw new AiError($"Lỗi AI ({(int)e.StatusCode})"); }
        catch (AnthropicIOException) { throw new AiError("Không kết nối được tới api.anthropic.com"); }
        catch (HttpRequestException) { throw new AiError("Không kết nối được tới api.anthropic.com"); }
    }

    public async Task<string> Ask(string system, string prompt, int maxTokens = 4000, JsonObject? schema = null)
    {
        if (!await Enabled())
            throw new AiError("AI chưa được bật — Quản trị viên vào Kênh kết nối → Trí tuệ nhân tạo để nhập API key");
        var model = await Model();
        var oc = new BetaOutputConfig { Effort = Effort.Low };
        if (schema is not null)
            oc = new BetaOutputConfig
            {
                Effort = Effort.Low,
                Format = new BetaJsonOutputFormat { Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(schema.ToJsonString())! },
            };
        var p = new MessageCreateParams
        {
            Model = model,
            MaxTokens = maxTokens,
            System = system,
            Messages = [new BetaUserMessageParam { Content = prompt }],
            OutputConfig = oc,
        };
        if (FallbackModels.Contains(model))
            p = p with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };
        BetaMessage resp;
        try
        {
            resp = await (await Client()).Beta.Messages.Create(p);
        }
        catch (AnthropicUnauthorizedException) { throw new AiError("API key không hợp lệ"); }
        catch (AnthropicRateLimitException) { throw new AiError("Vượt giới hạn gọi AI, thử lại sau"); }
        catch (AnthropicApiException e) { throw new AiError($"Lỗi AI ({(int)e.StatusCode})"); }
        catch (AnthropicIOException) { throw new AiError("Không kết nối được tới dịch vụ AI"); }
        catch (HttpRequestException) { throw new AiError("Không kết nối được tới dịch vụ AI"); }
        if (resp.StopReason == "refusal") throw new AiError("AI từ chối xử lý yêu cầu này");
        return string.Concat(resp.Content.Select(b => b.TryPickText(out var t) ? t.Text : "")).Trim();
    }

    static string Js(object o) => J.Dumps(o);

    public async Task<JsonObject> ScoreLead(object lead)
    {
        var schema = JsonNode.Parse("""
            {"type":"object","properties":{"score":{"type":"integer","description":"0-100"},"reason":{"type":"string"},
             "next_action":{"type":"string"}},"required":["score","reason","next_action"],"additionalProperties":false}
            """)!.AsObject();
        var text = await Ask(System, "Chấm điểm khả năng chuyển đổi (0-100) của lead sau, giải thích lý do trong 1-2 câu " +
                                     "và đề xuất hành động tiếp theo.\n\n" + Js(lead), 2000, schema);
        var data = JsonNode.Parse(text)!.AsObject();
        data["score"] = Math.Clamp(data.Int("score") ?? 0, 0, 100);
        return data;
    }

    public Task<string> DraftEmail(object ctx, string purpose) => Ask(System,
        $"Soạn email gửi khách hàng với mục đích: {purpose}\nThông tin khách hàng và lịch sử tương tác:\n" + Js(ctx) +
        "\n\nTrả về dòng đầu là 'Tiêu đề: ...', sau đó là nội dung email lịch sự, chuyên nghiệp.");

    public Task<string> Summarize(object ctx) => Ask(System,
        "Tóm tắt tình hình khách hàng/cơ hội sau thành vài gạch đầu dòng, nêu rủi ro và bước tiếp theo nên làm:\n" + Js(ctx));

    public Task<string> AskAssistant(string question, object snapshot) => Ask(System,
        "Dữ liệu tổng quan CRM hiện tại:\n" + Js(snapshot) + $"\n\nCâu hỏi của người dùng: {question}");

    public Task<string> SuggestReply(object ctx) => Ask(System + " Bạn đang giúp nhân viên trả lời tin nhắn khách trên Zalo/Messenger.",
        "Dựa vào hội thoại dưới đây, viết MỘT tin nhắn trả lời tiếp theo cho khách: thân thiện, ngắn gọn (tối đa 3 câu), " +
        "xưng 'em' gọi 'anh/chị', không bịa giá hay thông tin không có. Chỉ trả về nội dung tin nhắn.\n\n" + Js(ctx), 1500);

    public Task<string> SuggestCommentReply(object ctx) => Ask(System + " Bạn đang giúp nhân viên trả lời bình luận công khai trên bài viết Fanpage Facebook.",
        "Dựa vào nội dung bài viết và chuỗi bình luận dưới đây, viết MỘT bình luận trả lời công khai cho khách: thân thiện, " +
        "ngắn gọn (tối đa 2-3 câu), xưng 'em' gọi 'anh/chị', không bịa giá hay thông tin không có trong bài viết; nếu khách hỏi " +
        "giá/thông tin riêng thì mời khách xem tin nhắn hoặc để lại số điện thoại. Chỉ trả về nội dung bình luận.\n\n" + Js(ctx), 1500);
}
