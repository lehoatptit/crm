// omnichannel-service: hộp thư hợp nhất, phân bổ (routing), case/phiếu/khảo sát, Fanpage, chat nội bộ,
// trạng thái & giám sát nhân viên, cài đặt kênh (schema omni + social).
using Omini.Conversations;
using Omini.Omnichannel;
using Omini.Shared.Ai;
using Omini.Shared.Web;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("omnichannel");
builder.Services.AddScoped<AiClient>();
builder.Services.AddScoped<OmniCore>();
var app = builder.Build();
app.UseOmini();
var api = app.MapGroup("/api");
ConversationApi.Map(api);
AdminApi.Map(api);
FacebookApi.Map(api);
FanpageApi.Map(api);
app.Run();
