"use strict";
/* Omnichannel workspace: unified inbox, routing supervisor, internal chat, quick replies, channel setup.
   Loaded before app.js; uses its helpers ($, api, icon, avatar, ...) at call time. */

const CHN = {
  zalo: { label: "Zalo OA", short: "Z", cls: "ch-zalo" },
  messenger: { label: "Messenger", short: "M", cls: "ch-messenger" },
  whatsapp: { label: "WhatsApp", short: "W", cls: "ch-whatsapp" },
  email: { label: "Email", short: "@", cls: "ch-email" },
  sms: { label: "SMS", short: "S", cls: "ch-sms" },
  call: { label: "Cuộc gọi", short: "☎", cls: "ch-call" },
  web: { label: "Chat website", short: "W", cls: "ch-web" },
  app: { label: "Chat ứng dụng", short: "A", cls: "ch-app" },
};
const PRIO = { 0: "Thấp", 1: "Bình thường", 2: "Cao", 3: "Khẩn cấp" };
const PRIO_PILL = { 0: "low", 1: "normal", 2: "qualified", 3: "lost" };
const PRESENCE = { online: "Sẵn sàng", busy: "Bận", offline: "Ngoại tuyến", away: "Bận" };
/* làm mới tối đa 1 lần / 1,5 giây khi nhiều sự kiện dồn dập */
function rtThrottle(fn, gap = 1500) {
  const now = Date.now(), last = fn._rtAt || 0;
  clearTimeout(fn._rtT);
  if (now - last >= gap) { fn._rtAt = now; fn(); } else fn._rtT = setTimeout(() => { fn._rtAt = Date.now(); fn(); }, gap - (now - last));
}
const presLabel = (p, reason) => (PRESENCE[p] || p) + (p === "busy" && reason ? " · " + reason : "");
const VIEWS = { mine: "Của tôi", queue: "Hàng đợi", waiting: "Chờ phản hồi", overdue: "Quá hạn SLA", open: "Đang mở", closed: "Đã đóng", all: "Tất cả" };
const dur = (sec) => { sec = Math.abs(Math.round(sec)); return sec < 60 ? sec + " giây" : sec < 3600 ? Math.round(sec / 60) + " phút" : sec < 86400 ? (sec / 3600).toFixed(1).replace(".0", "") + " giờ" : Math.round(sec / 86400) + " ngày"; };
function slaChip(c) {
  if (!c.sla_due_at || c.status === "closed") return "";
  const left = (parseDt(c.sla_due_at) - Date.now()) / 1000;
  if (left < 0) return `<span class="sla bad" title="Quá hạn cam kết phản hồi">${icon("clock", "sm")}Quá ${dur(left)}</span>`;
  return `<span class="sla ${left < 300 ? "warn" : ""}" title="Thời gian còn lại để phản hồi theo SLA">${icon("clock", "sm")}${dur(left)}</span>`;
}
const fsize = (n) => (n == null ? "" : n < 1024 ? n + " B" : n < 1048576 ? Math.round(n / 1024) + " KB" : (n / 1048576).toFixed(1).replace(".0", "") + " MB");
const extOf = (name) => ((name || "").split(".").pop() || "").slice(0, 4).toUpperCase();
const stars = (n) => `<span class="stars" title="${n}/5">${"★".repeat(n)}<i>${"☆".repeat(5 - n)}</i></span>`;
function attHtml(a, failed) {
  if (a.type === "call" && typeof callAttHtml === "function") return callAttHtml(a);
  if (a.type === "survey") return failed ? `<div class="att-survey bad">${icon("star", "sm")}Khảo sát chưa gửi được tới khách</div>` : `<div class="att-survey">${icon("star", "sm")}Đã gửi khảo sát mức độ hài lòng</div>`;
  const u = a.url;
  const label = a.name || { image: "Hình ảnh", file: "Tệp", audio: "Âm thanh", video: "Video", sticker: "Sticker" }[a.type] || "Đính kèm";
  if (!u) return `<span class="att-missing">[${esc(label)}]</span>`;
  if (["image", "sticker", "gif"].includes(a.type)) return `<a class="att-img" href="${esc(u)}" target="_blank" rel="noopener"><img src="${esc(u)}" alt="${esc(a.name || "")}" loading="lazy" referrerpolicy="no-referrer" onerror="this.parentNode.replaceWith('[Hình ảnh]')"></a>`;
  if (a.type === "video") return `<video class="att-media" src="${esc(u)}" controls preload="metadata"></video>`;
  if (a.type === "audio") return `<audio class="att-media" src="${esc(u)}" controls preload="none"></audio>`;
  const text = a.kind === "text";
  return `<div class="att-file"><span class="fext ${text ? "txt" : ""}">${esc(extOf(a.name) || "FILE")}</span><div class="fmeta"><b title="${esc(label)}">${esc(label)}</b><small>${fsize(a.size)}${fsize(a.size) ? " · " : ""}${text ? "Tệp văn bản" : "Tệp đính kèm"}</small></div>
    ${text ? `<button type="button" class="btn xs" data-preview="${esc(u)}" data-name="${esc(label)}">Xem</button>` : ""}<a class="btn xs" href="${esc(u)}" target="_blank" rel="noopener" download>${icon("download", "sm")}</a></div>`;
}
async function previewText(url, name) {
  const c = openModal(`<div class="m-head"><h2>${esc(name)}</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div><div class="m-body"><pre class="txt-preview">Đang tải...</pre></div>
    <div class="m-foot"><a class="btn" href="${esc(url)}" download>${icon("download", "sm")}Tải xuống</a><button class="btn primary" data-close>Đóng</button></div>`, true);
  try {
    const r = await fetch(url); const t = await r.text();
    $(".txt-preview", c).textContent = t.length > 200000 ? t.slice(0, 200000) + "\n… (đã cắt bớt, tải xuống để xem đầy đủ)" : t;
  } catch (e) { $(".txt-preview", c).textContent = "Không đọc được tệp: " + e.message; }
}
document.addEventListener("click", (e) => { const b = e.target.closest("[data-preview]"); if (b) previewText(b.dataset.preview, b.dataset.name); });

function closeCaseModal(c, done) {
  const o = c.close_options || { categories: [], results: { resolved: "Đã giải quyết" }, note_required: true, survey_enabled: true };
  const nIn = (c.messages || []).filter((m) => m.direction === "in").length, nOut = (c.messages || []).filter((m) => m.direction === "out").length;
  const card = openModal(`<form id="ccf"><div class="m-head"><h2>Đóng case & lưu phiếu hỗ trợ</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="m-body"><div class="case-sum">${avatar(c.name, c.avatar, "sm", c.channel)}<div><b class="cs-name">${esc(c.name)}</b><small>${CHN[c.channel]?.label || c.channel}${c.session_code ? ` · Phiên <b>${c.session_code}</b>` : ""} · ${nIn} tin khách / ${nOut} tin trả lời</small></div></div>
    <div class="form">
      <label>Phân loại case<select name="category"><option value="">— Chọn phân loại —</option>${o.categories.map((x) => `<option>${esc(x)}</option>`).join("")}</select></label>
      <label>Kết quả xử lý<select name="result">${opts(o.results, "resolved")}</select></label>
      <label class="full"><span>Ghi chú nội dung hỗ trợ${o.note_required ? ' <span style="color:var(--bad)">*</span>' : ""}</span><textarea name="note" ${o.note_required ? "required" : ""} maxlength="4000" style="min-height:110px" placeholder="Khách cần gì, đã tư vấn / xử lý những gì, việc cần theo dõi tiếp..."></textarea></label>
      <label class="switch full"><input type="checkbox" name="survey" ${o.survey_enabled ? "checked" : ""}>Gửi khảo sát mức độ hài lòng (1–5 sao) cho khách</label>
    </div><p class="muted" style="font-size:12px;margin:10px 0 0">Mỗi case có đúng một phiếu hỗ trợ với mã riêng. Phiếu được lưu vào hệ thống và hiển thị trong menu Báo cáo.</p></div>
    <div class="m-foot"><button type="button" class="btn" data-close>Hủy</button><button class="btn primary">${icon("check", "sm")}Đóng case & lưu phiếu</button></div></form>`);
  $("textarea", card).focus();
  $("#ccf", card).onsubmit = (e) => {
    e.preventDefault();
    const f = e.target;
    busy(e.submitter, async () => {
      const r = await api("POST", `/conversations/${c.id}/close`, { category: f.category.value || null, result: f.result.value, note: f.note.value, send_survey: f.survey.checked });
      closeModal();
      toast(`Đã lưu phiếu ${r.ticket.code}${r.survey ? (r.survey.send_status === "ok" ? " · đã gửi khảo sát" : " · gửi khảo sát lỗi") : ""}`, r.survey && r.survey.send_status !== "ok");
      done && done(r);
    });
  };
}
function ticketModal(sess, c, done) {
  const t = sess.ticket, o = c.close_options || { categories: [], results: {} };
  const cats = Object.fromEntries([...(o.categories || []), ...(t.category ? [t.category] : [])].map((x) => [x, x]));
  const canEdit = isManager() || t.agent_id === S.me.id || t.created_by === S.me.id;
  const sv = sess.survey;
  const info = `<div class="kv-mini" style="margin-bottom:12px"><span>Mã phiếu</span><b>${t.code}</b><span>Phiên</span><b>${sess.code}</b><span>Nhân viên</span><b>${esc(t.agent_name || "—")}</b><span>Lập lúc</span><b>${fmtTime(t.created_at)} · ${esc(t.created_by_name || "")}</b>
    ${t.updated_at ? `<span>Sửa lúc</span><b>${fmtTime(t.updated_at)} · ${esc(t.updated_by_name || "")}</b>` : ""}<span>Khảo sát</span><b>${sv ? (sv.score ? stars(sv.score) + (sv.comment ? ` “${esc(sv.comment)}”` : "") : sv.send_status === "ok" ? "Chờ khách đánh giá" : "Gửi lỗi: " + esc(sv.send_error || "")) : "Không gửi"}</b></div>`;
  if (!canEdit) {
    openModal(`<div class="m-head"><h2>Phiếu hỗ trợ ${t.code}</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div><div class="m-body">${info}
      <div class="kv-mini"><span>Phân loại</span><b>${esc(t.category || "—")}</b><span>Kết quả</span><b>${esc(t.result_label)}</b></div><p style="white-space:pre-wrap">${esc(t.note || "")}</p></div>`);
    return;
  }
  const card = openModal(`<form id="tkf"><div class="m-head"><h2>Phiếu hỗ trợ ${t.code}</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div><div class="m-body">${info}<div class="form">
    <label>Phân loại<select name="category"><option value="">— Không phân loại —</option>${opts(cats, t.category)}</select></label>
    <label>Kết quả<select name="result">${opts({ ...o.results, ...(t.result === "auto" ? { auto: t.result_label } : {}) }, t.result)}</select></label>
    <label class="full">Ghi chú<textarea name="note" style="min-height:110px">${esc(t.note || "")}</textarea></label></div></div>
    <div class="m-foot"><button type="button" class="btn" data-close>Đóng</button><button class="btn primary">Lưu phiếu</button></div></form>`);
  $("#tkf", card).onsubmit = (e) => {
    e.preventDefault(); const f = e.target;
    busy(e.submitter, async () => { await api("PUT", `/tickets/${t.id}`, { category: f.category.value, result: f.result.value, note: f.note.value }); closeModal(); toast("Đã cập nhật phiếu " + t.code); done && done(); });
  };
}

const fillVars = (t, conv) => t.replaceAll("{ten_khach}", conv?.name || "anh/chị").replaceAll("{ten_nhan_vien}", S.me.name);
const agentOpts = (val, empty = "— Hàng đợi (chưa giao) —") => `<option value="">${empty}</option>` + S.users.filter((u) => u.active).map((u) => `<option value="${u.id}" ${u.id === val ? "selected" : ""}>${esc(u.name)}</option>`).join("");
async function loadTeams() { S.teams = await api("GET", "/teams").catch(() => S.teams || []); return S.teams; }
const teamOpts = (val, empty = "— Không nhóm —") => `<option value="">${empty}</option>` + (S.teams || []).map((t) => `<option value="${t.id}" ${t.id === val ? "selected" : ""}>${esc(t.name)}</option>`).join("");
async function loadQuick() { S.quick = await api("GET", "/quick-replies").catch(() => S.quick || []); return S.quick; }

/* ------------------------------------------------------------ presence */
function renderPresence() {
  const box = $("#presence");
  if (!box || !S.me) return;
  const p = S.me.presence === "away" ? "busy" : S.me.presence || "offline";
  const dot = $("#meDot");
  if (dot) { dot.className = "pdot " + p; dot.title = presLabel(p, S.me.presence_reason); }
  const reasons = S.busyReasons || ["Nghỉ trưa", "Nghỉ giải lao", "Đang họp", "Đào tạo", "Đang gọi điện cho khách", "Xử lý công việc khác"];
  box.innerHTML = `<button class="pres-btn" id="presBtn" title="Trạng thái làm việc"><span class="pdot ${p}"></span><span class="pres-txt">${esc(presLabel(p, S.me.presence_reason))}</span>${icon("right", "sm rot")}</button>
    <div class="pres-menu hidden" id="presMenu">
      <button data-p="online"><span class="pdot online"></span><div><b>Sẵn sàng</b><small>Nhận tương tác mới, nhận thông báo khách mới</small></div></button>
      <div class="pres-sub"><div class="pres-h"><span class="pdot busy"></span><b>Bận</b><small>— chọn lý do</small></div>
        ${reasons.map((r) => `<button data-busy="${esc(r)}" class="${p === "busy" && S.me.presence_reason === r ? "on" : ""}">${esc(r)}</button>`).join("")}
        <form id="busyOther" class="busy-other"><input name="r" placeholder="Lý do khác..." maxlength="120"><button class="btn sm">OK</button></form></div>
      <button data-p="offline"><span class="pdot offline"></span><div><b>Ngoại tuyến</b><small>Không nhận tương tác; khách đang chờ của bạn có thể được chuyển</small></div></button>
    </div>`;
  const set = async (status, reason) => {
    const r = await api("POST", "/me/presence", { status, reason }).catch(fail);
    if (r) { S.me.presence = r.presence; S.me.presence_reason = r.reason; S.me.presence_since = r.since; renderPresence(); toast("Trạng thái: " + presLabel(r.presence, r.reason)); }
  };
  $("#presBtn").onclick = (e) => { e.stopPropagation(); $("#presMenu").classList.toggle("hidden"); };
  $("#presMenu").onclick = (e) => e.stopPropagation();
  $$("#presMenu [data-p]").forEach((b) => (b.onclick = () => set(b.dataset.p)));
  $$("#presMenu [data-busy]").forEach((b) => (b.onclick = () => set("busy", b.dataset.busy)));
  $("#busyOther").onsubmit = (e) => { e.preventDefault(); const r = e.target.r.value.trim(); if (r) set("busy", r); };
  document.addEventListener("click", () => $("#presMenu")?.classList.add("hidden"), { once: true });
}
async function heartbeat() {
  if (!S.me) return;
  const r = await api("POST", "/me/presence", {}).catch(() => null);
  if (r) S.busyReasons = r.busy_reasons;
  if (r && (r.presence !== S.me.presence || r.reason !== S.me.presence_reason)) { S.me.presence = r.presence; S.me.presence_reason = r.reason; S.me.presence_since = r.since; renderPresence(); }
}

/* ------------------------------------------------------------ unified inbox / agent workspace */
async function viewInbox(params) {
  let claimMode = !!S.me.claim_mode;
  const st = (viewInbox.st ||= { q: "", channel: "", view: claimMode ? "open" : "mine", active: null, mode: "reply" });
  if (params.get("c")) { st.active = +params.get("c"); st.view = "all"; }
  if (params.get("view")) st.view = params.get("view");
  await Promise.all([loadTeams(), loadQuick()]);
  const lead = isManager();
  const v = $("#view");
  v.innerHTML = `<div class="ib-bar">
      <div class="seg" id="ibView">${Object.entries(claimMode ? { open: "Đang mở", queue: "Chờ tiếp nhận", mine: "Của tôi", waiting: VIEWS.waiting, overdue: VIEWS.overdue, closed: VIEWS.closed, all: VIEWS.all } : VIEWS).map(([k, l]) => `<button data-v="${k}" class="${st.view === k ? "on" : ""}">${l}<span class="n" data-n="${k}"></span></button>`).join("")}</div>
      <select id="ibCh" class="ib-ch"><option value="">Tất cả kênh</option>${Object.entries(CHN).map(([k, c]) => `<option value="${k}" ${st.channel === k ? "selected" : ""}>${c.label}</option>`).join("")}</select>
      <a class="btn sm" href="#/posts" title="Bình luận trên bài viết Fanpage">${icon("post", "sm")}Bình luận Facebook<span class="count hidden" id="ibFb"></span></a>
      <button class="btn sm" id="compose">${icon("mail", "sm")}Soạn email</button>
    </div>
    <div class="inbox">
      <div class="ib-list"><div class="head"><div class="search">${icon("search", "sm")}<input id="cq" placeholder="Tìm tên, nội dung, SĐT, email..." value="${esc(st.q)}" style="min-width:0"></div></div><div class="ib-items" id="convs"></div></div>
      <div class="ib-chat" id="chat"></div>
      <div class="ib-info" id="cinfo"></div>
    </div>`;
  const fit = () => { const box = $(".inbox"); if (box) box.style.height = Math.max(innerWidth > 900 ? 520 : 380, innerHeight - box.getBoundingClientRect().top - ($("#view").scrollTop || 0) - (window.scrollY || 0)) + "px"; };
  fit(); window.onresize = fit; if (window.ResizeObserver) new ResizeObserver(fit).observe($(".ib-bar"));
  let convs = [], lastMsgId = 0, chatData = null;
  const counts = async () => {
    const r = await api("GET", "/conversations/unread").catch(() => null);
    if (!r) return;
    const set = (k, n) => { const el = $(`[data-n="${k}"]`); if (el) el.textContent = n ? n : ""; };
    set("mine", r.mine); set("queue", r.queue);
    const fb = await api("GET", "/fb/counts").catch(() => ({ badge: 0 }));
    $("#ibFb").textContent = fb.badge; $("#ibFb").classList.toggle("hidden", !fb.badge);
  };
  const loadList = async () => {
    convs = await api("GET", "/conversations?" + new URLSearchParams({ q: st.q, channel: st.channel, view: st.view })).catch(() => convs);
    drawList(); counts();
  };
  const drawList = () => {
    $("#convs").innerHTML = convs.length ? convs.map((c) => `<div class="conv ${c.id === st.active ? "on" : ""} ${c.unread ? "unread" : ""} ${c.status === "closed" ? "closed" : ""}" data-id="${c.id}">
      ${avatar(c.name, c.avatar, "", c.channel)}<div class="grow"><div class="top"><b>${c.vip ? '<span class="vip" title="Khách VIP">★</span>' : ""}${esc(c.name)}</b><small>${ago(c.last_message_at)}</small></div>
      <div style="display:flex;gap:6px"><div class="last" style="flex:1">${esc(c.last_text || "")}</div>${c.unread ? `<span class="badge-n">${c.unread}</span>` : ""}</div>
      <div class="cmeta2">${c.priority >= 2 ? pill(PRIO_PILL[c.priority], PRIO[c.priority]) : ""}${slaChip(c)}${c.status !== "open" ? "" : !c.owner_id ? `<span class="st-wait">${claimMode ? "Chờ tiếp nhận" : "Hàng đợi"}</span>` : c.owner_id === S.me.id ? `<span class="st-me">${icon("users", "sm")}Bạn đang xử lý</span>` : `<span class="st-busy">${icon("users", "sm")}${esc(c.owner_name)} đang xử lý</span>`}${c.team_name ? `<span>${esc(c.team_name)}</span>` : ""}${c.status === "closed" ? "<span>Đã đóng</span>" : ""}</div></div></div>`).join("")
      : `<div class="empty"><div class="ic">${icon("inbox", "lg")}</div>${{ mine: "Bạn chưa có tương tác nào đang mở", queue: "Hàng đợi trống — mọi tương tác đã được phân bổ", waiting: "Không có khách nào đang chờ phản hồi", overdue: "Không có tương tác quá hạn SLA" }[st.view] || "Không có tương tác phù hợp"}
         ${st.view === "mine" ? `<div style="margin-top:6px;font-size:12px">${claimMode ? "Tin nhắn mới hiện ở mục <b>Đang mở</b> / <b>Hàng đợi</b> — bấm «Nhận xử lý» để tiếp nhận." : "Tương tác mới sẽ tự phân bổ cho bạn khi trạng thái là <b>Sẵn sàng</b>."}</div>` : ""}</div>`;
    $$(".conv", $("#convs")).forEach((el) => (el.onclick = () => { st.active = +el.dataset.id; history.replaceState(null, "", "#/inbox"); openConv(); drawList(); }));
  };
  const bubble = (m) => {
    if (m.direction === "sys") return `<div class="sysmsg">${esc(m.text)} · ${hhmm(m.created_at)}</div>`;
    if (m.direction === "note") return `<div class="note-msg"><b>${icon("note", "sm")}Ghi chú nội bộ · ${esc(m.sender_name || "")}</b>${esc(m.text)}<small>${hhmm(m.created_at)} · chỉ nhân viên nhìn thấy</small></div>`;
    const cls = m.status === "failed" ? "out failed" : m.direction;
    const atts = m.attachments || [], sv = atts.filter((a) => a.type === "survey"), files = atts.filter((a) => a.type !== "survey");
    const rx = (() => { try { return m.reactions ? JSON.parse(m.reactions) : null; } catch { return null; } })();
    return `<div class="bubble ${cls}" data-mid="${m.id}">${rx ? `<span class="mrx" title="Khách thả cảm xúc">${esc(rx.emoji || "👍")}</span>` : ""}${files.map(attHtml).join("")}${esc(m.text || "")}${sv.map((a) => attHtml(a, m.status === "failed")).join("")}</div><div class="bmeta ${m.direction}">${m.direction === "out" ? esc(m.sender_name || "Tự động") + " · " : ""}${hhmm(m.created_at)}${m.status === "failed" ? ` · <span style="color:var(--bad)">Gửi lỗi: ${esc(m.error)}</span>` : ""}</div>`;
  };
  const renderMsgs = (msgs, append) => {
    const th = $("#thread");
    if (!th) return;
    const atBottom = th.scrollHeight - th.scrollTop - th.clientHeight < 80;
    let html = "", lastDay = append ? th.dataset.day : "";
    for (const m of msgs) {
      const day = parseDt(m.created_at).toLocaleDateString("vi-VN");
      if (day !== lastDay) { html += `<div class="day">${day}</div>`; lastDay = day; }
      html += bubble(m);
    }
    th.dataset.day = lastDay;
    if (append) th.insertAdjacentHTML("beforeend", html); else th.innerHTML = html || '<div class="empty">Chưa có tin nhắn</div>';
    if (!append || atBottom) th.scrollTop = th.scrollHeight;
    if (msgs.length) lastMsgId = msgs[msgs.length - 1].id;
  };
  const HINT = { messenger: "Messenger chỉ cho phép trả lời trong 24 giờ kể từ tin nhắn cuối của khách.", zalo: "Zalo OA: tin tư vấn gửi được khi khách đã tương tác với OA gần đây.",
    whatsapp: "WhatsApp chỉ cho trả lời tự do trong 24 giờ kể từ tin nhắn cuối của khách.", email: "Trả lời sẽ gửi email nối tiếp chủ đề.", call: "Hội thoại cuộc gọi: tin nhắn trả lời sẽ gửi qua SMS (nếu đã cấu hình). Bấm «Gọi» để gọi lại khách.", sms: "Mỗi tin SMS tối đa ~160 ký tự không dấu (70 ký tự có dấu).",
    web: "Khách nhận tin ngay trên khung chat của website.", app: "Khách nhận tin trong ứng dụng." };
  async function openConv() {
    $(".inbox")?.classList.toggle("chat-open", !!st.active); // điện thoại: danh sách ↔ khung chat
    if (!st.active) {
      $("#chat").innerHTML = `<div class="empty" style="margin:auto"><div class="ic">${icon("inbox", "lg")}</div>Chọn một tương tác để bắt đầu</div>`;
      $("#cinfo").innerHTML = ""; return;
    }
    let c;
    try { c = await api("GET", `/conversations/${st.active}`); } catch (e) { st.active = null; openConv(); return fail(e); }
    chatData = c; lastMsgId = 0;
    if (typeof c.claim_mode === "boolean" && c.claim_mode !== claimMode) { claimMode = S.me.claim_mode = c.claim_mode; }
    if (st.noteFor !== c.id) st.noteFor = null;
    const canSend = claimMode ? c.owner_id === S.me.id && c.status === "open" : !c.owner_id || c.owner_id === S.me.id || lead;
    const lockMsg = !claimMode ? "" : c.status !== "open" ? "Tương tác đã đóng. Bấm «Nhận xử lý» để mở lại và nhắn cho khách."
      : !c.owner_id ? "Khách đang chờ tiếp nhận. Bấm «Nhận xử lý» để trả lời — các nhân viên khác sẽ thấy bạn đang xử lý."
      : c.owner_id !== S.me.id ? `${c.owner_name} đang xử lý tương tác này. Bạn chỉ có thể xem và ghi chú nội bộ.` : "";
    const canClaim = claimMode ? (!c.owner_id || c.status !== "open" || (lead && c.owner_id !== S.me.id)) : !c.owner_id && c.status === "open";
    $("#chat").innerHTML = `<div class="head"><button class="icon-btn ib-back" id="ibBack" type="button" title="Về danh sách" aria-label="Về danh sách">${icon("left")}</button>${avatar(c.name, c.avatar, "", c.channel)}<div style="flex:1;min-width:0"><b>${c.vip ? '<span class="vip">★</span>' : ""}${esc(c.name)}</b><div class="muted" style="font-size:12px">${CHN[c.channel]?.label || c.channel}${c.subject && c.channel === "email" ? " · " + esc(c.subject) : ""}${c.session_code ? ` · <span class="sess-code" title="Mã phiên — dùng để tra log: saleflow-logs -s ${c.session_code}">Phiên ${c.session_code}</span>` : ""}${c.status !== "open" ? " · Đã đóng" : c.owner_name ? " · " + (c.owner_id === S.me.id ? "Bạn đang xử lý" : esc(c.owner_name) + " đang xử lý") : claimMode ? " · Chờ tiếp nhận" : " · Đang ở hàng đợi"}</div></div>
        ${slaChip(c)}
        ${CALL.me?.extension && (c.channel === "call" || phoneish(c.contact)) && c.contact ? `<button class="btn sm" type="button" data-tel="${esc(c.contact)}" data-conv="${c.id}" ${c.customer_id ? `data-rt="customer" data-rid="${c.customer_id}"` : c.lead_id ? `data-rt="lead" data-rid="${c.lead_id}"` : ""} title="Gọi cho khách qua tổng đài">${icon("phone", "sm")}Gọi</button>` : ""}
        ${canClaim ? `<button class="btn sm primary" id="claim">${icon("check", "sm")}${c.owner_id && c.status === "open" ? "Chuyển cho tôi" : "Nhận xử lý"}</button>` : ""}
        ${c.status === "open" ? (!claimMode || c.owner_id === S.me.id || lead ? `<button class="btn sm" id="closeC" title="Đóng case: ghi phiếu hỗ trợ và gửi khảo sát hài lòng">${icon("check", "sm")}Đóng case</button>` : "")
          : claimMode ? "" : `<button class="btn sm" id="reopen">Mở lại</button>`}
        <button class="btn sm ai" id="aiReply" ${S.me.ai_enabled ? "" : 'disabled title="Chưa bật AI"'}>${icon("sparkles", "sm")}Gợi ý</button></div>
      <div class="thread" id="thread"></div>
      ${lockMsg ? `<div class="claim-bar ${c.owner_id && c.status === "open" ? "busy" : ""}">${icon(c.owner_id && c.status === "open" ? "shield" : "info", "sm")}<span>${esc(lockMsg)}</span>${canClaim ? `<button class="btn sm primary" id="claim2">${icon("check", "sm")}${c.owner_id && c.status === "open" ? "Chuyển cho tôi" : "Nhận xử lý"}</button>` : ""}${!canSend && st.noteFor !== c.id ? `<button class="btn sm" id="noteOpen">${icon("note", "sm")}Ghi chú nội bộ</button>` : ""}</div>` : ""}
      <form class="composer ${st.mode === "note" ? "is-note" : ""} ${lockMsg && !canSend && st.noteFor !== c.id ? "hidden" : ""}" id="composer">
        <div class="ctabs">${canSend ? `<button type="button" data-m="reply" class="${st.mode === "reply" ? "on" : ""}">Trả lời khách</button>` : ""}<button type="button" data-m="note" class="${st.mode === "note" ? "on" : ""}">${icon("note", "sm")}Ghi chú nội bộ</button>
          <span style="flex:1"></span><button type="button" class="btn sm ghost" id="qrBtn">${icon("copy", "sm")}Mẫu trả lời nhanh</button></div>
        <div class="qr-pop hidden" id="qrPop"></div>
        <div class="att-pend hidden" id="attPend"></div>
        <textarea id="msgText" placeholder="${st.mode === "note" ? "Ghi chú nội bộ cho đồng nghiệp (khách không nhìn thấy)..." : "Nhập tin nhắn... Gõ / để chèn mẫu trả lời nhanh. Enter để gửi, Shift+Enter xuống dòng"}"></textarea>
        <div class="row">${st.mode === "reply" ? `<button type="button" class="btn sm ghost" id="attBtn" title="Gửi ảnh / tệp (hoặc kéo-thả, dán ảnh vào ô soạn tin)">${icon("clip", "sm")}Đính kèm</button><input type="file" id="attIn" multiple hidden>` : ""}<small class="muted" style="flex:1" id="cHint">${icon("info", "sm")} ${st.mode === "note" ? "Ghi chú chỉ hiển thị cho nhân viên, không gửi tới khách." : HINT[c.channel] || ""}</small><button class="btn primary" id="sendBtn">${icon("send", "sm")}${st.mode === "note" ? "Lưu ghi chú" : "Gửi"}</button></div></form>`;
    renderMsgs(c.messages);
    drawInfo(c);
    const ta = $("#msgText");
    if (!canSend && st.mode === "reply") { st.mode = "note"; return openConv(); }
    $$(".ctabs [data-m]").forEach((b) => (b.onclick = () => { if (b.dataset.m === "reply" && !canSend) return toast(lockMsg || "Tương tác đang do người khác xử lý", true); st.mode = b.dataset.m; openConv(); }));
    const pop = $("#qrPop");
    const showQr = (filter) => {
      const list = (S.quick || []).filter((q) => !filter || q.shortcut.includes(filter) || q.title.toLowerCase().includes(filter));
      if (!list.length) { pop.innerHTML = `<div class="muted" style="padding:10px">Không có mẫu phù hợp. <a href="#/quick">Tạo mẫu trả lời nhanh</a></div>`; }
      else pop.innerHTML = list.slice(0, 8).map((q, i) => `<button type="button" class="${i ? "" : "on"}" data-q="${q.id}"><b>/${esc(q.shortcut)}</b> ${esc(q.title)}<small>${esc(q.content.slice(0, 90))}</small></button>`).join("");
      pop.classList.remove("hidden");
      $$("[data-q]", pop).forEach((b) => (b.onclick = () => pickQr(+b.dataset.q)));
    };
    const pickQr = (id) => { const q = S.quick.find((x) => x.id === id); ta.value = ta.value.replace(/(^|\s)\/[\w-]*$/, "$1") + fillVars(q.content, c); pop.classList.add("hidden"); ta.focus(); ta.oninput(); };
    $("#qrBtn").onclick = () => (pop.classList.contains("hidden") ? showQr("") : pop.classList.add("hidden"));
    ta.onkeydown = (e) => {
      if (!pop.classList.contains("hidden") && ["ArrowDown", "ArrowUp", "Enter", "Escape", "Tab"].includes(e.key)) {
        const items = $$("[data-q]", pop), i = items.findIndex((x) => x.classList.contains("on"));
        if (e.key === "Escape") { pop.classList.add("hidden"); return; }
        e.preventDefault();
        if ((e.key === "Enter" || e.key === "Tab") && items[i]) return pickQr(+items[i].dataset.q);
        const n = e.key === "ArrowDown" ? Math.min(items.length - 1, i + 1) : Math.max(0, i - 1);
        items.forEach((x, k) => x.classList.toggle("on", k === n));
        return;
      }
      if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); $("#composer").requestSubmit(); }
    };
    ta.oninput = () => {
      ta.style.height = "auto"; ta.style.height = Math.min(180, ta.scrollHeight) + "px";
      const m = ta.value.match(/(?:^|\s)\/([\w-]*)$/);
      if (m) showQr(m[1].toLowerCase()); else pop.classList.add("hidden");
    };
    // ---- attachments (reply mode): button, drag & drop, paste
    if (!st.pend || st.pend.cid !== c.id) st.pend = { cid: c.id, items: [] };
    const pend = st.pend.items;
    const drawPend = () => {
      const box = $("#attPend"); if (!box) return;
      box.classList.toggle("hidden", !pend.length || st.mode !== "reply");
      box.innerHTML = pend.map((p, i) => `<div class="pchip ${p.status}">${p.kind === "image" && p.url ? `<img src="${esc(p.url)}" alt="">` : `<span class="fext">${esc(extOf(p.name) || "FILE")}</span>`}<div><b>${esc(p.name)}</b><small>${p.status === "up" ? "Đang tải lên..." : p.status === "err" ? esc(p.error) : fsize(p.size)}</small></div><button type="button" data-rm="${i}" title="Bỏ tệp">${icon("x", "sm")}</button></div>`).join("");
      $$("[data-rm]", box).forEach((b) => (b.onclick = () => { pend.splice(+b.dataset.rm, 1); drawPend(); }));
    };
    const addFiles = (list) => {
      if (st.mode !== "reply" || !canSend) return toast("Chỉ gửi tệp khi đang trả lời khách", true);
      [...list].slice(0, 10 - pend.length).forEach(async (f) => {
        const p = { name: f.name || "anh-dan.png", size: f.size, status: "up", kind: f.type.startsWith("image/") ? "image" : "file" };
        pend.push(p); drawPend();
        try {
          const fd = new FormData(); fd.append("file", f, p.name);
          const r = await api("POST", "/uploads?channel=" + encodeURIComponent(c.channel || ""), fd, true);
          Object.assign(p, { id: r.id, url: r.url, kind: r.kind, status: "ok" });
        } catch (err) { p.status = "err"; p.error = err.message; }
        drawPend();
      });
    };
    drawPend();
    $("#attBtn")?.addEventListener("click", () => $("#attIn").click());
    $("#attIn")?.addEventListener("change", (e) => { addFiles(e.target.files); e.target.value = ""; });
    ta.addEventListener("paste", (e) => { const fl = e.clipboardData?.files; if (fl && fl.length && st.mode === "reply") { e.preventDefault(); addFiles(fl); } });
    const chatEl = $("#chat");
    chatEl.ondragover = (e) => { if (canSend && st.mode === "reply" && e.dataTransfer?.types?.includes("Files")) { e.preventDefault(); chatEl.classList.add("dropping"); } };
    chatEl.ondragleave = (e) => { if (!chatEl.contains(e.relatedTarget)) chatEl.classList.remove("dropping"); };
    chatEl.ondrop = (e) => { chatEl.classList.remove("dropping"); if (e.dataTransfer?.files?.length) { e.preventDefault(); addFiles(e.dataTransfer.files); } };
    $("#composer").onsubmit = async (e) => {
      e.preventDefault();
      const text = ta.value.trim();
      const reply = st.mode !== "note";
      if (reply && pend.some((p) => p.status === "up")) return toast("Đợi tải tệp lên xong rồi gửi", true);
      const ids = reply ? pend.filter((p) => p.status === "ok").map((p) => p.id) : [];
      if (!text && !ids.length) return;
      ta.value = ""; ta.style.height = "";
      let sent = false;
      await busy($("#sendBtn"), async () => {
        const m = await api("POST", `/conversations/${c.id}/${reply ? "messages" : "notes"}`, reply ? { text, attachments: ids } : { text });
        sent = true;
        renderMsgs([m], true);
        if (m.status === "failed") { toast("Gửi thất bại: " + m.error, true); ta.value = text; }
        else if (reply) { pend.length = 0; drawPend(); }
        loadList();
      });
      if (!sent && !ta.value) ta.value = text;
    };
    const doClaim = (e) => busy(e.currentTarget, async () => {
      try {
        if (c.owner_id && c.status === "open") await api("PATCH", `/conversations/${c.id}`, { owner_id: S.me.id });
        else await api("POST", `/conversations/${c.id}/claim`);
        toast("Bạn đã nhận xử lý tương tác"); st.mode = "reply";
      } catch (err) { toast(err.message, true); }
      openConv(); loadList();
    });
    $("#ibBack")?.addEventListener("click", () => { st.active = null; chatData = null; openConv(); drawList(); });
    $("#claim")?.addEventListener("click", doClaim); $("#claim2")?.addEventListener("click", doClaim);
    $("#noteOpen")?.addEventListener("click", () => { st.noteFor = c.id; st.mode = "note"; openConv(); });
    $("#closeC")?.addEventListener("click", () => closeCaseModal(c, () => { openConv(); loadList(); }));
    $("#reopen")?.addEventListener("click", (e) => busy(e.currentTarget, async () => { await api("PATCH", `/conversations/${c.id}`, { status: "open" }); openConv(); loadList(); }));
    $("#aiReply").onclick = (e) => busy(e.currentTarget, async () => { const r = await api("POST", `/ai/reply/${c.id}`); if (st.mode !== "reply") { st.mode = "reply"; await openConv(); } $("#msgText").value = r.text; $("#msgText").oninput(); $("#msgText").focus(); });
    pollUnread(); if (canSend || st.noteFor === c.id) ta.focus();
  }
  // Tên & ảnh thật của khách Messenger/Zalo: tự tra khi mở hội thoại còn tên tạm / chưa có ảnh (mỗi hội thoại 1 lần mỗi 5 phút).
  // Chỉ khi tra lỗi mới hiện lý do + nút thử lại.
  const PROF = new Map();
  function profAuto(c, box) {
    const pb = $("#cProfBox", box);
    if (!pb || (c.channel !== "messenger" && c.channel !== "zalo")) return;
    const src = c.channel === "zalo" ? "Zalo" : "Facebook";
    const need = /^Khách (messenger|zalo) #/i.test(c.name || "") || !c.avatar;
    const st0 = PROF.get(c.id);
    const cur = () => (st.active === c.id ? $("#cProfBox") : null); // khung có thể được vẽ lại trong lúc chờ
    const show = (err) => {
      const pb = cur(); if (!pb) return;
      pb.innerHTML = `<div class="prof-err">${icon("info", "sm")}<span>Chưa lấy được tên &amp; ảnh ${src}: ${esc(err)}</span></div>
        <button class="btn sm" id="cProfile" type="button">${icon("refresh", "sm")}Thử lại</button>`;
      $("#cProfile", pb).onclick = (e) => { PROF.delete(c.id); run(e.currentTarget); };
    };
    const run = (btn) => {
      PROF.set(c.id, { at: Date.now() });
      if (!btn) wait();
      const go = async () => {
        try {
          const r = await api("POST", `/conversations/${c.id}/profile`);
          PROF.set(c.id, { at: Date.now(), ok: true });
          if (btn) toast(`Đã cập nhật: ${r.name}`);
          if (st.active === c.id) pollThread();
          loadList();
        } catch (err) { PROF.set(c.id, { at: Date.now(), err: err.message }); show(err.message); }
      };
      btn ? busy(btn, go) : go();
    };
    const wait = () => { const pb = cur(); if (pb) pb.innerHTML = `<div class="muted prof-wait">${icon("refresh", "sm")}Đang lấy tên &amp; ảnh từ ${src}…</div>`; };
    if (!need) return;
    if (st0?.err && Date.now() - st0.at < 300000) return show(st0.err);
    if (st0 && !st0.ok && !st0.err && Date.now() - st0.at < 15000) return wait();
    if (!st0 || (!st0.ok && Date.now() - st0.at > 300000)) run();
  }
  function drawInfo(c) {
    const box = $("#cinfo");
    const mineOrLead = lead || c.owner_id === S.me.id;
    const ownerSel = mineOrLead ? `<select id="cOwner">${agentOpts(c.owner_id)}</select>` : `<div class="t2">${esc(c.owner_name || (claimMode ? "Chờ tiếp nhận" : "Hàng đợi"))}</div>`;
    box.innerHTML = `<div class="who">${avatar(c.name, c.avatar, "lg", c.channel)}<h2>${esc(c.name)}</h2><div class="muted" style="font-size:12px;margin-top:4px">${CHN[c.channel]?.label || c.channel}${c.contact ? " · " + (phoneish(c.contact) ? telLink(c.contact) : esc(c.contact)) : ""}</div><div id="cProfBox"></div></div>
      <section><h3>Phân công</h3><div class="mini-form">
        <label>Người xử lý${ownerSel}</label>
        <label>Nhóm<select id="cTeam" ${lead ? "" : "disabled"}>${teamOpts(c.team_id)}</select></label>
        <div class="two"><label>Mức ưu tiên<select id="cPrio" ${mineOrLead ? "" : "disabled"}>${opts(PRIO, c.priority)}</select></label>
        <label>Kỹ năng cần<input id="cSkill" value="${esc(c.skill || "")}" placeholder="vd: bao-hanh" ${lead ? "" : "disabled"}></label></div>
        <label class="switch"><input type="checkbox" id="cVip" ${c.vip ? "checked" : ""} ${mineOrLead ? "" : "disabled"}>Khách VIP (ưu tiên phân bổ & SLA ngắn hơn)</label>
        <label>Thẻ<input id="cTags" value="${esc(c.tags || "")}" placeholder="khiếu nại, báo giá..." ${mineOrLead ? "" : "disabled"}></label></div>
        ${c.waiting_since ? `<div class="kv-mini"><span>Khách chờ từ</span><b>${fmtTime(c.waiting_since)}</b>${c.sla_due_at ? `<span>Hạn phản hồi</span><b>${fmtTime(c.sla_due_at)}</b>` : ""}</div>` : ""}
        ${c.last_owner_name && c.last_owner_name !== c.owner_name ? `<div class="muted" style="font-size:12px;margin-top:6px">Người hỗ trợ trước: ${esc(c.last_owner_name)}</div>` : ""}</section>
      <section><h3>Khách tiềm năng</h3>${c.lead ? `<div class="link-card" id="goLead">${icon("target")}<div style="flex:1;min-width:0"><b>${esc(c.lead.name)}</b><div>${pill(c.lead.status, LABELS.status[c.lead.status])}</div></div>${icon("right", "sm")}</div>`
        : `<button class="btn block" id="mkLead">${icon("userplus", "sm")}Tạo khách tiềm năng</button>`}</section>
      <section><h3>Khách hàng</h3>${c.customer ? `<div class="link-card" id="goCust">${avatar(c.customer.name, null, "sm")}<div style="flex:1;min-width:0"><b>${c.customer.vip ? '<span class="vip">★</span>' : ""}${esc(c.customer.name)}</b><div class="muted" style="font-size:12px">${esc(c.customer.phone || c.customer.email || "")}</div></div>${icon("right", "sm")}</div>`
        : `<button class="btn block" id="linkCust">${icon("link", "sm")}Gắn với khách hàng có sẵn</button>`}</section>
      ${(c.sessions || []).length ? `<section><h3>Phiên hội thoại & phiếu hỗ trợ</h3>${c.sessions.slice(0, 6).map((x) => `<div class="sess-row ${x.closed_at ? "" : "live"}"><div class="sr-top"><b>${x.code}</b>${x.ticket ? `<button type="button" class="tk-chip r-${x.ticket.result}" data-tk="${x.id}" title="Xem / sửa phiếu hỗ trợ">${icon("note", "sm")}${x.ticket.code}</button>` : ""}</div><span>${fmtTime(x.opened_at)}${x.closed_at ? " → " + fmtTime(x.closed_at) : " · đang mở"}</span><small>${esc(x.agent_name || "Chưa có người nhận")} · ${x.msgs_in} vào / ${x.msgs_out} ra${x.first_response_sec != null ? " · phản hồi đầu " + dur(x.first_response_sec) : ""}</small>
        ${x.ticket ? `<small class="tk-line">${esc(x.ticket.result_label)}${x.ticket.category ? " · " + esc(x.ticket.category) : ""}${x.ticket.note ? ` — ${esc(x.ticket.note.slice(0, 90))}` : ""}</small>` : ""}
        ${x.survey ? `<small class="sv-line">${x.survey.score ? stars(x.survey.score) + (x.survey.comment ? ` “${esc(x.survey.comment.slice(0, 80))}”` : "") : x.survey.send_status === "ok" ? "Đã gửi khảo sát · chờ khách đánh giá" : "Gửi khảo sát lỗi"}</small>` : ""}</div>`).join("")}</section>` : ""}
      <section><h3>Lịch sử đa kênh</h3>${(c.related || []).length ? c.related.map((x) => `<a class="hist-row" href="#/inbox?c=${x.id}">${chBadge(x.channel)}<div style="flex:1;min-width:0"><div class="last">${esc(x.last_text || "")}</div><small class="muted">${CHN[x.channel]?.label} · ${ago(x.last_message_at)}${x.owner_name ? " · " + esc(x.owner_name) : ""}</small></div></a>`).join("")
        : '<p class="muted" style="margin:0;font-size:13px">Chưa có tương tác nào khác của khách này.</p>'}
        ${c.customer || c.lead ? `<button class="btn sm block" style="margin-top:8px" id="fullHist">${icon("clock", "sm")}Xem toàn bộ lịch sử tương tác</button>` : ""}</section>`;
    const patch = async (data, msg) => { await api("PATCH", `/conversations/${c.id}`, data).then(() => msg && toast(msg), fail); openConv(); loadList(); };
    $("#cOwner", box)?.addEventListener("change", (e) => patch({ owner_id: e.target.value ? +e.target.value : null }, e.target.value ? "Đã chuyển tương tác" : "Đã đưa về hàng đợi"));
    $("#cTeam", box).onchange = (e) => patch({ team_id: e.target.value ? +e.target.value : null }, "Đã chuyển nhóm");
    $("#cPrio", box).onchange = (e) => patch({ priority: +e.target.value }, "Đã đổi mức ưu tiên");
    $("#cVip", box).onchange = (e) => patch({ vip: e.target.checked });
    $("#cSkill", box).onchange = (e) => patch({ skill: e.target.value });
    $("#cTags", box).onchange = (e) => patch({ tags: e.target.value }, "Đã lưu thẻ");
    $$("[data-tk]", box).forEach((b) => (b.onclick = () => ticketModal(c.sessions.find((x) => x.id === +b.dataset.tk), c, openConv)));
    profAuto(c, box);
    $("#goLead", box)?.addEventListener("click", () => openDetail("lead", c.lead.id, openConv));
    $("#goCust", box)?.addEventListener("click", () => openDetail("customer", c.customer.id, openConv));
    $("#mkLead", box)?.addEventListener("click", (e) => busy(e.currentTarget, async () => { await api("POST", `/conversations/${c.id}/lead`); toast("Đã tạo khách tiềm năng"); openConv(); }));
    $("#fullHist", box)?.addEventListener("click", () => showHistory(c.customer ? "customer" : "lead", (c.customer || c.lead).id, c.name));
    $("#linkCust", box)?.addEventListener("click", async () => {
      const list = (await api("GET", "/customers?size=1000")).items;
      formModal("Gắn với khách hàng", [{ k: "customer_id", label: "Khách hàng", type: "customer", list, full: true }], {}, async (d) => { await api("PATCH", `/conversations/${c.id}`, d); openConv(); });
    });
  }
  $("#compose").onclick = () => composeEmail({}, (cid) => { st.view = "all"; st.active = cid; viewInbox(new URLSearchParams()); });
  let qt;
  $("#cq").oninput = (e) => { clearTimeout(qt); qt = setTimeout(() => { st.q = e.target.value; loadList(); }, 250); };
  $$("#ibView button").forEach((b) => (b.onclick = () => { st.view = b.dataset.v; $$("#ibView button").forEach((x) => x.classList.toggle("on", x === b)); loadList(); }));
  $("#ibCh").onchange = (e) => { st.channel = e.target.value; loadList(); };
  await loadList();
  openConv();
  let threadBusy = false;
  const pollThread = async () => {
    if (!chatData || chatData.id !== st.active || !$("#thread") || threadBusy) return;
    threadBusy = true;
    try { await pollThread2(); } finally { threadBusy = false; }
  };
  S.onRt = (k) => { if (["msg", "conv", "assign", "queue", "open", "closed", "survey"].some((x) => k.has(x))) { loadList(); pollThread(); }
    if (k.has("prof")) { loadList(); if (st.active) pollThread(); }
    if (k.has("mrx") && st.active) refreshMsgReactions(); };
  // khách thả / gỡ cảm xúc vào tin nhắn: cập nhật biểu tượng trên tin đã hiển thị
  async function refreshMsgReactions() {
    const c = await api("GET", `/conversations/${st.active}`).catch(() => null);
    if (!c || !$("#thread")) return;
    for (const m of c.messages) {
      const b = $(`#thread .bubble[data-mid="${m.id}"]`); if (!b) continue;
      let rx = null; try { rx = m.reactions ? JSON.parse(m.reactions) : null; } catch { /* bỏ qua */ }
      let el = $(".mrx", b);
      if (!rx) { if (el) el.remove(); continue; }
      if (!el) { el = document.createElement("span"); el.className = "mrx"; el.title = "Khách thả cảm xúc"; b.prepend(el); }
      el.textContent = rx.emoji || "👍";
    }
  }
  S.timers.push(setInterval(() => { if (!S.rtLive) loadList(); }, 7000), setInterval(loadList, 30000));
  S.timers.push(setInterval(() => { if (!S.rtLive) pollThread(); }, 3000));
  async function pollThread2() {
    const c = await api("GET", `/conversations/${st.active}?after=${lastMsgId}`).catch(() => null);
    if (!c) return;
    if (c.owner_id !== chatData.owner_id || c.status !== chatData.status || c.name !== chatData.name || c.avatar !== chatData.avatar) {
      const ta = $("#msgText"), draft = ta && ta.value;
      await openConv();
      if (draft && $("#msgText")) $("#msgText").value = draft;
      return;
    }
    if (c.messages.length) renderMsgs(c.messages, true);
  }
}

function composeEmail(pre, done) {
  const c = openModal(`<form id="cmf"><div class="m-head"><h2>${icon("mail")} Soạn email mới</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="m-body"><div class="form">
      <label>Gửi tới (email) <span style="color:var(--bad)">*</span><input name="to" type="email" required value="${esc(pre.to || "")}"></label>
      <label>Tên người nhận<input name="name" value="${esc(pre.name || "")}"></label>
      <label class="full">Tiêu đề <span style="color:var(--bad)">*</span><input name="subject" required value="${esc(pre.subject || "")}"></label>
      <label class="full">Nội dung <span style="color:var(--bad)">*</span><textarea name="text" required style="min-height:200px">${esc(pre.text || "")}</textarea></label></div>
      <p class="muted" style="font-size:12px;margin:10px 0 0">Thư trả lời của khách sẽ tự về Hộp thư đa kênh (cần cấu hình IMAP ở Kênh kết nối → Email).</p></div>
    <div class="m-foot"><button type="button" class="btn" data-close>Hủy</button><button class="btn primary">${icon("send", "sm")}Gửi email</button></div></form>`);
  $("#cmf", c).onsubmit = (e) => { e.preventDefault(); const f = e.target;
    busy(e.submitter, async () => { const r = await api("POST", "/email/compose", { to: f.to.value, name: f.name.value || null, subject: f.subject.value, text: f.text.value, customer_id: pre.customer_id || null, lead_id: pre.lead_id || null }); closeModal(); toast("Đã gửi email"); done && done(r.conversation_id); }); };
}

/* ------------------------------------------------------------ interaction history */
const HIST_IC = { message: "inbox", note: "note", call: "phone", email: "mail", meeting: "meeting", system: "cog" };
function histHtml(h) {
  if (!h.items.length) return '<p class="muted" style="margin:0">Chưa có tương tác nào.</p>';
  const chips = Object.entries(h.channels).map(([k, n]) => `<span class="tag">${chBadge(k)} ${CHN[k]?.label || k}: ${n}</span>`).join(" ");
  return `${chips ? `<div style="margin-bottom:12px;display:flex;gap:6px;flex-wrap:wrap">${chips}</div>` : ""}<div class="timeline">${h.items.slice(0, 200).map((x) => {
    const ch = x.kind === "message" ? (x.channel === "comment" ? "Bình luận Facebook" : CHN[x.channel]?.label || x.channel) : LABELS.act[x.channel] || "Hoạt động";
    const dir = x.direction === "in" ? "Khách" : x.direction === "note" ? "Ghi chú nội bộ" : x.direction === "out" ? "Nhân viên" : "";
    return `<div class="act"><div class="ic ${x.kind === "message" ? (x.direction === "in" ? "c-sky" : "c-indigo") : "c-amber"}">${x.kind === "message" ? chBadge(x.channel === "comment" ? "messenger" : x.channel) : icon(HIST_IC[x.channel] || "note", "sm")}</div>
      <div style="min-width:0"><div class="h"><b style="color:var(--text-2)">${esc(x.who || dir || "Hệ thống")}</b> · ${esc(ch)}${dir && x.who ? " · " + dir : ""} · ${fmtTime(x.at)}${x.conversation_id ? ` · <a href="#/inbox?c=${x.conversation_id}" data-close>mở hội thoại</a>` : ""}</div><div class="txt">${esc(x.text || "")}</div></div></div>`;
  }).join("")}</div>`;
}
async function showHistory(type, id, name) {
  const h = await api("GET", `/history/${type}/${id}`).catch(fail);
  if (!h) return;
  const c = openModal(`<div class="m-head"><h2>Lịch sử tương tác đa kênh — ${esc(name || "")}</h2><button class="icon-btn" data-close>${icon("x")}</button></div><div class="m-body">${histHtml(h)}</div>`, true);
  $$("[data-close]", c).forEach((b) => (b.onclick = closeModal));
}
async function loadHistoryInto(type, id, box) {
  if (!box || !["customer", "lead"].includes(type)) return;
  const h = await api("GET", `/history/${type}/${id}`).catch(() => null);
  if (!h) return;
  box.innerHTML = `<div class="card-h"><h2>Lịch sử tương tác đa kênh</h2><span class="sub">${h.items.length}</span></div><div class="card-b" style="max-height:420px;overflow:auto">${histHtml(h)}</div>`;
  $$("[data-close]", box).forEach((b) => (b.onclick = closeModal));
}

/* ------------------------------------------------------------ routing supervisor */
async function viewRouting(params) {
  if (!isManager()) { $("#view").innerHTML = '<div class="empty">Chỉ quản lý hoặc trưởng nhóm được truy cập</div>'; return; }
  const st = (viewRouting.st ||= { tab: "monitor" });
  if (params.get("tab")) st.tab = params.get("tab");
  const tabs = { monitor: "Giám sát", config: "Cấu hình phân bổ", hours: "Giờ làm việc", closing: "Đóng case & khảo sát", teams: "Nhóm & nhân viên", rules: "Quy tắc phân bổ" };
  const v = $("#view");
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Điều phối tương tác</h1><p>Phân bổ tự động (Digital ACD) tin nhắn từ mọi kênh tới nhân viên phù hợp</p></div>
    <div class="seg" id="rtab">${Object.entries(tabs).map(([k, l]) => `<button data-t="${k}" class="${st.tab === k ? "on" : ""}">${l}</button>`).join("")}</div></div><div id="rbody"></div>`;
  $$("#rtab button").forEach((b) => (b.onclick = () => { st.tab = b.dataset.t; clearTimers(); viewRouting(new URLSearchParams()); }));
  await loadTeams();
  const body = $("#rbody");
  if (st.tab === "monitor") return routingMonitor(body);
  if (["config", "hours", "closing"].includes(st.tab)) return routingConfig(body, st.tab);
  if (st.tab === "teams") return routingTeams(body);
  return routingRules(body);
}

async function routingMonitor(body) {
  const draw = async () => {
    const o = await api("GET", "/routing/overview").catch(fail);
    if (!o || !$("#rbody")) return;
    const s = o.stats;
    const kpi = (ic, cls, label, val, sub) => `<div class="card kpi"><div class="ic ${cls}">${icon(ic)}</div><div><div class="l">${label}</div><div class="v">${val}</div>${sub ? `<div class="s">${sub}</div>` : ""}</div></div>`;
    body.innerHTML = `${!s.routing_enabled ? `<div class="notice" style="margin-bottom:14px">${icon("info", "sm")}<div>Phân bổ tự động đang <b>tắt</b> — tương tác mới nằm ở hàng đợi để phân công thủ công. Bật ở tab <b>Cấu hình phân bổ</b>.</div></div>` : ""}
      ${!s.in_business_hours ? `<div class="notice" style="margin-bottom:14px">${icon("clock", "sm")}<div>Hiện đang <b>ngoài giờ làm việc</b>: tương tác mới được giữ trong hàng đợi và khách nhận tin trả lời tự động.</div></div>` : ""}
      <div class="grid kpis">${kpi("inbox", "c-amber", "Đang chờ phân bổ", s.queued, "trong hàng đợi")}${kpi("users", "c-indigo", "Đang mở", s.open, "tương tác")}
        ${kpi("clock", "c-sky", "Khách chờ phản hồi", s.waiting, "")}${kpi("info", "c-red", "Quá hạn SLA", s.overdue, "cần xử lý ngay")}
        ${kpi("trend", "c-green", "Phản hồi đầu TB hôm nay", s.avg_first_response_sec == null ? "—" : dur(s.avg_first_response_sec), "")}</div>
      <div class="grid mon-grid">
        <div class="card table-card"><div class="card-h"><h2>Nhân viên</h2><span class="sub">${o.agents.filter((a) => a.presence === "online").length} đang sẵn sàng</span></div><div class="table-wrap"><table><thead><tr><th>Nhân viên</th><th>Trạng thái</th><th>Nhóm / kỹ năng</th><th>Đang xử lý</th><th>Nhận gần nhất</th><th></th></tr></thead><tbody>
        ${o.agents.map((a) => { const pct = Math.min(100, (a.open / (a.max_chats || 5)) * 100); return `<tr><td><div class="cell-main">${avatar(a.name, null, "sm")}<div><b>${esc(a.name)}</b><small>${a.accept_chats ? esc(LABELS.role[a.role] || "") : "Không nhận tương tác"}</small></div></div></td>
          <td><span class="pres"><span class="pdot ${a.presence}"></span>${esc(presLabel(a.presence, a.presence_reason))}</span></td><td>${a.team_name ? `<span class="tag">${esc(a.team_name)}</span>` : '<span class="muted">—</span>'} ${(a.skills || "").split(",").filter(Boolean).map((k) => `<span class="tag sk">${esc(k.trim())}</span>`).join("")}</td>
          <td><div class="cap"><i><b style="width:${pct}%;background:${pct >= 100 ? "var(--bad)" : pct >= 70 ? "var(--warn)" : "var(--ok)"}"></b></i>${a.open}/${a.max_chats}</div>${a.waiting ? `<small class="muted">${a.waiting} khách đang chờ</small>` : ""}</td>
          <td class="t2">${a.last_assigned_at ? ago(a.last_assigned_at) : "—"}</td><td><button class="btn sm ghost" data-agent="${a.id}">${icon("edit", "sm")}</button></td></tr>`; }).join("")}</tbody></table></div></div>
        <div class="card"><div class="card-h"><h2>Hàng đợi</h2><span class="sub">${o.queue.length}</span><button class="btn sm" id="dispatch" style="margin-left:auto">${icon("refresh", "sm")}Phân bổ ngay</button></div><div class="card-b qlist2">
        ${o.queue.length ? o.queue.map((q, i) => `<div class="qitem"><span class="qn">${i + 1}</span>${chBadge(q.channel)}<div style="flex:1;min-width:0"><b>${q.vip ? '<span class="vip">★</span>' : ""}${esc(q.name)}</b><div class="last">${esc(q.last_text || "")}</div>
            <div class="cmeta2">${pill(PRIO_PILL[q.priority] || "normal", PRIO[q.priority] || "")}${slaChip({ ...q, status: "open" })}${q.waiting_since ? `<span>chờ ${dur((Date.now() - parseDt(q.waiting_since)) / 1000)}</span>` : ""}${q.team_name ? `<span>${esc(q.team_name)}</span>` : ""}${q.skill ? `<span class="tag sk">${esc(q.skill)}</span>` : ""}</div></div>
            <select data-assign="${q.id}" class="qsel">${agentOpts(null, "Giao cho...")}</select></div>`).join("") : `<div class="empty">${icon("check", "lg")}<div>Không có tương tác nào đang chờ</div></div>`}</div></div></div>`;
    $("#dispatch").onclick = (e) => busy(e.currentTarget, async () => { const r = await api("POST", "/routing/dispatch"); toast(r.assigned ? `Đã phân bổ ${r.assigned} tương tác` : "Chưa có nhân viên phù hợp đang sẵn sàng"); draw(); });
    $$("[data-assign]").forEach((s) => (s.onchange = async () => { if (!s.value) return; await api("PATCH", `/conversations/${s.dataset.assign}`, { owner_id: +s.value }).then(() => toast("Đã phân công"), fail); draw(); }));
    $$("[data-agent]").forEach((b) => (b.onclick = () => editAgent(o.agents.find((a) => a.id === +b.dataset.agent), draw)));
  };
  await draw();
  S.onRt = (k) => { if (["presence", "queue", "open", "assign", "closed", "session", "msg"].some((x) => k.has(x))) rtThrottle(draw); };
  S.timers.push(setInterval(draw, 10000));
}

function editAgent(a, done) {
  formModal(`Cấu hình nhận tương tác — ${a.name}`, [
    { k: "team_id", label: "Nhóm", type: "select", options: { "": "— Không nhóm —", ...Object.fromEntries((S.teams || []).map((t) => [t.id, t.name])) } },
    { k: "max_chats", label: "Số tương tác tối đa cùng lúc", type: "number" },
    { k: "skills", label: "Kỹ năng (cách nhau dấu phẩy)", ph: "vd: bao-hanh, tieng-anh, zalo", full: true },
    { k: "accept_chats", label: "Nhận tương tác phân bổ tự động", type: "select", options: { true: "Có", false: "Không" }, full: true },
  ], { ...a, team_id: a.team_id ?? "", accept_chats: String(a.accept_chats) }, async (d) => {
    await api("PUT", `/routing/agents/${a.id}`, { team_id: d.team_id ? +d.team_id : null, max_chats: Math.max(1, Math.round(d.max_chats || 5)), skills: d.skills, accept_chats: d.accept_chats === "true" });
    toast("Đã lưu"); S.users = await api("GET", "/users"); done && done();
  });
}

async function routingConfig(body, tab) {
  const c = await api("GET", "/routing/settings").catch(fail);
  if (!c) return;
  const chk = (k, label, sub) => `<label class="switch opt"><input type="checkbox" name="${k}" ${c[k] === "1" ? "checked" : ""}><div><b>${label}</b>${sub ? `<small>${sub}</small>` : ""}</div></label>`;
  const num = (k, label, sub) => `<label>${label}<input type="number" min="0" name="${k}" value="${esc(c[k])}">${sub ? `<small class="muted">${sub}</small>` : ""}</label>`;
  const DAYS = { 1: "T2", 2: "T3", 3: "T4", 4: "T5", 5: "T6", 6: "T7", 7: "CN" };
  const days = (c.bh_days || "").split(",");
  body.innerHTML = tab === "closing" ? `<form class="card" id="rcf"><div class="card-b rc-grid">
      <div><h3 class="sec">Phiếu hỗ trợ khi đóng case</h3>
        <p class="muted" style="margin:0 0 10px;font-size:13px">Mỗi lần đóng, nhân viên điền một phiếu riêng cho case (phiên hội thoại): phân loại, kết quả, ghi chú. Mỗi case chỉ có đúng một phiếu, mã dạng <b>PH-261206-00012</b>.</p>
        ${chk("ticket_note_required", "Bắt buộc ghi chú khi đóng case", "Không cho đóng nếu chưa ghi nội dung hỗ trợ")}
        <label class="lbl-block">Danh sách phân loại case (cách nhau bởi dấu phẩy)<input type="text" name="ticket_categories" value="${esc(c.ticket_categories)}"></label></div>
      <div><h3 class="sec">Khảo sát mức độ hài lòng (CSAT)</h3>
        ${chk("survey_enabled", "Gửi khảo sát cho khách khi đóng case", "Khách trả lời 1–5 sao: nhắn một con số, bấm sao trên khung chat website hoặc mở liên kết khảo sát")}
        ${chk("survey_on_auto_close", "Gửi cả khi hệ thống tự đóng case", "Mặc định chỉ gửi khi nhân viên đóng")}
        <div class="form">${num("survey_hours", "Nhận câu trả lời bằng tin nhắn trong … giờ", "Sau thời gian này, khách nhắn số sẽ được coi là tin nhắn mới")}</div>
        <label class="lbl-block">Nội dung tin khảo sát<textarea name="survey_text" style="min-height:96px">${esc(c.survey_text)}</textarea><small class="muted">Biến: {ten_khach}, {ten_nhan_vien}, {lien_ket} (liên kết khảo sát — cần PUBLIC_URL)</small></label>
        <label class="lbl-block">Tin cảm ơn sau khi khách đánh giá<textarea name="survey_thanks" style="min-height:60px">${esc(c.survey_thanks)}</textarea></label></div>
    </div><div class="m-foot"><button class="btn primary">Lưu cấu hình</button></div></form>`
    : tab === "config" ? `<form class="card" id="rcf"><div class="card-b rc-grid">
      <div><h3 class="sec">Cách tiếp nhận tương tác</h3><div class="radios">${Object.entries({ claim: ["Nhân viên tự nhận (mọi người cùng thấy)", "Tin nhắn mới báo cho tất cả nhân viên. Ai bấm «Nhận xử lý» trước thì người đó trả lời, người khác thấy «đang xử lý». Đóng xong, khách nhắn lại sẽ quay về chờ tiếp nhận."], auto: ["Tự động phân bổ (Digital ACD)", "Hệ thống tự giao tương tác cho nhân viên theo các quy tắc bên dưới."] })
          .map(([k, [l, s2]]) => `<label class="radio"><input type="radio" name="routing_mode" value="${k}" ${(c.routing_mode || "claim") === k ? "checked" : ""}><div><b>${l}</b><small>${s2}</small></div></label>`).join("")}</div>
        <h3 class="sec">Phân bổ tự động</h3>${chk("routing_enabled", "Bật phân bổ tự động (Digital ACD)", "Chỉ áp dụng khi chọn «Tự động phân bổ». Tắt: quản lý phân công thủ công")}
        <h3 class="sec">Cách chọn nhân viên</h3><div class="radios">${Object.entries({ round_robin: ["Luân phiên (Round Robin)", "Lần lượt từng nhân viên"], least_active: ["Ít tương tác nhất (Least Active)", "Ưu tiên người đang xử lý ít tương tác nhất"], longest_idle: ["Rảnh lâu nhất (Longest Idle)", "Ưu tiên người lâu nhất chưa nhận / chưa trả lời"] })
          .map(([k, [l, s]]) => `<label class="radio"><input type="radio" name="routing_strategy" value="${k}" ${c.routing_strategy === k ? "checked" : ""}><div><b>${l}</b><small>${s}</small></div></label>`).join("")}</div>
        <h3 class="sec">Điều kiện & ưu tiên</h3>
        ${chk("routing_require_online", "Chỉ phân bổ cho nhân viên đang Sẵn sàng", "Nhân viên Tạm vắng / Ngoại tuyến không nhận tương tác mới")}
        ${chk("routing_skills", "Phân bổ theo kỹ năng (Skill-based)", "Tương tác yêu cầu kỹ năng chỉ giao cho nhân viên có kỹ năng đó")}
        ${chk("routing_last_agent", "Ưu tiên nhân viên đã hỗ trợ trước đó (Last Agent)", "Khách quay lại được giao cho người đã chăm sóc nếu họ đang rảnh")}
        ${chk("routing_vip", "Ưu tiên khách VIP (VIP Routing)", "Khách VIP được xếp đầu hàng đợi và áp dụng SLA riêng")}</div>
      <div><h3 class="sec">Cam kết thời gian phản hồi (SLA)</h3><div class="form">
        ${num("sla_minutes", "SLA phản hồi (phút)", "Tương tác sắp quá hạn được ưu tiên phân bổ")}${num("sla_vip_minutes", "SLA cho khách VIP (phút)")}</div>
        <h3 class="sec">Tự động phân bổ lại</h3><div class="form">
        ${num("reassign_minutes", "Chuyển người khác nếu quá … phút chưa trả lời", "0 = tắt. Chế độ tự nhận: đưa về chờ tiếp nhận")}${num("presence_timeout", "Tự chuyển Ngoại tuyến khi đóng CRM quá … phút")}</div>
        ${chk("reassign_offline", "Khi nhân viên ngoại tuyến, đưa khách đang chờ của họ về hàng đợi")}
        <h3 class="sec">Tự đóng tương tác</h3><div class="form">${num("auto_close_hours", "Đóng tương tác không hoạt động sau … giờ", "0 = tắt")}</div></div>
    </div><div class="m-foot"><button class="btn primary">Lưu cấu hình</button></div></form>`
    : `<form class="card" id="rcf"><div class="card-b" style="display:grid;gap:14px;max-width:720px">
      ${chk("bh_enabled", "Áp dụng giờ làm việc", "Ngoài giờ: giữ tương tác trong hàng đợi và gửi tin trả lời tự động")}
      <div><div class="lbl">Ngày làm việc</div><div class="days">${Object.entries(DAYS).map(([k, l]) => `<label><input type="checkbox" name="day" value="${k}" ${days.includes(k) ? "checked" : ""}><span>${l}</span></label>`).join("")}</div></div>
      <div class="form"><label>Giờ bắt đầu<input type="time" name="bh_start" value="${esc(c.bh_start)}"></label><label>Giờ kết thúc<input type="time" name="bh_end" value="${esc(c.bh_end)}"></label></div>
      <label>Tin trả lời tự động ngoài giờ (để trống nếu không gửi)<textarea name="bh_message" style="min-height:90px">${esc(c.bh_message)}</textarea></label>
      ${chk("bh_offhours_route", "Ngoài giờ vẫn phân bổ cho nhân viên đang Sẵn sàng", "Dùng khi có ca trực tối / cuối tuần")}
      <small class="muted">Giờ Việt Nam (GMT+7). Mỗi khách nhận tin ngoài giờ tối đa 1 lần / 12 giờ.</small></div>
      <div class="m-foot"><button class="btn primary">Lưu giờ làm việc</button></div></form>`;
  $("#rcf").onsubmit = (e) => {
    e.preventDefault();
    const f = e.target, data = {};
    $$("input[type=checkbox][name]:not([name=day])", f).forEach((i) => (data[i.name] = i.checked ? "1" : "0"));
    $$("input[type=number], input[type=time], input[type=text][name], textarea", f).forEach((i) => (data[i.name] = i.value));
    const r = $("input[name=routing_strategy]:checked", f); if (r) data.routing_strategy = r.value;
    const md = $("input[name=routing_mode]:checked", f); if (md) data.routing_mode = md.value;
    if (tab === "hours") data.bh_days = $$("input[name=day]:checked", f).map((i) => i.value).join(",");
    busy(e.submitter, async () => { await api("PUT", "/routing/settings", data); toast("Đã lưu cấu hình"); S.me.claim_mode = data.routing_mode ? data.routing_mode === "claim" : S.me.claim_mode; viewInbox.st = null; });
  };
}

async function routingTeams(body) {
  const [teams, ov] = await Promise.all([loadTeams(), api("GET", "/routing/overview")]);
  const tname = Object.fromEntries(teams.map((t) => [t.id, t.name]));
  body.innerHTML = `<div class="grid" style="grid-template-columns:minmax(0,1fr) minmax(0,1.4fr)">
    <div class="card table-card"><div class="card-h"><h2>Nhóm</h2><button class="btn sm primary" id="addTeam" style="margin-left:auto">${icon("plus", "sm")}Thêm nhóm</button></div>
      ${teams.length ? `<div class="table-wrap"><table><thead><tr><th>Tên nhóm</th><th>Thành viên</th><th>Khi quá tải chuyển sang</th></tr></thead><tbody>${teams.map((t) => `<tr class="click" data-team="${t.id}"><td><b>${esc(t.name)}</b><small class="muted" style="display:block">${esc(t.description || "")}</small></td><td>${t.members}</td><td>${t.overflow_team_id ? esc(tname[t.overflow_team_id] || "") + (t.overflow_minutes ? ` (sau ${t.overflow_minutes} phút)` : " (ngay khi đầy)") : '<span class="muted">—</span>'}</td></tr>`).join("")}</tbody></table></div>`
        : `<div class="empty">Chưa có nhóm. Tạo nhóm (vd: CSKH, Kinh doanh, Kỹ thuật) để phân bổ theo nhóm và cấu hình chuyển nhóm khi quá tải.</div>`}</div>
    <div class="card table-card"><div class="card-h"><h2>Nhân viên nhận tương tác</h2></div><div class="table-wrap"><table><thead><tr><th>Nhân viên</th><th>Nhóm</th><th>Kỹ năng</th><th>Tối đa</th><th>Nhận tự động</th></tr></thead><tbody>
      ${ov.agents.map((a) => `<tr class="click" data-agent="${a.id}"><td>${avatar(a.name, null, "sm")} ${esc(a.name)}</td><td>${esc(a.team_name || "—")}</td><td>${(a.skills || "").split(",").filter(Boolean).map((k) => `<span class="tag sk">${esc(k.trim())}</span>`).join("") || '<span class="muted">—</span>'}</td><td>${a.max_chats}</td><td>${a.accept_chats ? pill("won", "Có") : pill("low", "Không")}</td></tr>`).join("")}</tbody></table></div></div></div>`;
  const teamForm = (t) => formModal(t ? "Sửa nhóm" : "Thêm nhóm", [
    { k: "name", label: "Tên nhóm", required: true }, { k: "description", label: "Mô tả" },
    { k: "overflow_team_id", label: "Khi cả nhóm bận, chuyển sang nhóm", type: "select", options: { "": "— Không chuyển —", ...Object.fromEntries(teams.filter((x) => !t || x.id !== t.id).map((x) => [x.id, x.name])) } },
    { k: "overflow_minutes", label: "Chờ tối đa trước khi chuyển (phút, 0 = ngay)", type: "number" },
  ], t ? { ...t, overflow_team_id: t.overflow_team_id ?? "" } : { overflow_minutes: 0 }, async (d) => {
    const data = { ...d, overflow_team_id: d.overflow_team_id ? +d.overflow_team_id : null, overflow_minutes: Math.round(d.overflow_minutes || 0) };
    await api(t ? "PUT" : "POST", t ? `/teams/${t.id}` : "/teams", data); toast("Đã lưu"); routingTeams(body);
  });
  $("#addTeam").onclick = () => teamForm(null);
  $$("[data-team]").forEach((tr) => (tr.onclick = () => {
    const t = teams.find((x) => x.id === +tr.dataset.team);
    teamForm(t);
    const foot = $("#modalCard .m-foot");
    foot.insertAdjacentHTML("afterbegin", `<button type="button" class="btn danger" id="delTeam" style="margin-right:auto">${icon("trash", "sm")}Xóa nhóm</button>`);
    $("#delTeam").onclick = async () => { if (!confirm("Xóa nhóm này? Thành viên sẽ không thuộc nhóm nào.")) return; await api("DELETE", `/teams/${t.id}`).catch(fail); closeModal(); routingTeams(body); };
  }));
  $$("[data-agent]").forEach((tr) => (tr.onclick = () => editAgent(ov.agents.find((a) => a.id === +tr.dataset.agent), () => routingTeams(body))));
}

async function routingRules(body) {
  const rules = await api("GET", "/routing/rules").catch(fail);
  if (!rules) return;
  const tname = Object.fromEntries((S.teams || []).map((t) => [t.id, t.name]));
  body.innerHTML = `<div class="card table-card"><div class="card-h"><div><h2>Quy tắc phân bổ</h2><div class="muted" style="font-size:12px">Áp dụng quy tắc đầu tiên khớp (theo thứ tự) cho mỗi tương tác mới — xác định nhóm, kỹ năng và mức ưu tiên.</div></div><button class="btn sm primary" id="addRule" style="margin-left:auto">${icon("plus", "sm")}Thêm quy tắc</button></div>
    ${rules.length ? `<div class="table-wrap"><table><thead><tr><th>#</th><th>Quy tắc</th><th>Điều kiện</th><th>Kết quả</th><th>Trạng thái</th></tr></thead><tbody>${rules.map((r) => `<tr class="click" data-rule="${r.id}"><td>${r.position}</td><td><b>${esc(r.name)}</b></td>
      <td>${r.channel ? `<span class="tag">${chBadge(r.channel)} ${CHN[r.channel]?.label}</span>` : '<span class="tag">Mọi kênh</span>'} ${r.keywords ? `<span class="tag">Chứa: ${esc(r.keywords)}</span>` : ""} ${r.vip_only ? '<span class="tag">Chỉ khách VIP</span>' : ""}</td>
      <td>${r.team_id ? `<span class="tag">Nhóm ${esc(tname[r.team_id] || "")}</span>` : ""} ${r.skill ? `<span class="tag sk">${esc(r.skill)}</span>` : ""} ${r.priority != null ? pill(PRIO_PILL[r.priority], PRIO[r.priority]) : ""}</td><td>${r.active ? pill("won", "Đang bật") : pill("low", "Tắt")}</td></tr>`).join("")}</tbody></table></div>`
      : `<div class="empty">Chưa có quy tắc. Ví dụ: tin nhắn chứa “bảo hành, hỏng, lỗi” → nhóm Kỹ thuật, kỹ năng <code>bao-hanh</code>, ưu tiên Cao.</div>`}</div>`;
  const form = (r) => formModal(r ? "Sửa quy tắc" : "Thêm quy tắc phân bổ", [
    { k: "name", label: "Tên quy tắc", required: true }, { k: "position", label: "Thứ tự (nhỏ chạy trước)", type: "number" },
    { k: "channel", label: "Kênh", type: "select", options: { "": "Mọi kênh", ...Object.fromEntries(Object.entries(CHN).map(([k, c]) => [k, c.label])) } },
    { k: "vip_only", label: "Áp dụng cho", type: "select", options: { false: "Mọi khách", true: "Chỉ khách VIP" } },
    { k: "keywords", label: "Tin nhắn đầu chứa một trong các từ (cách nhau dấu phẩy, không phân biệt dấu)", full: true, ph: "bảo hành, hỏng, lỗi" },
    { k: "team_id", label: "→ Giao cho nhóm", type: "select", options: { "": "— Giữ nguyên —", ...Object.fromEntries((S.teams || []).map((t) => [t.id, t.name])) } },
    { k: "skill", label: "→ Yêu cầu kỹ năng", ph: "vd: bao-hanh" },
    { k: "priority", label: "→ Mức ưu tiên", type: "select", options: { "": "— Giữ nguyên —", ...PRIO } },
    { k: "active", label: "Trạng thái", type: "select", options: { true: "Đang bật", false: "Tắt" } },
  ], r ? { ...r, team_id: r.team_id ?? "", priority: r.priority ?? "", channel: r.channel || "", active: String(r.active), vip_only: String(r.vip_only) } : { position: rules.length + 1, active: "true", vip_only: "false" }, async (d) => {
    const data = { ...d, position: Math.round(d.position || 0), team_id: d.team_id ? +d.team_id : null, priority: d.priority === null || d.priority === "" ? null : +d.priority, active: d.active === "true", vip_only: d.vip_only === "true", channel: d.channel || null };
    await api(r ? "PUT" : "POST", r ? `/routing/rules/${r.id}` : "/routing/rules", data); toast("Đã lưu quy tắc"); routingRules(body);
  });
  $("#addRule").onclick = () => form(null);
  $$("[data-rule]").forEach((tr) => (tr.onclick = () => {
    const r = rules.find((x) => x.id === +tr.dataset.rule);
    form(r);
    $("#modalCard .m-foot").insertAdjacentHTML("afterbegin", `<button type="button" class="btn danger" id="delRule" style="margin-right:auto">${icon("trash", "sm")}Xóa</button>`);
    $("#delRule").onclick = async () => { if (!confirm("Xóa quy tắc này?")) return; await api("DELETE", `/routing/rules/${r.id}`).catch(fail); closeModal(); routingRules(body); };
  }));
}

/* ------------------------------------------------------------ internal chat */
async function viewInternal(params) {
  const st = (viewInternal.st ||= { room: "all" });
  if (params.get("room")) st.room = params.get("room");
  const v = $("#view");
  v.innerHTML = `<div class="ichat card"><div class="ic-rooms"><div class="head"><b>Chat nội bộ</b></div><div id="rooms"></div></div>
    <div class="ic-main"><div class="head" id="rhead"></div><div class="thread" id="ithread"></div>
    <form class="composer ic-comp" id="icomp"><div class="ic-pend hidden" id="ipend"></div>
      <div class="rpanel hidden" data-panel="emoji">${FB_EMOJI.map((e) => `<button type="button" class="remo" data-emo="${e}">${e}</button>`).join("")}</div>
      <div class="rpanel stk hidden" data-panel="sticker">${FB_STICKERS.map((n) => `<button type="button" class="rstk" data-stk="${n}" title="Gửi sticker"><img src="/stickers/${n}.png" alt="${n}" loading="lazy"></button>`).join("")}</div>
      <textarea id="itext" placeholder="Nhắn cho đồng nghiệp... (Enter để gửi, kéo thả hoặc Ctrl+V để gửi ảnh / video / tệp)"></textarea>
      <div class="row"><button type="button" class="ricon" data-p="emoji" title="Biểu tượng cảm xúc">😊</button><button type="button" class="ricon" data-p="sticker" title="Sticker — bấm để gửi ngay">${icon("star", "sm")}</button>
        <button type="button" class="ricon" id="iatt" title="Đính kèm ảnh, video, tệp">${icon("clip", "sm")}</button><input type="file" id="ifile" multiple hidden>
        <span class="muted ic-hint">Kéo thả / Ctrl+V để gửi ảnh, video, tệp</span><span style="flex:1"></span><button class="btn primary">${icon("send", "sm")}Gửi</button></div></form></div></div>`;
  let rooms = [], last = 0;
  const drawRooms = async () => {
    rooms = await api("GET", "/internal/rooms").catch(() => rooms);
    if (!$("#rooms")) return;   // đã chuyển sang màn khác trong lúc chờ tải
    $("#rooms").innerHTML = ["all", "team", "dm"].map((kind) => {
      const list = rooms.filter((r) => r.kind === kind);
      if (!list.length) return "";
      return `<div class="rgroup">${{ all: "Kênh", team: "Nhóm", dm: "Tin nhắn riêng" }[kind]}</div>` + list.map((r) => `<div class="room ${r.room === st.room ? "on" : ""}" data-room="${r.room}">
        ${r.kind === "dm" ? `<span class="av-wrap">${avatar(r.name, null, "sm")}<span class="pdot ${r.presence}"></span></span>` : `<span class="hash">#</span>`}
        <div class="grow"><b>${esc(r.name)}</b><small>${esc(r.last_text || "")}</small></div>${r.unread ? `<span class="badge-n">${r.unread}</span>` : ""}</div>`).join("");
    }).join("");
    $$(".room").forEach((el) => (el.onclick = () => { st.room = el.dataset.room; last = 0; openRoom(); drawRooms(); }));
  };
  const fsz = (n) => (n > 1048576 ? (n / 1048576).toFixed(1) + " MB" : Math.max(1, Math.round(n / 1024)) + " KB");
  const iatt = (a) => a.type === "sticker" ? `<img class="ist" src="${esc(a.url)}" alt="${esc(a.name || "sticker")}">`
    : a.type === "image" ? `<a href="${esc(a.url)}" target="_blank" rel="noopener"><img class="iimg" src="${esc(a.url)}" alt="${esc(a.name || "")}" loading="lazy"></a>`
    : a.type === "video" ? `<video class="ivid" src="${esc(a.url)}" controls preload="metadata"></video>`
    : a.type === "audio" ? `<audio class="iaud" src="${esc(a.url)}" controls></audio>`
    : `<a class="ifile" href="${esc(a.url)}" target="_blank" rel="noopener" download="${esc(a.name || "")}">${icon("clip")}<span><b>${esc(a.name || "Tệp")}</b><small>${a.size ? fsz(a.size) : ""}</small></span></a>`;
  const RX = ["👍", "❤️", "😆", "😮", "😢", "😡"];
  const rxHtml = (m) => (m.reactions || []).map((r) => `<button type="button" class="irxc ${r.mine ? "on" : ""}" data-rx="${esc(r.emoji)}" title="${esc(r.users.join(", "))}">${r.emoji}<b>${r.count}</b></button>`).join("");
  const msgHtml = (m) => {
    const me = m.user_id === S.me.id, atts = m.attachments || [], bare = !m.text && atts.length > 0 && atts.every((a) => a.type === "sticker");
    return `<div class="imsg ${me ? "me" : ""}" data-id="${m.id}">${me ? "" : avatar(m.user_name, null, "sm")}<div class="ib"><div class="h"><b>${esc(m.user_name || "")}</b> ${fmtTime(m.created_at)}</div>
      <div class="ibw"><div class="bubble ${me ? "out" : "in"} ${bare ? "bare" : ""}">${atts.map(iatt).join("")}${m.text ? `<span class="itx">${esc(m.text)}</span>` : ""}${m.conversation_id ? `<a href="#/inbox?c=${m.conversation_id}" class="clink">→ Mở hội thoại #${m.conversation_id}</a>` : ""}</div>
        <div class="ibar"><button type="button" class="ibtn" title="Thả cảm xúc">☺</button><div class="ipop">${RX.map((e) => `<button type="button" data-rxp="${e}">${e}</button>`).join("")}</div></div></div>
      <div class="irx">${rxHtml(m)}</div></div></div>`;
  };
  const openRoom = async () => {
    const r = rooms.find((x) => x.room === st.room) || { name: "Kênh chung", kind: "all" };
    $("#rhead").innerHTML = `${r.kind === "dm" ? avatar(r.name, null, "sm") : '<span class="hash">#</span>'}<b>${esc(r.name)}</b>${r.kind === "dm" ? `<span class="pres"><span class="pdot ${r.presence}"></span>${PRESENCE[r.presence] || ""}</span>` : ""}`;
    const msgs = await api("GET", `/internal/messages?room=${encodeURIComponent(st.room)}`).catch(fail) || [];
    if (!$("#ithread")) return;
    $("#ithread").innerHTML = msgs.length ? msgs.map(msgHtml).join("") : '<div class="empty">Chưa có tin nhắn. Hãy bắt đầu trao đổi!</div>';
    last = msgs.length ? msgs[msgs.length - 1].id : 0;
    $("#ithread").scrollTop = 1e9; $("#itext").focus(); pollUnread();
  };
  let polling = false;
  const poll = async () => {
    if (polling) return; polling = true;   // tránh hai lượt nạp chạy chồng nhau làm lặp tin
    try {
      const msgs = await api("GET", `/internal/messages?room=${encodeURIComponent(st.room)}&after=${last}`).catch(() => []);
      const fresh = msgs.filter((m) => !$(`#ithread .imsg[data-id="${m.id}"]`));
      if (msgs.length) { last = msgs[msgs.length - 1].id; if (fresh.length) { if ($("#ithread .empty")) $("#ithread").innerHTML = ""; $("#ithread").insertAdjacentHTML("beforeend", fresh.map(msgHtml).join("")); $("#ithread").scrollTop = 1e9; } }
    } finally { polling = false; }
  };
  $("#itext").onkeydown = (e) => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); $("#icomp").requestSubmit(); } };
  /* ---- đính kèm: chọn tệp / kéo thả / Ctrl+V; sticker gửi ngay; thả cảm xúc vào tin */
  let pend = [];
  const drawPend = () => {
    const el = $("#ipend"); el.classList.toggle("hidden", !pend.length);
    el.innerHTML = pend.map((f, i) => `<div class="rchip ${f.status}">${f.kind === "image" && f.url ? `<img src="${esc(f.url)}" alt="">` : `<span class="fext">${icon(f.kind === "video" ? "play" : "clip", "sm")}</span>`}<div><b>${esc(f.name)}</b><small>${f.status === "up" ? "Đang tải lên…" : f.status === "err" ? esc(f.error || "Lỗi") : fsz(f.size || 0)}</small></div><button type="button" data-prm="${i}" title="Bỏ">✕</button></div>`).join("");
    $$("[data-prm]", el).forEach((b) => (b.onclick = () => { pend.splice(+b.dataset.prm, 1); drawPend(); }));
  };
  const addFiles = async (files) => {
    for (const f of [...files].slice(0, 10 - pend.length)) {
      const it = { name: f.name || "tệp", size: f.size, kind: (f.type || "").startsWith("image/") ? "image" : (f.type || "").startsWith("video/") ? "video" : "file", status: "up" };
      pend.push(it); drawPend();
      try { const fd = new FormData(); fd.append("file", f, f.name || "tệp"); const r = await api("POST", "/uploads?channel=internal", fd, true); Object.assign(it, { id: r.id, url: r.url, kind: r.kind === "image" || r.kind === "video" ? r.kind : "file", size: r.size, status: "ok" }); }
      catch (e) { it.status = "err"; it.error = e.message; }
      drawPend();
    }
  };
  $("#iatt").onclick = () => $("#ifile").click();
  $("#ifile").onchange = (e) => { const fs = [...e.target.files]; e.target.value = ""; addFiles(fs); };
  dropZone($(".ic-main"), addFiles, { label: "Thả ảnh, video hoặc tệp để gửi cho đồng nghiệp" });
  $$("#icomp [data-p]").forEach((b) => (b.onclick = () => { const n = b.dataset.p; $$("#icomp .rpanel").forEach((x) => x.classList.toggle("hidden", x.dataset.panel !== n || !x.classList.contains("hidden"))); }));
  $$("#icomp [data-emo]").forEach((b) => (b.onclick = () => { const t = $("#itext"), i = t.selectionStart ?? t.value.length; t.value = t.value.slice(0, i) + b.dataset.emo + t.value.slice(t.selectionEnd ?? i); t.focus(); t.selectionStart = t.selectionEnd = i + b.dataset.emo.length; }));
  const send = async (extra) => {
    const t = $("#itext").value.trim();
    if (pend.some((f) => f.status === "up")) return toast("Đợi tải tệp lên xong", true);
    const ids = pend.filter((f) => f.status === "ok").map((f) => f.id);
    if (!t && !ids.length && !extra?.sticker) return;
    await api("POST", "/internal/messages", { room: st.room, text: t, upload_ids: ids, ...extra }).catch(fail);
    if (!extra?.sticker) { $("#itext").value = ""; pend = []; drawPend(); }
    $$("#icomp .rpanel").forEach((x) => x.classList.add("hidden"));
    poll(); drawRooms();
  };
  $$("#icomp [data-stk]").forEach((b) => (b.onclick = () => send({ sticker: b.dataset.stk })));
  $("#icomp").onsubmit = (e) => { e.preventDefault(); send(); };
  $("#ithread").addEventListener("click", async (e) => {
    const b = e.target.closest("[data-rx],[data-rxp]"); if (!b) return;
    const row = b.closest(".imsg"); if (!row) return;
    const r = await api("POST", `/internal/messages/${row.dataset.id}/react`, { emoji: b.dataset.rx || b.dataset.rxp }).catch(fail);
    if (r) $(".irx", row).innerHTML = rxHtml(r);
  });
  // cảm xúc của người khác: nạp lại 60 tin gần nhất rồi cập nhật dòng cảm xúc (không vẽ lại cả khung chat)
  const refreshRx = async () => {
    const msgs = await api("GET", `/internal/messages?room=${encodeURIComponent(st.room)}&limit=60`).catch(() => []);
    for (const m of msgs) { const row = $(`#ithread .imsg[data-id="${m.id}"] .irx`); if (row) { const h = rxHtml(m); if (row.innerHTML !== h) row.innerHTML = h; } }
  };
  await drawRooms(); await openRoom();
  S.onRt = (k) => { if (k.has("internal")) { poll(); drawRooms(); refreshRx(); } };
  S.timers.push(setInterval(() => { if (!S.rtLive) poll(); }, 3000), setInterval(drawRooms, 10000));
}

/* ------------------------------------------------------------ quick replies */
async function viewQuick() {
  const list = await loadQuick();
  const v = $("#view");
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Mẫu trả lời nhanh</h1><p>Trong khung soạn tin, gõ <code>/</code> + từ khóa để chèn mẫu. Biến: <code>{ten_khach}</code>, <code>{ten_nhan_vien}</code></p></div>
    <button class="btn primary" id="addQ">${icon("plus", "sm")}Thêm mẫu</button></div>
    <div class="card table-card"><div class="table-wrap"><table><thead><tr><th>Từ khóa</th><th>Tiêu đề</th><th>Nội dung</th><th>Phạm vi</th></tr></thead><tbody>
    ${list.map((q) => `<tr class="click" data-q="${q.id}"><td><code>/${esc(q.shortcut)}</code></td><td><b>${esc(q.title)}</b></td><td class="t2" style="max-width:520px;white-space:pre-wrap">${esc(q.content.slice(0, 220))}</td><td>${q.shared ? pill("proposal", "Dùng chung") : pill("low", "Cá nhân")}</td></tr>`).join("")
      || `<tr><td colspan="4"><div class="empty">Chưa có mẫu. Ví dụ: <code>/chao</code> — “Dạ em chào {ten_khach}, em là {ten_nhan_vien}, em có thể hỗ trợ gì ạ?”</div></td></tr>`}</tbody></table></div></div>`;
  const form = (q) => formModal(q ? "Sửa mẫu" : "Thêm mẫu trả lời nhanh", [
    { k: "shortcut", label: "Từ khóa (không dấu, không khoảng trắng)", required: true, ph: "chao" }, { k: "title", label: "Tiêu đề", required: true, ph: "Lời chào" },
    { k: "content", label: "Nội dung", type: "textarea", required: true, full: true, ph: "Dạ em chào {ten_khach}..." },
    { k: "shared", label: "Phạm vi", type: "select", options: isManager() ? { true: "Dùng chung cho cả công ty", false: "Chỉ mình tôi" } : { false: "Chỉ mình tôi" } },
  ], q ? { ...q, shared: String(q.shared) } : { shared: isManager() ? "true" : "false" }, async (d) => {
    await api(q ? "PUT" : "POST", q ? `/quick-replies/${q.id}` : "/quick-replies", { ...d, shortcut: (d.shortcut || "").trim().replace(/^\//, ""), shared: d.shared === "true" }); toast("Đã lưu"); viewQuick();
  });
  $("#addQ").onclick = () => form(null);
  $$("[data-q]").forEach((tr) => (tr.onclick = () => {
    const q = list.find((x) => x.id === +tr.dataset.q);
    form(q);
    $("#modalCard .m-foot").insertAdjacentHTML("afterbegin", `<button type="button" class="btn danger" id="delQ" style="margin-right:auto">${icon("trash", "sm")}Xóa</button>`);
    $("#delQ").onclick = async () => { if (!confirm("Xóa mẫu này?")) return; await api("DELETE", `/quick-replies/${q.id}`).catch(fail); closeModal(); viewQuick(); };
  }));
}

/* ------------------------------------------------------------ channel setup */
async function viewChannels() {
  const v = $("#view");
  let c;
  try { c = await api("GET", "/channels"); } catch (e) { v.innerHTML = ""; return fail(e); }
  // Secrets use a text input masked by CSS (no type=password) so browsers never pair these fields with the saved CRM login.
  const inp = (k, label, ph, secret) => `<label>${label}<input name="${k}" type="text" value="${esc(c[k])}" placeholder="${esc(ph || "")}" autocomplete="off" spellcheck="false" data-lpignore="true" data-1p-ignore data-form-type="other"${secret ? ' class="secret"' : ""}></label>`;
  const sel = (k, label, options) => `<label>${label}<select name="${k}">${opts(options, c[k])}</select></label>`;
  const chk = (k, label, def = "0") => `<label class="switch"><input type="checkbox" name="${k}" ${(c[k] || def) === "1" ? "checked" : ""}>${label}</label>`;
  const copy = (val, label) => `<label>${label}<div class="copy-field"><input readonly value="${esc(val)}"><button type="button" class="btn sm" data-copy="${esc(val)}">${icon("copy", "sm")}</button></div></label>`;
  const status = (on) => `<span class="status ${on ? "on" : "off"}">${on ? "● Đã kết nối" : "Chưa kết nối"}</span>`;
  const help = (steps) => `<details><summary class="t2" style="cursor:pointer;font-weight:500">Hướng dẫn kết nối</summary><ol class="steps" style="margin-top:8px">${steps.map((s) => `<li>${s}</li>`).join("")}</ol></details>`;
  const card = (id, logo, cls, title, sub, ready, body, test, extra = "") => `<form class="card ch-card" data-form="${id}"><div class="card-h"><div class="ch-logo ${cls}">${logo}</div><div style="margin-right:auto"><h2>${title}</h2><div class="muted" style="font-size:12px">${sub}</div></div>${status(ready)}</div>
    <div class="card-b" style="display:grid;gap:12px">${body}</div><div class="m-foot">${extra}${test ? `<button type="button" class="btn" data-test="${test}">${icon("refresh", "sm")}Kiểm tra kết nối</button>` : ""}<button class="btn primary">Lưu</button></div></form>`;
  const embed = `<script src="${c.base_url}/widget.js" data-key="${c.livechat_key}" async></script>`;
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Kênh kết nối</h1><p>Gom mọi kênh chăm sóc khách hàng về Hộp thư đa kênh</p></div><div class="actions"><a class="btn" href="#/calls?tab=setup">${icon("phone", "sm")}Tổng đài gọi điện (Asterisk / FreePBX)</a></div></div>
  <div class="card" style="margin-bottom:16px"><div class="card-b" style="display:flex;align-items:center;gap:16px;flex-wrap:wrap">
    <label class="switch"><input type="checkbox" id="autoLead" ${c.auto_create_lead === "1" ? "checked" : ""}>Tự động tạo khách tiềm năng khi có người mới liên hệ lần đầu</label>
    <span class="muted" style="font-size:13px">Tương tác được phân bổ cho nhân viên theo cấu hình ở <a href="#/routing">Điều phối tương tác</a>.</span></div></div>
  <div class="grid ch-grid">
    ${card("ai", icon("sparkles"), "ch-ai", "Trí tuệ nhân tạo (Claude AI)", "Chấm điểm khách, gợi ý trả lời, soạn email, trợ lý phân tích", c.ai_ready, `
      ${chk("ai_enabled", "Bật tính năng AI trong CRM", "1")}
      ${inp("ai_api_key", "Khóa API Claude (API key)", c.ai_source === "env" ? "đang dùng khóa trong file .env trên server" : "sk-ant-...", 1)}
      ${sel("ai_model", "Mô hình AI", c.ai_models || {})}
      <small class="muted">Khóa lưu ở đây được ưu tiên hơn <code>ANTHROPIC_API_KEY</code> trong file <code>.env</code>. Áp dụng ngay, không cần khởi động lại.</small>
      ${help(["Vào <b>platform.claude.com</b> (Claude Console) → đăng nhập / tạo tài khoản.", "Nạp tín dụng trong mục <b>Billing</b>.", "Vào <b>API Keys</b> → <b>Create Key</b>, chép khóa (bắt đầu bằng <code>sk-ant-</code>) dán vào ô trên, bấm <b>Lưu</b>.", "Bấm <b>Kiểm tra kết nối</b> — kiểm tra không tốn phí.", "Gợi ý: Opus 5.5 cho chất lượng tốt nhất; Haiku 5.5 rẻ nhất nếu dùng nhiều."])}`, "ai", c.ai_source === "crm" ? `<button type="button" class="btn" id="aiClear">Xóa khóa</button>` : "")}
    ${card("zalo", "Z", "ch-zalo", "Zalo Official Account", "Nhắn tin tư vấn qua Zalo OA", c.zalo_ready, `
      ${copy(c.zalo_webhook, "Địa chỉ nhận sự kiện (Webhook URL) — dán vào Zalo Developers")}
      <div class="form">${inp("zalo_app_id", "ID ứng dụng (App ID)")}${inp("zalo_app_secret", "Khóa bí mật ứng dụng (App Secret Key)", "", 1)}</div>
      ${inp("zalo_oa_secret_key", "Khóa bí mật OA (OA Secret Key) — xác thực webhook", "", 1)}
      ${inp("zalo_access_token", "Mã truy cập OA (Access Token)", "", 1)}
      ${inp("zalo_refresh_token", "Mã làm mới (Refresh Token) — để tự gia hạn", "", 1)}
      ${c.zalo_token_expires ? `<small class="muted">Mã truy cập hết hạn lúc ${new Date(+c.zalo_token_expires * 1000).toLocaleString("vi-VN")} — hệ thống tự gia hạn.</small>` : ""}
      ${help(["Vào <b>developers.zalo.me</b> → tạo ứng dụng, liên kết với Official Account.", "Lấy <b>App ID</b>, <b>App Secret Key</b>; trong mục Webhook lấy <b>OA Secret Key</b>.", "Dán Webhook URL ở trên, bật sự kiện <code>user_send_text</code>, <code>user_send_image</code>, <code>follow</code>, <code>oa_send_text</code>.", "Dùng <b>API Explorer</b> lấy Access Token và Refresh Token, dán vào đây.", "Webhook URL phải là <b>HTTPS</b>."])}`, "zalo", `<button type="button" class="btn" id="zRefresh">Gia hạn mã</button>`)}
    ${card("messenger", "M", "ch-messenger", "Facebook Messenger & Bình luận", "Tin nhắn và bình luận Fanpage", c.messenger_ready, `
      ${copy(c.messenger_webhook, "Địa chỉ nhận sự kiện (Callback URL) — dán vào Meta for Developers")}
      ${inp("fb_verify_token", "Mã xác minh (Verify Token) — tự đặt, dán giống hệt bên Meta", "vd: saleflow-" + Math.random().toString(36).slice(2, 8))}
      ${inp("fb_app_secret", "Khóa bí mật ứng dụng (App Secret)", "", 1)}
      ${inp("fb_page_token", "Mã truy cập Trang (Page Access Token)", "", 1)}
      ${help(["Vào <b>developers.facebook.com</b> → tạo ứng dụng loại Business, thêm sản phẩm <b>Messenger</b>.", "Lưu Verify Token ở đây trước, rồi cấu hình Webhook với Callback URL + Verify Token, đăng ký <code>messages</code>, <code>message_echoes</code>, <code>feed</code>.", "Tạo <b>Page Access Token</b> và đăng ký (subscribe) Trang vào ứng dụng.", "Lấy <b>App Secret</b> trong Cài đặt ứng dụng → Thông tin cơ bản.", "Quyền cần có: <code>pages_messaging</code>, <code>pages_read_engagement</code>, <code>pages_read_user_content</code>, <code>pages_manage_engagement</code>, <code>pages_manage_metadata</code>."])}`, "messenger")}
    ${card("whatsapp", "W", "ch-whatsapp", "WhatsApp Business", "Qua WhatsApp Cloud API của Meta", c.whatsapp_ready, `
      ${copy(c.whatsapp_webhook, "Địa chỉ nhận sự kiện (Callback URL)")}
      ${inp("wa_verify_token", "Mã xác minh (Verify Token) — tự đặt", "vd: wa-" + Math.random().toString(36).slice(2, 8))}
      <div class="form">${inp("wa_phone_id", "ID số điện thoại (Phone number ID)")}${inp("wa_app_secret", "Khóa bí mật ứng dụng (App Secret)", "để trống nếu dùng chung ứng dụng Messenger", 1)}</div>
      ${inp("wa_token", "Mã truy cập (Access Token — nên dùng System User token vĩnh viễn)", "", 1)}
      ${help(["Trong ứng dụng Meta, thêm sản phẩm <b>WhatsApp</b> và thêm số điện thoại doanh nghiệp.", "Chép <b>Phone number ID</b> và tạo <b>Access Token</b> (System User trong Business Settings, quyền <code>whatsapp_business_messaging</code>).", "Mục Webhooks của WhatsApp: dán Callback URL + Verify Token, đăng ký trường <code>messages</code>.", "WhatsApp chỉ cho trả lời tự do trong 24 giờ kể từ tin nhắn cuối của khách."])}`, "whatsapp")}
    ${card("email", "@", "ch-email", "Email", "Gửi qua SMTP, nhận thư qua IMAP (kiểm tra mỗi phút)", c.email_ready, `
      ${chk("email_enabled", "Bật kênh Email")}
      <div class="form">${inp("email_address", "Địa chỉ email doanh nghiệp", "cskh@congty.vn")}${inp("email_from_name", "Tên hiển thị người gửi", "CSKH Công ty")}</div>
      <div class="sub-h">Gửi thư (SMTP)</div>
      <div class="form three">${inp("smtp_host", "Máy chủ", "smtp.gmail.com")}${inp("smtp_port", "Cổng", "587")}${sel("smtp_security", "Bảo mật", { starttls: "STARTTLS (587)", ssl: "SSL (465)", none: "Không" })}</div>
      <div class="form">${inp("smtp_user", "Tài khoản đăng nhập")}${inp("smtp_pass", "Mật khẩu / Mật khẩu ứng dụng", "", 1)}</div>
      <div class="sub-h">Nhận thư (IMAP)</div>
      <div class="form three">${inp("imap_host", "Máy chủ", "imap.gmail.com")}${inp("imap_port", "Cổng", "993")}${inp("imap_user", "Tài khoản", "để trống = như SMTP")}</div>
      ${inp("imap_pass", "Mật khẩu IMAP", "", 1)}
      <label>Chữ ký email<textarea name="email_signature" style="min-height:60px">${esc(c.email_signature)}</textarea></label>
      ${help(["Gmail / Google Workspace: bật xác minh 2 bước, tạo <b>Mật khẩu ứng dụng</b> và dùng cho cả SMTP & IMAP (smtp.gmail.com:587, imap.gmail.com:993).", "Email mới chưa đọc trong hộp thư đến sẽ tự vào CRM và được đánh dấu đã đọc.", "Nên dùng một hộp thư riêng cho CSKH."])}`, "email")}
    ${card("sms", "S", "ch-sms", "SMS", "Gửi và nhận tin nhắn SMS", c.sms_ready, `
      ${sel("sms_provider", "Nhà cung cấp", { "": "— Chọn —", twilio: "Twilio", http: "Cổng SMS khác (HTTP API)" })}
      <div class="form">${inp("sms_from", "Số / tên thương hiệu gửi", "+1415... hoặc BRANDNAME")}${inp("sms_twilio_sid", "Twilio Account SID")}</div>
      ${inp("sms_twilio_token", "Twilio Auth Token", "", 1)}
      ${copy(c.sms_webhook, "Twilio — địa chỉ nhận SMS đến (Messaging webhook)")}
      <div class="sub-h">Cổng SMS khác</div>
      <div class="form">${inp("sms_http_url", "Địa chỉ API gửi tin (nhận JSON {to, text, from})", "https://...")}${inp("sms_http_token", "Mã xác thực (Bearer token)", "", 1)}</div>
      ${copy(c.sms_generic_webhook, "Địa chỉ để nhà cung cấp chuyển SMS đến (POST JSON {from, text})")}`, "sms")}
    ${card("web", icon("inbox"), "ch-web", "Chat trực tiếp trên website", "Khung chat nhúng vào website của bạn", c.web_ready, `
      ${chk("livechat_enabled", "Bật chat trên website")}
      ${copy(embed, "Mã nhúng — dán trước thẻ &lt;/body&gt; của website")}
      <div class="form">${inp("livechat_title", "Tiêu đề khung chat", "Hỗ trợ trực tuyến")}<label>Màu chủ đạo<input type="color" name="livechat_color" value="${esc(c.livechat_color || "#4f46e5")}" style="height:40px;padding:4px"></label></div>
      ${inp("livechat_welcome", "Lời chào", "Xin chào 👋 Chúng tôi có thể giúp gì cho anh/chị?")}
      ${chk("livechat_ask_info", "Hỏi tên & số điện thoại trước khi chat", "1")}
      <a class="btn sm" href="/widget-demo.html?key=${encodeURIComponent(c.livechat_key)}" target="_blank" rel="noopener" style="justify-self:start">${icon("link", "sm")}Mở trang thử khung chat</a>`, null)}
    ${card("app", "A", "ch-app", "Chat trong ứng dụng di động", "Tích hợp chat vào app của doanh nghiệp qua API", c.app_ready, `
      ${chk("app_chat_enabled", "Bật chat ứng dụng")}
      ${inp("app_chat_key", "Khóa ứng dụng (X-App-Key)", "bấm Tạo khóa", 1)}
      <details><summary class="t2" style="cursor:pointer;font-weight:500">Tài liệu API cho lập trình viên</summary><pre class="api-doc">1) Mở phiên (mỗi người dùng app một visitor_id cố định, vd user id):
POST ${c.base_url}/api/livechat/session
Header: X-App-Key: &lt;khóa&gt;
{"channel":"app","visitor_id":"user123","name":"Nguyễn Văn A","phone":"0900000000"}
→ {"token": "...", "visitor_id": "user123", ...}

2) Gửi tin:
POST ${c.base_url}/api/livechat/messages
{"channel":"app","visitor_id":"user123","token":"...","text":"Xin chào"}

3) Nhận tin (gọi định kỳ 3–5 giây, after = id tin cuối đã nhận):
GET ${c.base_url}/api/livechat/messages?channel=app&amp;visitor_id=user123&amp;token=...&amp;after=0</pre></details>`, null, `<button type="button" class="btn" id="genKey">Tạo khóa mới</button>`)}
  </div>`;
  $$("[data-copy]", v).forEach((b) => (b.onclick = () => { navigator.clipboard.writeText(b.dataset.copy); toast("Đã sao chép"); }));
  $$("form[data-form]", v).forEach((form) => (form.onsubmit = (e) => {
    e.preventDefault();
    const data = {};
    $$("input[name], select[name], textarea[name]", form).forEach((i) => { data[i.name] = i.type === "checkbox" ? (i.checked ? "1" : "0") : i.value; });
    busy(e.submitter, async () => { await api("PUT", "/channels", data); toast("Đã lưu cấu hình"); if (form.dataset.form === "ai") S.me = await api("GET", "/auth/me"); viewChannels(); });
  }));
  $("#autoLead").onchange = (e) => api("PUT", "/channels", { auto_create_lead: e.target.checked ? "1" : "0" }).then(() => toast("Đã lưu")).catch(fail);
  $$("[data-test]", v).forEach((b) => (b.onclick = () => busy(b, async () => { const r = await api("POST", `/channels/${b.dataset.test}/test`); toast("Kết nối thành công: " + r.name); })));
  $("#aiClear")?.addEventListener("click", (e) => { if (confirm("Xóa API key Claude đã lưu trong CRM?")) busy(e.currentTarget, async () => { await api("PUT", "/channels", { clear: ["ai_api_key"] }); toast("Đã xóa khóa"); viewChannels(); }); });
  $("#zRefresh").onclick = (e) => busy(e.currentTarget, async () => { await api("POST", "/channels/zalo/refresh"); toast("Đã gia hạn mã Zalo"); viewChannels(); });
  $("#genKey").onclick = () => { const k = Array.from(crypto.getRandomValues(new Uint8Array(20)), (b) => b.toString(16).padStart(2, "0")).join(""); const i = $('input[name="app_chat_key"]'); i.classList.remove("secret"); i.value = k; toast("Đã tạo khóa — bấm Lưu để áp dụng"); };
}


/* ============================================================ Giám sát nhân viên */
// Hai màn: «Đang làm việc» (sẵn sàng + bận, dạng thẻ trực tiếp) và «Ngoại tuyến» (bảng gọn).
// Bộ lọc thông minh: nhóm (đếm trực tiếp), lọc nhanh theo tình huống, tìm kiếm, sắp xếp — nhớ lựa chọn trên máy.
const MON_KEY = "sf_monitor";
const monSt = () => {
  let o = {};
  try { o = JSON.parse(localStorage.getItem(MON_KEY) || "{}"); } catch { /* bỏ qua */ }
  const teams = Array.isArray(o.teams) ? o.teams : o.team ? [o.team] : [];
  return { quick: "", q: "", sort: "status", ...o, teams, tq: "", tOpen: false };
};
const monSave = (st) => { try { localStorage.setItem(MON_KEY, JSON.stringify({ teams: st.teams, quick: st.quick, sort: st.sort })); } catch { /* bỏ qua */ } };
const NO_TEAM = "__none";
const MON_QUICK = {
  online: [["", "Tất cả"], ["ready", "Sẵn sàng"], ["busy", "Đang bận"], ["waiting", "Có khách chờ"], ["full", "Quá tải ≥ 80%"], ["free", "Còn nhận được"], ["idle", "Rảnh, chưa có khách"], ["manual", "Không nhận tự động"]],
  offline: [["", "Tất cả"], ["today", "Hôm nay có làm"], ["holding", "Còn giữ hội thoại"], ["long", "Vắng > 1 ngày"], ["never", "Chưa từng đăng nhập"]],
};
async function viewMonitor(params) {
  await fbpSettings();
  const v = $("#view");
  const tab = ["online", "offline", "sessions"].includes(params.get("tab")) ? params.get("tab") : "online";
  const st = monSt();
  if (params.get("team") != null) st.teams = params.get("team") ? params.get("team").split(",") : [];
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Giám sát nhân viên</h1><p>Trạng thái làm việc theo thời gian thực, tải hội thoại, lý do bận và nhật ký phiên</p></div>${fbpMulti() ? `<div class="row" style="gap:8px"><span class="muted" style="font-size:12px">Bình luận Fanpage:</span>${fbpSelHtml("monPg")}</div>` : ""}</div>
    <div class="seg mon-tabs" style="margin-bottom:16px">${[["online", "Đang làm việc", "dot-on"], ["offline", "Ngoại tuyến", "dot-off"], ["sessions", "Nhật ký phiên hội thoại", ""]]
      .map(([k, l, d]) => `<button onclick="location.hash='#/monitor?tab=${k}'" class="${tab === k ? "on" : ""}">${d ? `<span class="pdot ${d === "dot-on" ? "online" : "offline"}"></span>` : icon("clock", "sm")}${l}${d ? `<span class="n" id="mt-${k}"></span>` : ""}</button>`).join("")}</div>
    <div id="mbody"></div>`;
  if (tab === "sessions") return monitorSessions($("#mbody"), params);
  const body = $("#mbody");
  const isOn = (a) => a.presence === "online" || a.presence === "busy" || a.presence === "away";
  const pres = (a) => (a.presence === "away" ? "busy" : a.presence || "offline");
  const loadPct = (a) => (a.open / Math.max(1, a.max_chats)) * 100;
  let d = null, now = Date.now();
  const since = (t) => (t ? dur((now - parseDt(t).getTime()) / 1000) : "—");
  const ts = (t) => (t ? parseDt(t).getTime() : 0);
  const tkey = (a) => a.team_name || NO_TEAM;
  const tname = (k) => (k === NO_TEAM ? "Chưa có nhóm" : k);
  const match = (a) => {
    if (st.teams.length && !st.teams.includes(tkey(a))) return false;
    if (st.q) { const q = st.q.toLowerCase(); if (!`${a.name} ${a.email} ${a.team_name || ""}`.toLowerCase().includes(q)) return false; }
    const p = pres(a), offSec = a.last_seen ? (now - parseDt(a.last_seen).getTime()) / 1000 : Infinity;
    switch (st.quick) {
      case "ready": return p === "online";
      case "busy": return p === "busy";
      case "waiting": return a.waiting > 0;
      case "full": return loadPct(a) >= 80;
      case "free": return p === "online" && a.accept_chats && a.open < a.max_chats;
      case "idle": return a.open === 0;
      case "manual": return !a.accept_chats;
      case "today": return a.online_sec_today + a.busy_sec_today > 0 || a.sessions_today > 0;
      case "holding": return a.open > 0;
      case "long": return offSec > 86400;
      case "never": return !a.last_seen;
      default: return true;
    }
  };
  const sorters = {
    status: (a, b) => ({ online: 0, busy: 1, offline: 2 }[pres(a)] - { online: 0, busy: 1, offline: 2 }[pres(b)]) || b.waiting - a.waiting || a.name.localeCompare(b.name),
    load: (a, b) => loadPct(b) - loadPct(a) || a.name.localeCompare(b.name),
    waiting: (a, b) => b.waiting - a.waiting || b.open - a.open,
    since: (a, b) => ts(a.since) - ts(b.since),
    handled: (a, b) => b.handled_today - a.handled_today,
    seen: (a, b) => ts(b.last_seen) - ts(a.last_seen),
    name: (a, b) => a.name.localeCompare(b.name),
  };
  const SORTS = tab === "online"
    ? { status: "Ưu tiên: bận / có khách chờ", load: "Tải cao nhất", waiting: "Nhiều khách chờ", since: "Ở trạng thái lâu nhất", handled: "Xử lý nhiều nhất hôm nay", name: "Tên A–Z" }
    : { seen: "Hoạt động gần nhất", since: "Vắng lâu nhất", handled: "Xử lý nhiều nhất hôm nay", name: "Tên A–Z" };
  if (!SORTS[st.sort]) st.sort = Object.keys(SORTS)[0];
  if (!MON_QUICK[tab].some(([k]) => k === st.quick)) st.quick = "";

  const setPresence = (a) => formModal(`Đặt trạng thái cho ${a.name}`, [
    { k: "status", label: "Trạng thái", type: "select", options: { online: "Sẵn sàng", busy: "Bận", offline: "Ngoại tuyến" }, full: true },
    { k: "reason", label: "Lý do (khi Bận)", type: "datalist", options: d.busy_reasons, full: true }],
    { status: pres(a), reason: a.reason || "" },
    async (x) => { await api("POST", `/monitor/agents/${a.id}/presence`, x); toast("Đã đổi trạng thái"); load(); });
  const timeline = async (a) => {
    const rows = await api("GET", `/monitor/agents/${a.id}/timeline`).catch(fail);
    if (!rows) return;
    openModal(`<div class="m-head"><h2>Trạng thái hôm nay — ${esc(a.name)}</h2><button class="icon-btn" data-close>${icon("x")}</button></div>
      <div class="m-body">${rows.length ? `<div class="timeline">${rows.map((r) => `<div class="tl-row"><span class="pdot ${r.status}"></span><b>${hhmm(r.started_at)} – ${r.ended_at ? hhmm(r.ended_at) : "nay"}</b><span>${esc(presLabel(r.status, r.reason))}</span><small class="muted">${dur(((r.ended_at ? parseDt(r.ended_at) : new Date()) - parseDt(r.started_at)) / 1000)} · ${{ user: "tự chọn", supervisor: "quản lý đặt", timeout: "tự động (đóng CRM)", auto: "tự động (mở CRM)", logout: "đăng xuất" }[r.source] || r.source || ""}</small></div>`).join("")}</div>` : '<p class="muted">Chưa có dữ liệu hôm nay.</p>'}
      <p class="muted" style="font-size:12px;margin-bottom:0">Trên máy chủ: <code>saleflow-logs --agents -a ${esc(a.email)}</code></p></div>`);
  };
  const actions = (a) => `<button class="btn sm" data-tl="${a.id}" title="Dòng thời gian trạng thái hôm nay">${icon("clock", "sm")}</button><button class="btn sm" data-set="${a.id}">Đặt trạng thái</button>`;

  const card = (a) => {
    const p = pres(a), lp = loadPct(a);
    const reasons = Object.entries(a.busy_reasons_today || {}).sort((x, y) => y[1] - x[1]).map(([r, sec]) => `${esc(r)} ${dur(sec)}`).join(", ");
    const alert = a.waiting ? "warn" : lp >= 100 ? "full" : "";
    return `<div class="ag-card ${p} ${alert}">
      <div class="ag-top">${avatar(a.name, null, "", null)}<div class="grow"><b>${esc(a.name)}</b><div class="muted ag-sub">${esc(a.team_name || "Chưa có nhóm")} · ${esc(LABELS.role[a.role] || a.role)}${a.accept_chats ? "" : ` · <span title="Không nhận phân bổ tự động">tự nhận tay</span>`}</div></div>
        <div class="ag-state"><span class="mstat ${p}"><span class="pdot ${p}"></span>${PRESENCE[p]}</span><small class="muted">${since(a.since)}</small></div></div>
      ${p === "busy" && a.reason ? `<div class="mreason">${icon("info", "sm")}${esc(a.reason)}</div>` : ""}
      <div class="ag-load"><div class="ag-load-h"><span>Đang xử lý</span><b class="${lp >= 100 ? "bad" : lp >= 80 ? "warn" : ""}">${a.open}/${a.max_chats}</b>${a.waiting ? `<span class="ag-wait">${a.waiting} khách chờ trả lời</span>` : ""}</div>
        <div class="load wide"><i class="${lp >= 100 ? "bad" : lp >= 80 ? "warn" : ""}" style="width:${Math.min(100, lp)}%"></i></div></div>
      ${a.current.length ? `<div class="mcur">${a.current.slice(0, 4).map((c) => `<a href="#/inbox?c=${c.id}" title="${esc(c.last_text || "")}">${chBadge(c.channel)}<span class="ell">${esc(c.name)}</span>${c.waiting_since ? ` <em>chờ ${since(c.waiting_since)}</em>` : ""}</a>`).join("")}${a.current.length > 4 ? `<small class="muted">+${a.current.length - 4} hội thoại khác</small>` : ""}</div>` : `<div class="muted ag-empty">Chưa có hội thoại nào</div>`}
      <div class="ag-stats"><div><b>${a.handled_today}</b><span>đã đóng</span></div><div><b>${a.msgs_out_today}</b><span>tin gửi</span></div><div><b>${a.avg_first_response_sec != null ? dur(a.avg_first_response_sec) : "—"}</b><span>phản hồi đầu</span></div><div><b><span style="color:var(--ok)">${dur(a.online_sec_today)}</span></b><span>sẵn sàng</span></div><div><b><span style="color:var(--bad)">${dur(a.busy_sec_today)}</span></b><span>bận</span></div></div>
      <a class="ag-cmt" href="#/calls" title="Cuộc gọi hôm nay của nhân viên">${icon("phone", "sm")}<span><b>${a.calls_today}</b> cuộc gọi${a.calls_out_today ? ` (${a.calls_out_today} gọi ra)` : ""}</span><span><b>${a.calls_answered_today}</b> kết nối</span>${a.talk_sec_today ? `<span>đàm thoại ${dur(a.talk_sec_today)}</span>` : ""}</a>
      <a class="ag-cmt ${a.comments_overdue ? "bad" : a.comments_pending ? "warn" : ""}" href="#/reports?tab=comments&agent=${a.id}" title="Bình luận Fanpage Facebook — xem báo cáo">${icon("post", "sm")}<span><b>${a.comments_handled_today}</b> bình luận đã xử lý</span><span>${a.comments_pending ? `<b>${a.comments_pending}</b> đang chờ${a.comments_overdue ? ` · ${a.comments_overdue} quá hạn` : ""}` : "không tồn"}</span>${a.comments_frt_sec != null ? `<span>phản hồi ${dur(a.comments_frt_sec)}</span>` : ""}</a>
      ${reasons ? `<div class="muted ag-reasons">Bận hôm nay: ${reasons}</div>` : ""}
      <div class="ag-foot">${actions(a)}</div></div>`;
  };
  const offRow = (a) => `<tr>
      <td><div class="row" style="gap:10px">${avatar(a.name, null, "sm")}<div><b>${esc(a.name)}</b><div class="muted" style="font-size:12px">${esc(a.email)}</div></div></div></td>
      <td>${esc(a.team_name || "—")}<div class="muted" style="font-size:12px">${esc(LABELS.role[a.role] || a.role)}</div></td>
      <td>${a.since ? since(a.since) : "—"}</td>
      <td>${a.last_seen ? `${ago(a.last_seen)}<div class="muted" style="font-size:12px">${fmtTime(a.last_seen)}</div>` : '<span class="muted">Chưa đăng nhập</span>'}</td>
      <td>${a.online_sec_today + a.busy_sec_today > 0 ? `<small><span style="color:var(--ok)">${dur(a.online_sec_today)}</span> / <span style="color:var(--bad)">${dur(a.busy_sec_today)}</span></small>` : '<span class="muted">—</span>'}</td>
      <td>${a.handled_today || a.comments_handled_today || a.calls_today ? `${a.handled_today} đã đóng · ${a.msgs_out_today} tin${a.calls_today ? ` · ${a.calls_today} cuộc gọi` : ""}${a.comments_handled_today ? ` · ${a.comments_handled_today} bình luận` : ""}` : '<span class="muted">—</span>'}${a.comments_pending ? `<div style="font-size:12px;color:var(--warn)" title="Bình luận Fanpage vẫn giao cho nhân viên đang ngoại tuyến">${a.comments_pending} bình luận chờ</div>` : ""}</td>
      <td>${a.open ? `<b style="color:var(--warn)" title="Hội thoại vẫn giao cho nhân viên đang ngoại tuyến">${a.open} hội thoại</b>${a.current.length ? `<div class="mcur">${a.current.slice(0, 2).map((c) => `<a href="#/inbox?c=${c.id}">${chBadge(c.channel)}<span class="ell">${esc(c.name)}</span></a>`).join("")}</div>` : ""}` : '<span class="muted">0</span>'}</td>
      <td style="white-space:nowrap">${actions(a)}</td></tr>`;

  const render = () => {
    if (!d || !$("#mbody")) return;
    const pool = d.agents.filter((a) => (tab === "online" ? isOn(a) : !isOn(a)));
    // nhóm + đếm trực tiếp (trên toàn bộ nhân viên, để thấy nhóm nào đang thiếu người)
    const teams = {};
    d.agents.forEach((a) => { const k = tkey(a); (teams[k] ||= { on: 0, busy: 0, off: 0, wait: 0 }); const p = pres(a); p === "online" ? teams[k].on++ : p === "busy" ? teams[k].busy++ : teams[k].off++; teams[k].wait += a.waiting; });
    st.teams = st.teams.filter((k) => teams[k]);
    const sel = new Set(st.teams);
    const scoped = d.agents.filter((a) => !sel.size || sel.has(tkey(a)));
    const tkeys = Object.keys(teams).sort((x, y) => (x === NO_TEAM) - (y === NO_TEAM) || tname(x).localeCompare(tname(y)));
    // bộ lọc nhóm thông minh: tự tính theo trạng thái hiện tại
    const PRE = [
      ["short", "Thiếu người", "Nhóm không còn ai sẵn sàng", tkeys.filter((k) => teams[k].on === 0)],
      ["wait", "Có khách chờ", "Nhóm có khách đang chờ trả lời", tkeys.filter((k) => teams[k].wait > 0)],
      ["active", "Đang có người làm", "Nhóm có ít nhất 1 người sẵn sàng hoặc bận", tkeys.filter((k) => teams[k].on + teams[k].busy > 0)],
    ];
    const same = (ks) => ks.length > 0 && ks.length === sel.size && ks.every((k) => sel.has(k));
    const tc = (t) => `<span class="tc" title="Sẵn sàng / Bận / Ngoại tuyến"><i class="on">${t.on}</i><i class="busy">${t.busy}</i><i class="off">${t.off}</i></span>`;
    const all = { on: d.agents.filter((a) => pres(a) === "online").length, busy: d.agents.filter((a) => pres(a) === "busy").length, off: d.agents.filter((a) => pres(a) === "offline").length };
    // chip hiện nhanh: nhóm đang chọn + nhóm cần chú ý trước, tối đa 8
    const CHIP_MAX = 8;
    const prio = (k) => (sel.has(k) ? 0 : 1e6) - teams[k].wait * 1000 - (teams[k].on === 0 ? 500 : 0);
    const chipSet = new Set([...tkeys].sort((x, y) => prio(x) - prio(y)).slice(0, Math.max(CHIP_MAX, sel.size)));
    const hiddenN = tkeys.length - chipSet.size;
    const tq = st.tq.trim().toLowerCase();
    const selLabel = !sel.size ? "Tất cả nhóm" : sel.size === 1 ? tname(st.teams[0]) : `${tname(st.teams[0])} +${sel.size - 1}`;
    const cnt = (p) => scoped.filter((a) => pres(a) === p).length;
    const list = pool.filter(match).sort(sorters[st.sort]);
    const qCount = (k) => { const o = st.quick; st.quick = k; const n = pool.filter(match).length; st.quick = o; return n; };
    $("#mt-online") && ($("#mt-online").textContent = d.agents.filter(isOn).length);
    $("#mt-offline") && ($("#mt-offline").textContent = d.agents.filter((a) => !isOn(a)).length);
    const nb = $("#navBusy"); if (nb) { const b = d.agents.filter((a) => pres(a) === "busy").length; nb.textContent = b; nb.classList.toggle("hidden", !b); }
    const freeSlots = scoped.filter((a) => pres(a) === "online" && a.accept_chats).reduce((s, a) => s + Math.max(0, a.max_chats - a.open), 0);
    const kpi = (k, l, n, c, sub, go) => `<button class="card kpi mon-kpi" data-go="${go}"><div class="ic ${c}">${k === "q" ? icon("inbox") : k === "c" ? icon("post") : k === "slot" ? icon("users") : `<span class="pdot ${k}" style="width:12px;height:12px"></span>`}</div><div><div class="l">${l}</div><div class="v">${n}</div>${sub ? `<div class="s">${sub}</div>` : ""}</div></button>`;
    body.innerHTML = `<div class="grid kpis mon-kpis" style="margin-bottom:14px">
        ${kpi("online", "Sẵn sàng", cnt("online"), "c-green", "", "online:ready")}
        ${kpi("busy", "Đang bận", cnt("busy"), "c-red", "", "online:busy")}
        ${kpi("offline", "Ngoại tuyến", cnt("offline"), "c-sky", "", "offline:")}
        ${kpi("slot", "Chỗ trống nhận khách", freeSlots, "c-violet", "tổng suất còn lại của người sẵn sàng", "online:free")}
        ${kpi("q", "Khách chờ tiếp nhận", d.queue, "c-amber", d.oldest_wait_sec != null ? `Lâu nhất ${dur(d.oldest_wait_sec)}` : "", "")}
        ${kpi("c", "Bình luận Fanpage chờ", d.comments.pending, d.comments.overdue ? "c-red" : "c-sky", d.comments.pending ? `${d.comments.unassigned ? d.comments.unassigned + " chưa giao · " : ""}${d.comments.overdue ? d.comments.overdue + " quá hạn" : "lâu nhất " + dur(d.comments.oldest_wait_sec)}` : "không còn tồn", "comments")}
      </div>
      <div class="card mon-filter"><div class="mon-teamsbar">
          <div class="tdrop ${st.tOpen ? "open" : ""}">
            <button class="tdrop-btn ${sel.size ? "has" : ""}" id="tdBtn" title="Chọn một hoặc nhiều nhóm">${icon("users", "sm")}<span class="ell">${esc(selLabel)}</span>${sel.size ? `<em>${sel.size}</em>` : ""}<span class="car">▾</span></button>
            <div class="tdrop-pop">
              <div class="mon-search">${icon("search", "sm")}<input id="monTeamQ" placeholder="Tìm nhóm…" value="${esc(st.tq)}"></div>
              <div class="tdrop-list">
                <label class="trow all"><input type="checkbox" data-tall ${!sel.size ? "checked" : ""}><b class="ell">Tất cả nhóm</b>${tc(all)}</label>
                ${tkeys.filter((k) => !tq || tname(k).toLowerCase().includes(tq)).map((k) => `<label class="trow ${teams[k].on === 0 ? "short" : ""}"><input type="checkbox" data-tk="${esc(k)}" ${sel.has(k) ? "checked" : ""}><span class="ell">${esc(tname(k))}</span>${teams[k].wait ? `<span class="tw">${teams[k].wait} chờ</span>` : ""}${tc(teams[k])}<button class="tonly" data-tonly="${esc(k)}" title="Chỉ xem nhóm này">Chỉ nhóm này</button></label>`).join("") || '<div class="muted" style="padding:10px">Không tìm thấy nhóm</div>'}
              </div>
              <div class="tdrop-foot"><span class="muted">${sel.size ? `Đã chọn ${sel.size}/${tkeys.length} nhóm` : `${tkeys.length} nhóm`}</span><button class="btn sm" data-tclear ${sel.size ? "" : "disabled"}>Bỏ chọn</button><button class="btn sm primary" data-tdone>Xong</button></div>
            </div>
          </div>
          <div class="tpre">${PRE.map(([k, l, t, ks]) => `<button class="qchip ${same(ks) ? "on" : ""}" data-tpre="${k}" title="${t}" ${ks.length ? "" : "data-zero"}>${l}<span>${ks.length}</span></button>`).join("")}</div>
          <span class="tlegend"><i class="on"></i>Sẵn sàng<i class="busy"></i>Bận<i class="off"></i>Ngoại tuyến</span>
        </div>
        <div class="mon-teams">
          <button class="tchip ${!sel.size ? "on" : ""}" data-team=""><b>Tất cả nhóm</b>${tc(all)}</button>
          ${tkeys.filter((k) => chipSet.has(k)).map((k) => { const t = teams[k]; return `<button class="tchip ${sel.has(k) ? "on" : ""} ${t.on === 0 ? "short" : ""}" data-team="${esc(k)}" title="${t.on === 0 ? "Nhóm không có ai sẵn sàng · " : ""}Bấm để chọn/bỏ chọn — chọn được nhiều nhóm"><b>${esc(tname(k))}</b>${tc(t)}${t.wait ? `<span class="tw">${t.wait} chờ</span>` : ""}</button>`; }).join("")}
          ${hiddenN > 0 ? `<button class="tchip more" data-tmore>+${hiddenN} nhóm khác</button>` : ""}
        </div>
        <div class="mon-tools">
          <div class="mon-quick">${MON_QUICK[tab].map(([k, l]) => { const n = qCount(k); return `<button class="qchip ${st.quick === k ? "on" : ""}" data-q="${k}" ${n === 0 && k ? "data-zero" : ""}>${l}<span>${n}</span></button>`; }).join("")}</div>
          <div class="mon-right"><div class="mon-search">${icon("search", "sm")}<input id="monQ" placeholder="Tìm tên, email, nhóm…" value="${esc(st.q)}"></div>
            <select id="monSort" title="Sắp xếp">${opts(SORTS, st.sort)}</select></div>
        </div></div>
      ${list.length ? (tab === "online"
        ? `<div class="ag-grid">${list.map(card).join("")}</div>`
        : `<div class="card table-card"><div class="table-wrap"><table class="tbl"><thead><tr><th>Nhân viên</th><th>Nhóm</th><th>Ngoại tuyến</th><th>Hoạt động cuối</th><th>Sẵn sàng / Bận hôm nay</th><th>Kết quả hôm nay</th><th>Còn giữ</th><th></th></tr></thead><tbody>${list.map(offRow).join("")}</tbody></table></div></div>`)
        : `<div class="card"><div class="empty">${pool.length ? `Không có nhân viên phù hợp bộ lọc. <a href="javascript:void 0" id="monReset">Bỏ lọc</a>` : tab === "online" ? "Chưa có nhân viên nào đang làm việc" : "Tất cả nhân viên đang làm việc 🎉"}</div></div>`}
      <div class="muted mon-note">${list.length} / ${pool.length} nhân viên · tự cập nhật theo thời gian thực</div>`;
    const setTeams = (ks) => { st.teams = ks; monSave(st); render(); };
    const toggle = (k) => setTeams(sel.has(k) ? st.teams.filter((x) => x !== k) : [...st.teams, k]);
    $$("[data-team]", body).forEach((b) => (b.onclick = () => (b.dataset.team ? toggle(b.dataset.team) : setTeams([]))));
    const openDrop = (o) => { st.tOpen = o; $(".tdrop", body)?.classList.toggle("open", o); if (o) $("#monTeamQ")?.focus(); };
    $("#tdBtn").onclick = (e) => { e.stopPropagation(); openDrop(!st.tOpen); };
    $("[data-tmore]", body)?.addEventListener("click", (e) => { e.stopPropagation(); openDrop(true); });
    $(".tdrop-pop", body).onclick = (e) => e.stopPropagation();
    body.onclick = () => st.tOpen && openDrop(false);
    $$("[data-tk]", body).forEach((c) => (c.onchange = () => toggle(c.dataset.tk)));
    $("[data-tall]", body).onchange = () => setTeams([]);
    $$("[data-tonly]", body).forEach((b) => (b.onclick = (e) => { e.preventDefault(); st.tOpen = false; setTeams([b.dataset.tonly]); }));
    $("[data-tclear]", body).onclick = () => setTeams([]);
    $("[data-tdone]", body).onclick = () => openDrop(false);
    $$("[data-tpre]", body).forEach((b) => (b.onclick = () => { const ks = PRE.find((x) => x[0] === b.dataset.tpre)[3]; if (ks.length) setTeams(same(ks) ? [] : ks); }));
    const tqi = $("#monTeamQ");
    tqi.oninput = () => { st.tq = tqi.value; clearTimeout(render.tt); render.tt = setTimeout(() => { render(); const n = $("#monTeamQ"); n.focus(); n.setSelectionRange(n.value.length, n.value.length); }, 150); };
    tqi.onkeydown = (e) => { if (e.key === "Escape") openDrop(false); };
    $$("[data-q]", body).forEach((b) => (b.onclick = () => { st.quick = st.quick === b.dataset.q ? "" : b.dataset.q; monSave(st); render(); }));
    $$("[data-go]", body).forEach((b) => (b.onclick = () => {
      if (!b.dataset.go) { location.hash = "#/inbox"; return; }
      if (b.dataset.go === "comments") { location.hash = "#/posts?tab=queue"; return; }
      const [t, q] = b.dataset.go.split(":"); st.quick = q; monSave(st);
      if (t !== tab) location.hash = `#/monitor?tab=${t}`; else render();
    }));
    $("#monSort").onchange = (e) => { st.sort = e.target.value; monSave(st); render(); };
    const qi = $("#monQ");
    qi.oninput = () => { st.q = qi.value; clearTimeout(render.t); render.t = setTimeout(() => { render(); const n = $("#monQ"); n.focus(); n.setSelectionRange(n.value.length, n.value.length); }, 200); };
    $("#monReset")?.addEventListener("click", () => { Object.assign(st, { teams: [], quick: "", q: "" }); monSave(st); render(); });
    $$("[data-set]", body).forEach((b) => (b.onclick = () => setPresence(d.agents.find((x) => x.id == b.dataset.set))));
    $$("[data-tl]", body).forEach((b) => (b.onclick = () => timeline(d.agents.find((x) => x.id == b.dataset.tl))));
  };
  fbpBindSel("monPg", () => load());
  const load = async () => {
    const r = await api("GET", "/monitor/agents" + (fbpQ() ? "?" + fbpQ() : "")).catch(() => null);
    if (!r || !$("#mbody")) return;
    if (["monQ", "monTeamQ"].includes(document.activeElement?.id) && d) { d = r; now = parseDt(r.now).getTime(); return; } // đang gõ tìm: không vẽ lại giữa chừng
    d = r; now = parseDt(r.now).getTime();
    try { render(); } catch (e) { console.error(e); body.innerHTML = `<div class="card"><div class="empty">Lỗi hiển thị: ${esc(e.message)}</div></div>`; }
  };
  await load();
  S.onRt = (k) => { if (["presence", "queue", "open", "assign", "closed", "session", "msg"].some((x) => k.has(x))) rtThrottle(load); };
  S.timers.push(setInterval(load, 10000));
}

async function monitorSessions(body, params) {
  const st = (monitorSessions.st ||= { agent_id: "", channel: "", status: "", date_from: "", date_to: "", q: "", page: 1 });
  const users = S.users || (await api("GET", "/users").catch(() => []));
  body.innerHTML = `<div class="card" style="margin-bottom:12px"><form class="card-b filters" id="sf" style="display:flex;gap:10px;flex-wrap:wrap;align-items:end">
      <label>Nhân viên<select name="agent_id"><option value="">Tất cả</option>${users.map((u) => `<option value="${u.id}" ${st.agent_id == u.id ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select></label>
      <label>Kênh<select name="channel"><option value="">Tất cả</option>${Object.entries(CHN).map(([k, c]) => `<option value="${k}" ${st.channel === k ? "selected" : ""}>${c.label}</option>`).join("")}</select></label>
      <label>Trạng thái<select name="status">${opts({ "": "Tất cả", open: "Đang mở", closed: "Đã đóng" }, st.status)}</select></label>
      <label>Từ ngày<input type="date" name="date_from" value="${st.date_from}"></label><label>Đến ngày<input type="date" name="date_to" value="${st.date_to}"></label>
      <label style="flex:1;min-width:180px">Tìm<input name="q" value="${esc(st.q)}" placeholder="Mã phiên (C12-S3), tên khách, SĐT..."></label>
      <button class="btn primary">${icon("search", "sm")}Lọc</button></form></div>
    <div class="card table-card"><div class="table-wrap" id="sres"></div></div>
    <p class="muted" style="font-size:12.5px">Tra soát chi tiết trên máy chủ (SSH): <code>saleflow-logs -s &lt;mã phiên&gt; --summary</code> · log nằm ở <code>/var/log/saleflow-crm/conversations.log</code></p>`;
  const load = async () => {
    const d = await api("GET", "/monitor/sessions?" + new URLSearchParams(Object.entries(st).filter(([, v]) => v !== "" && v != null))).catch(fail);
    if (!d) return;
    const pages = Math.max(1, Math.ceil(d.total / d.size));
    $("#sres").innerHTML = d.items.length ? `<table class="tbl"><thead><tr><th>Mã phiên</th><th>Khách</th><th>Nhân viên</th><th>Mở lúc</th><th>Chờ nhận</th><th>Phản hồi đầu</th><th>Đóng lúc</th><th>Thời lượng</th><th>Tin vào / ra</th></tr></thead><tbody>
      ${d.items.map((x) => `<tr class="click" data-c="${x.conversation_id}"><td><b class="sess-code">${x.code}</b></td><td>${chBadge(x.channel)} ${esc(x.customer)}</td><td>${esc(x.agent_name || "—")}${x.transfers ? ` <small class="muted">(${x.transfers} lần chuyển)</small>` : ""}</td>
        <td>${fmtTime(x.opened_at)}</td><td>${x.claimed_at ? dur((parseDt(x.claimed_at) - parseDt(x.opened_at)) / 1000) : "—"}</td><td>${x.first_response_sec != null ? dur(x.first_response_sec) : "—"}</td>
        <td>${x.closed_at ? fmtTime(x.closed_at) + `<br><small class="muted">${esc(x.closed_by_name || (x.close_reason === "auto_idle" ? "tự động" : ""))}</small>` : '<span class="mstat online">Đang mở</span>'}</td>
        <td>${dur(x.duration_sec)}</td><td>${x.msgs_in} / ${x.msgs_out}</td></tr>`).join("")}</tbody></table>
      <div class="pager"><span class="muted">${d.total} phiên</span><button class="btn sm" id="pp" ${st.page <= 1 ? "disabled" : ""}>${icon("left", "sm")}</button><span>${st.page}/${pages}</span><button class="btn sm" id="pn" ${st.page >= pages ? "disabled" : ""}>${icon("right", "sm")}</button></div>`
      : `<div class="empty">Không có phiên phù hợp</div>`;
    $$("tr[data-c]", $("#sres")).forEach((tr) => (tr.onclick = () => (location.hash = "#/inbox?c=" + tr.dataset.c)));
    $("#pp")?.addEventListener("click", () => { st.page--; load(); });
    $("#pn")?.addEventListener("click", () => { st.page++; load(); });
  };
  $("#sf").onsubmit = (e) => { e.preventDefault(); Object.assign(st, Object.fromEntries(new FormData(e.target)), { page: 1 }); load(); };
  load();
}

/* ================================================================ Báo cáo CSKH: danh sách case + KPI chất lượng */
const RESULT_CLS = { resolved: "won", follow_up: "contacted", escalated: "qualified", unresolved: "lost", auto: "plain" };
const dsec = (v) => (v == null ? "—" : dur(v));
const pct = (v) => (v == null ? "—" : String(v).replace(".", ",") + "%");
function ymd(d) { return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`; }
function rangeOf(st) {
  const t = new Date(), day = (n) => { const d = new Date(t); d.setDate(d.getDate() + n); return ymd(d); };
  switch (st.preset) {
    case "today": return [ymd(t), ymd(t)];
    case "yesterday": return [day(-1), day(-1)];
    case "7d": return [day(-6), ymd(t)];
    case "30d": return [day(-29), ymd(t)];
    case "month": return [ymd(new Date(t.getFullYear(), t.getMonth(), 1)), ymd(t)];
    case "lastmonth": return [ymd(new Date(t.getFullYear(), t.getMonth() - 1, 1)), ymd(new Date(t.getFullYear(), t.getMonth(), 0))];
    case "all": return ["", ""];
  }
  if (st.mode === "day") return [st.day, st.day];
  if (st.mode === "monthpick" && st.monthv) { const [y, m] = st.monthv.split("-").map(Number); return [ymd(new Date(y, m - 1, 1)), ymd(new Date(y, m, 0))]; }
  return [st.dt_from, st.dt_to];
}
async function viewReports(params) {
  if (params.get("tab") === "comments") return viewReportComments(params);
  await fbpSettings();
  const today = ymd(new Date());
  const st = (viewReports.st ||= { preset: "today", mode: "day", day: today, dt_from: today + "T08:00", dt_to: today + "T17:30", monthv: today.slice(0, 7),
    hour_from: "", hour_to: "", channel: "", agent_id: "", result: "", category: "", csat: "", status: "", q: "", page: 1 });
  if (params.get("agent_id")) st.agent_id = params.get("agent_id");
  const v = $("#view");
  const PRESETS = { today: "Hôm nay", yesterday: "Hôm qua", "7d": "7 ngày", "30d": "30 ngày", month: "Tháng này", lastmonth: "Tháng trước", all: "Tất cả", custom: "Tùy chọn" };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Báo cáo CSKH</h1><p>Mọi case hỗ trợ trên hệ thống · đánh giá KPI và chất lượng nhân viên</p></div>
      <div class="actions"><button class="btn" id="rpCsv">${icon("download", "sm")}Xuất Excel (CSV)</button></div></div>
    ${rpTabs("cases")}
    <form class="card rp-filter" id="rpf"><div class="card-b">
      <div class="rp-row"><span class="lbl">Thời gian</span><div class="seg" id="rpPreset">${Object.entries(PRESETS).map(([k, l]) => `<button type="button" data-p="${k}" class="${st.preset === k ? "on" : ""}">${l}</button>`).join("")}</div></div>
      <div class="rp-row ${st.preset === "custom" ? "" : "hidden"}" id="rpCustom"><span class="lbl">Lọc theo</span>
        <select name="mode">${opts({ day: "Một ngày", range: "Khoảng ngày giờ cụ thể", monthpick: "Một tháng" }, st.mode)}</select>
        <span data-m="day"><input type="date" name="day" value="${st.day}"></span>
        <span data-m="range">Từ <input type="datetime-local" name="dt_from" value="${st.dt_from}"> đến <input type="datetime-local" name="dt_to" value="${st.dt_to}"></span>
        <span data-m="monthpick"><input type="month" name="monthv" value="${st.monthv}"></span></div>
      <div class="rp-grid">
        <label>Khung giờ trong ngày<div class="hr2"><input type="time" name="hour_from" value="${st.hour_from}"><span>–</span><input type="time" name="hour_to" value="${st.hour_to}"></div></label>
        ${fbpMulti() ? `<label>Page Facebook <span class="muted">(Messenger)</span>${fbpSelHtml("rpPg")}</label>` : ""}
        <label>Kênh<select name="channel"><option value="">Tất cả kênh</option>${Object.entries(CHN).map(([k, c]) => `<option value="${k}" ${st.channel === k ? "selected" : ""}>${c.label}</option>`).join("")}</select></label>
        <label>Nhân viên<select name="agent_id" id="rpAgent"><option value="">Tất cả nhân viên</option></select></label>
        <label>Kết quả<select name="result" id="rpResult"><option value="">Tất cả</option></select></label>
        <label>Phân loại<select name="category" id="rpCat"><option value="">Tất cả</option></select></label>
        <label>Đánh giá hài lòng<select name="csat">${opts({ "": "Tất cả", answered: "Đã đánh giá", unanswered: "Đã gửi, chưa đánh giá", 5: "5 sao", 4: "4 sao", 3: "3 sao", 2: "2 sao", 1: "1 sao", low: "Không hài lòng (1–2 sao)" }, st.csat)}</select></label>
        <label>Trạng thái case<select name="status">${opts({ "": "Tất cả", closed: "Đã đóng", open: "Đang mở" }, st.status)}</select></label>
        <label>Tìm<input name="q" value="${esc(st.q)}" placeholder="Mã phiếu, mã phiên, khách, ghi chú..."></label>
      </div>
      <div class="rp-row" style="justify-content:flex-end;margin:0"><small class="muted" id="rpRange" style="margin-right:auto"></small><button type="button" class="btn" id="rpReset">Đặt lại</button><button class="btn primary">${icon("search", "sm")}Lọc</button></div>
    </div></form>
    <div id="rpOut"><div class="empty"><span class="spin"></span></div></div>`;
  const f = $("#rpf");
  const showMode = () => $$("#rpCustom [data-m]").forEach((x) => x.classList.toggle("hidden", x.dataset.m !== f.mode.value));
  showMode(); f.mode.onchange = showMode;
  $$("#rpPreset button").forEach((b) => (b.onclick = () => { st.preset = b.dataset.p; $$("#rpPreset button").forEach((x) => x.classList.toggle("on", x === b)); $("#rpCustom").classList.toggle("hidden", st.preset !== "custom"); if (st.preset !== "custom") { st.page = 1; load(); } }));
  const read = () => { for (const k of ["mode", "day", "dt_from", "dt_to", "monthv", "hour_from", "hour_to", "channel", "agent_id", "result", "category", "csat", "status", "q"]) st[k] = f[k].value; };
  const query = () => { const [a, b] = rangeOf(st); const q = { date_from: a || "", date_to: b || "" }; for (const k of ["hour_from", "hour_to", "channel", "agent_id", "result", "category", "csat", "status", "q"]) if (st[k]) q[k] = st[k]; if (fbpSel()) q.fbpage = fbpSel(); return q; };
  f.onsubmit = (e) => { e.preventDefault(); read(); st.page = 1; load(); };
  fbpBindSel("rpPg", () => { read(); st.page = 1; load(); });
  $("#rpReset").onclick = () => { viewReports.st = null; viewReports(new URLSearchParams()); };
  $("#rpCsv").onclick = (e) => busy(e.currentTarget, async () => {
    read();
    const r = await fetch("/api/reports/cases.csv?" + new URLSearchParams(Object.entries(query()).filter(([, x]) => x)), { headers: { Authorization: "Bearer " + S.token } });
    if (!r.ok) throw new Error("Không xuất được báo cáo");
    const a = document.createElement("a"); a.href = URL.createObjectURL(await r.blob());
    a.download = (r.headers.get("content-disposition") || "").match(/filename="([^"]+)"/)?.[1] || "bao-cao-case.csv"; a.click();
  });
  let filtersFilled = false;
  async function load() {
    const q = query();
    const [a, b] = [q.date_from, q.date_to];
    const fmtR = (x, end) => !x ? "" : x.length > 10 ? x.replace("T", " ").split(" ").map((p, i) => (i ? p : p.split("-").reverse().join("/"))).join(" ") : x.split("-").reverse().join("/") + (end ? " 23:59" : " 00:00");
    $("#rpRange").textContent = (a || b ? `Đang xem: ${fmtR(a) || "…"} → ${fmtR(b, true) || "…"}` : "Đang xem: toàn bộ thời gian") + (st.hour_from || st.hour_to ? ` · khung giờ ${st.hour_from || "00:00"}–${st.hour_to || "24:00"} mỗi ngày` : "") + " (giờ Việt Nam)";
    const d = await api("GET", "/reports/cases?" + new URLSearchParams({ ...Object.fromEntries(Object.entries(q).filter(([, x]) => x)), page: st.page, size: 50 })).catch(fail);
    if (!d) return;
    if (!filtersFilled) {
      filtersFilled = true;
      $("#rpAgent").innerHTML = (d.filters.all_agents ? `<option value="">Tất cả nhân viên</option><option value="none" ${st.agent_id === "none" ? "selected" : ""}>Chưa có người nhận</option>` : "") + d.filters.agents.map((u) => `<option value="${u.id}" ${String(u.id) === String(st.agent_id) ? "selected" : ""}>${esc(u.name)}</option>`).join("");
      $("#rpResult").innerHTML = `<option value="">Tất cả</option>` + opts(d.filters.results, st.result);
      $("#rpCat").innerHTML = `<option value="">Tất cả</option>` + d.filters.categories.map((x) => `<option ${x === st.category ? "selected" : ""}>${esc(x)}</option>`).join("");
    }
    render(d);
  }
  function render(d) {
    const k = d.kpi;
    const kpi = (ic, cls, label, val, sub) => `<div class="card kpi"><div class="ic ${cls}">${icon(ic)}</div><div><div class="l">${label}</div><div class="v">${val}</div>${sub ? `<div class="s">${sub}</div>` : ""}</div></div>`;
    const maxH = Math.max(1, ...d.by_hour);
    const dist = k.csat_dist, maxD = Math.max(1, ...Object.values(dist));
    const agentRow = (x) => `<tr class="click" data-ag="${x.agent_id ?? "none"}"><td><div class="cell-main">${avatar(x.agent_name, null, "sm")}<b>${esc(x.agent_name)}</b></div></td><td>${x.cases}</td><td>${x.closed}</td><td>${pct(x.resolution_rate)}</td><td>${dsec(x.avg_wait_sec)}</td><td>${dsec(x.avg_first_response_sec)}</td><td>${pct(x.sla_met_rate)}</td><td>${dsec(x.avg_handle_sec)}</td><td>${x.msgs_out}</td><td>${pct(x.transfer_rate)}</td><td>${x.no_response ? `<span class="bad-txt">${x.no_response}</span>` : 0}</td><td>${x.csat_avg != null ? `<b>${String(x.csat_avg).replace(".", ",")}</b> ★` : "—"}</td><td>${pct(x.csat_rate)}</td><td>${x.surveys_answered}/${x.surveys_sent}</td></tr>`;
    $("#rpOut").innerHTML = `${d.truncated ? '<div class="claim-bar">Kết quả quá nhiều, chỉ tính 50.000 case mới nhất — hãy thu hẹp khoảng thời gian.</div>' : ""}
      <div class="grid kpis rp-kpis">
        ${kpi("inbox", "c-indigo", "Tổng case", d.total, `${k.closed} đã đóng · ${k.open} đang mở`)}
        ${kpi("check", "c-green", "Tỷ lệ giải quyết", pct(k.resolution_rate), `${k.resolved} giải quyết · ${k.follow_up} cần theo dõi/chuyển`)}
        ${kpi("clock", "c-amber", "Chờ tiếp nhận TB", dsec(k.avg_wait_sec), "từ lúc khách nhắn tới lúc có người nhận")}
        ${kpi("send", "c-sky", "Phản hồi đầu TB", dsec(k.avg_first_response_sec), `P90: ${dsec(k.p90_first_response_sec)} · đạt SLA ${k.sla_sec ? dur(k.sla_sec) : ""}: ${pct(k.sla_met_rate)}`)}
        ${kpi("route", "c-indigo", "Thời gian xử lý TB", dsec(k.avg_handle_sec), `chuyển người: ${pct(k.transfer_rate)} · không phản hồi: ${k.no_response}`)}
        ${kpi("star", "c-amber", "Hài lòng (CSAT)", k.csat_avg != null ? String(k.csat_avg).replace(".", ",") + " / 5" : "—", `${pct(k.csat_rate)} khách 4–5 sao`)}
        ${kpi("mail", "c-sky", "Khảo sát đã trả lời", `${k.surveys_answered}/${k.surveys_sent}`, `tỷ lệ phản hồi ${pct(k.survey_response_rate)}`)}
        ${kpi("inbox", "c-green", "Tin nhắn", `${k.msgs_in} / ${k.msgs_out}`, "tin khách / tin nhân viên")}
      </div>
      <div class="card table-card"><div class="card-h"><h2>Hiệu suất theo nhân viên</h2><small class="muted">Bấm một dòng để lọc case của nhân viên đó</small></div><div class="table-wrap"><table class="tbl rp-tbl"><thead><tr><th>Nhân viên</th><th>Case</th><th>Đã đóng</th><th>Giải quyết</th><th>Chờ nhận TB</th><th>Phản hồi đầu TB</th><th>Đạt SLA</th><th>Xử lý TB</th><th>Tin gửi</th><th>Chuyển</th><th>Không phản hồi</th><th>CSAT TB</th><th>Hài lòng</th><th>Khảo sát</th></tr></thead>
        <tbody>${d.by_agent.map(agentRow).join("") || '<tr><td colspan="14" class="empty">Không có dữ liệu</td></tr>'}</tbody></table></div></div>
      <div class="rp-3">
        <div class="card"><div class="card-h"><h2>Theo kênh</h2></div><div class="card-b tbl-wrap" style="padding-top:0"><table class="tbl rp-tbl"><thead><tr><th>Kênh</th><th>Case</th><th>Phản hồi đầu</th><th>Giải quyết</th><th>CSAT</th></tr></thead><tbody>
          ${d.by_channel.map((x) => `<tr><td>${chBadge(x.channel)} ${esc(x.label)}</td><td>${x.cases}</td><td>${dsec(x.avg_first_response_sec)}</td><td>${pct(x.resolution_rate)}</td><td>${x.csat_avg != null ? String(x.csat_avg).replace(".", ",") + " ★" : "—"}</td></tr>`).join("") || '<tr><td colspan="5" class="muted">Không có dữ liệu</td></tr>'}</tbody></table></div></div>
        <div class="card"><div class="card-h"><h2>Case theo giờ trong ngày</h2></div><div class="card-b"><div class="hbars">${d.by_hour.map((n, h) => `<div title="${h}:00–${h}:59 · ${n} case"><i style="height:${Math.round((n / maxH) * 100)}%"></i><small>${h % 3 === 0 ? h : ""}</small></div>`).join("")}</div></div></div>
        <div class="card"><div class="card-h"><h2>Phân bố điểm hài lòng</h2></div><div class="card-b csat-dist">${[5, 4, 3, 2, 1].map((i) => `<div><span>${i} ★</span><i><b class="s${i}" style="width:${Math.round((dist[i] / maxD) * 100)}%"></b></i><em>${dist[i]}</em></div>`).join("")}</div></div>
      </div>
      <div class="card table-card"><div class="card-h"><h2>Danh sách case (${d.total})</h2><small class="muted">Bấm một dòng để xem chi tiết phiếu</small></div><div class="table-wrap"><table class="tbl rp-tbl"><thead><tr><th>Mã phiếu</th><th>Phiên</th><th>Khách</th><th>Nhân viên</th><th>Mở lúc</th><th>Chờ nhận</th><th>Phản hồi đầu</th><th>Xử lý</th><th>Tin vào/ra</th><th>Phân loại · Kết quả</th><th>Đánh giá</th></tr></thead><tbody>
        ${d.items.map((r, i) => `<tr class="click" data-i="${i}"><td>${r.ticket ? `<b>${r.ticket.code}</b>` : `<span class="muted">${r.closed_at ? "—" : "Đang mở"}</span>`}</td><td><span class="sess-code">${r.code}</span></td>
          <td><div class="cell-main">${chBadge(r.channel)}<div style="min-width:0"><b>${esc(r.customer)}</b><small>${esc(r.contact || r.channel_label)}</small></div></div></td><td>${esc(r.agent_name || "—")}</td><td>${fmtTime(r.opened_at)}</td>
          <td>${dsec(r.wait_sec)}</td><td>${r.first_response_sec == null && r.closed_at && r.msgs_in ? '<span class="bad-txt">Không phản hồi</span>' : dsec(r.first_response_sec)}</td><td>${dsec(r.handle_sec)}</td><td>${r.msgs_in} / ${r.msgs_out}</td>
          <td>${r.ticket ? `${pill(RESULT_CLS[r.ticket.result] || "plain", r.ticket.result_label)}${r.ticket.category ? `<small class="muted" style="display:block">${esc(r.ticket.category)}</small>` : ""}` : "—"}</td>
          <td>${r.csat ? stars(r.csat) : r.survey_sent ? `<small class="muted">${r.survey_status === "failed" ? "Gửi lỗi" : "Chưa đánh giá"}</small>` : "—"}</td></tr>`).join("") || '<tr><td colspan="11" class="empty">Không có case nào phù hợp bộ lọc</td></tr>'}</tbody></table></div>
        ${d.total > d.size ? `<div class="pager"><button class="btn sm" id="pgPrev" ${d.page <= 1 ? "disabled" : ""}>${icon("left", "sm")}</button><span>Trang ${d.page} / ${Math.ceil(d.total / d.size)}</span><button class="btn sm" id="pgNext" ${d.page * d.size >= d.total ? "disabled" : ""}>${icon("right", "sm")}</button></div>` : ""}</div>`;
    $("#pgPrev")?.addEventListener("click", () => { st.page--; load(); });
    $("#pgNext")?.addEventListener("click", () => { st.page++; load(); });
    $$("[data-ag]", $("#rpOut")).forEach((tr) => (tr.onclick = () => { st.agent_id = tr.dataset.ag === "null" ? "none" : tr.dataset.ag; f.agent_id.value = st.agent_id; st.page = 1; load(); }));
    $$("[data-i]", $("#rpOut")).forEach((tr) => (tr.onclick = () => caseDetail(d.items[+tr.dataset.i])));
  }
  function caseDetail(r) {
    const t = r.ticket;
    const row = (l, v) => `<span>${l}</span><b>${v}</b>`;
    openModal(`<div class="m-head"><h2>${t ? "Phiếu " + t.code : "Case " + r.code}</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div><div class="m-body">
      <div class="kv-mini case-kv">${row("Phiên", r.code)}${row("Khách", esc(r.customer) + (r.contact ? " · " + esc(r.contact) : ""))}${row("Kênh", esc(r.channel_label))}${row("Nhân viên", esc(r.agent_name || "—"))}
        ${row("Khách nhắn lúc", fmtTime(r.opened_at))}${row("Nhận xử lý lúc", r.claimed_at ? fmtTime(r.claimed_at) + " (chờ " + dsec(r.wait_sec) + ")" : "—")}${row("Phản hồi đầu", r.first_response_at ? fmtTime(r.first_response_at) + " (sau " + dsec(r.first_response_sec) + ")" : "—")}
        ${row("Đóng lúc", r.closed_at ? fmtTime(r.closed_at) + " · " + esc(r.closed_by_name || (r.close_reason === "auto_idle" ? "hệ thống tự đóng" : "")) : "Đang mở")}${row("Thời gian xử lý", dsec(r.handle_sec))}
        ${row("Tin nhắn", `${r.msgs_in} của khách / ${r.msgs_out} của nhân viên`)}${row("Số lần chuyển", r.transfers)}
        ${row("Phân loại", esc(t?.category || "—"))}${row("Kết quả", t ? esc(t.result_label) : "—")}${row("Đánh giá", r.csat ? stars(r.csat) + (r.csat_comment ? ` “${esc(r.csat_comment)}”` : "") : r.survey_sent ? "Chưa đánh giá" : "Không gửi khảo sát")}</div>
      ${t ? `<h3 class="sec">Ghi chú phiếu${t.created_by_name ? ` · ${esc(t.created_by_name)}, ${fmtTime(t.created_at)}` : ""}</h3><p class="tk-note">${esc(t.note || "(trống)")}</p>` : ""}
      <p class="muted" style="font-size:12px">Tra log trên máy chủ: <code>saleflow-logs -s ${r.code} --summary</code></p></div>
      <div class="m-foot"><a class="btn" href="#/inbox?c=${r.conversation_id}">${icon("inbox", "sm")}Mở hội thoại</a><button class="btn primary" data-close>Đóng</button></div>`, true);
    $$("#modalCard a[href^='#/inbox']").forEach((a) => (a.onclick = closeModal));
  }
  load();
}
