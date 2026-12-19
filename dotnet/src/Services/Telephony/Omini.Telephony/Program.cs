// telephony-service: kênh gọi điện qua tổng đài Asterisk / FreePBX (AMI).
// - Theo dõi sự kiện cuộc gọi (đổ chuông, nghe máy, kết thúc, ghi âm) → bảng voice.calls + hội thoại/case kênh "call"
// - API /api/calls: lịch sử, popup cuộc gọi đến, gọi ra (click-to-call), nghe ghi âm, báo cáo, cấu hình tổng đài & máy lẻ
using Omini.Conversations;
using Omini.Shared.Ai;
using Omini.Shared.Web;
using Omini.Telephony;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("telephony");
builder.Services.AddScoped<AiClient>();
builder.Services.AddScoped<OmniCore>();
if (Environment.GetEnvironmentVariable("RUN_TRACKER") != "0") builder.Services.AddHostedService<Tracker>();
var app = builder.Build();
app.UseOmini();
CallsApi.Map(app.MapGroup("/api"));
TelesaleApi.Map(app.MapGroup("/api"));
TelesaleReports.Map(app.MapGroup("/api"));
app.Run();
