"use strict";
/* Kênh gọi điện — tổng đài Asterisk / FreePBX.
   - Softphone trên trình duyệt (JsSIP qua WebSocket WSS của tổng đài) — nghe / gọi bằng tai nghe
   - Popup cuộc gọi: khi máy lẻ của bạn đổ chuông (theo dõi qua AMI ở máy chủ) — hiện ngay hồ sơ khách
   - Click-to-call: bấm số điện thoại ở mọi nơi trong CRM
   - Trang «Cuộc gọi»: lịch sử + nghe ghi âm, báo cáo, cấu hình tổng đài & máy lẻ (quản trị viên)
   Nạp sau omni.js, trước app.js; dùng các hàm chung ($, api, icon, avatar, toast...) lúc chạy. */

const CALL = { me: null, ua: null, sess: null, reg: "off", live: [], seen: new Set(), dismissed: new Set(), tick: null, ring: null, lookup: null, muted: false, held: false };
const CALL_RES = { answered: "Đã nghe", missed: "Gọi nhỡ", noanswer: "Không nghe máy", busy: "Máy bận", failed: "Không liên lạc được" };
const CALL_PILL = { answered: "won", missed: "lost", noanswer: "qualified", busy: "qualified", failed: "lost" };
const mmss = (s) => { s = Math.max(0, Math.round(s || 0)); const h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), x = s % 60; return (h ? h + ":" + String(m).padStart(2, "0") : String(m).padStart(2, "0")) + ":" + String(x).padStart(2, "0"); };
const telLink = (p) => (p ? `<a href="tel:${esc(p)}" class="tel" data-tel="${esc(p)}" title="Bấm để gọi">${esc(p)}</a>` : "");
const phoneish = (s) => /^\+?[\d\s.\-()]{6,20}$/.test(String(s || "").trim());

/* ------------------------------------------------------------ khởi động (gọi từ boot() của app.js) */
async function callsInit() {
  callsStop();
  try { CALL.me = await api("GET", "/calls/me"); } catch { CALL.me = null; quickDialRender(); return; }
  dockRender();
  quickDialRender();
  if (CALL.me.webrtc) sipStart();
  callsLive();
}
function callsStop() {
  try { CALL.sess?.terminate(); } catch {}
  try { CALL.ua?.stop(); } catch {}
  CALL.ua = CALL.sess = null; CALL.reg = "off"; CALL.live = []; ringStop();
  clearInterval(CALL.tick); CALL.tick = null;
  $("#phoneDock")?.remove(); $("#callPops")?.remove(); $("#qdial")?.remove(); CALL.pending = null;
}
/* sự kiện realtime "call" (app.js rtConnect) */
function callsOnRt(keys) { if (keys.has("call") && CALL.me) callsLive(); }

/* ------------------------------------------------------------ chuông */
function ringStart() {
  if (CALL.ring) return;
  const play = () => { try { beep(); } catch {} };
  play(); CALL.ring = setInterval(play, 1600);
}
function ringStop() { clearInterval(CALL.ring); CALL.ring = null; }

/* ------------------------------------------------------------ hồ sơ khách theo số điện thoại (tra CSDL, lưu tạm 30 giây) */
const phoneTail = (p) => { const d = String(p || "").replace(/\D/g, ""); return d.length > 9 ? d.slice(-9) : d; };
CALL.prof = new Map();
function profile(phone, force) {
  const k = phoneTail(phone);
  if (k.length < 6) return null;
  const hit = CALL.prof.get(k);
  if (hit && !force && Date.now() - hit.at < 30000) return hit.data;
  if (!hit?.loading) {
    CALL.prof.set(k, { at: hit?.at || 0, data: hit?.data || null, loading: true });
    api("GET", "/calls/lookup?phone=" + encodeURIComponent(phone))
      .then((d) => { CALL.prof.set(k, { at: Date.now(), data: d }); popsRender(); })
      .catch(() => CALL.prof.set(k, { at: Date.now(), data: hit?.data || null }));
  }
  return hit?.data || null;
}

/* ------------------------------------------------------------ popup cuộc gọi (máy chủ theo dõi tổng đài qua AMI) */
async function callsLive() {
  let r;
  try { r = await api("GET", "/calls/live"); } catch { return; }
  CALL.live = r.items || [];
  const ringingNew = CALL.live.find((c) => c.direction === "in" && c.state === "ringing" && !CALL.seen.has(c.id));
  CALL.live.forEach((c) => CALL.seen.add(c.id));
  // cuộc gọi vừa bấm gọi đã xuất hiện trên tổng đài → bỏ thẻ "đang gọi" tạm
  if (CALL.pending && CALL.live.some((c) => phoneTail(c.phone) === phoneTail(CALL.pending.phone))) CALL.pending = null;
  if (ringingNew && CALL.me?.popup !== false) {
    if (!CALL.sess) ringStart(); // softphone tự đổ chuông riêng
    if (document.hidden && window.Notification && Notification.permission === "granted") {
      const n = new Notification("Cuộc gọi đến: " + (ringingNew.contact_name || ringingNew.phone || "Số ẩn"), { body: ringingNew.phone || "", tag: "call-" + ringingNew.id });
      n.onclick = () => { window.focus(); n.close(); };
    }
  }
  if (!CALL.live.some((c) => c.direction === "in" && c.state === "ringing") && !(CALL.sess && CALL.sess._incoming && !CALL.sess.isEstablished())) ringStop();
  popsRender();
}
function callTitle(c) {
  if (c.info) return "Thông tin khách";
  if (c.pending) return "Đang gọi...";
  if (c.direction === "in") return c.state === "ringing" ? "Cuộc gọi đến" : "Đang nghe máy";
  return c.state === "dialing" ? `Đang gọi máy lẻ ${esc(c.extension || "")} — nhấc máy để nối với khách` : c.state === "ringing" ? "Đang đổ chuông khách" : "Đang gọi";
}
const STATUS_LB = () => (typeof LABELS !== "undefined" && LABELS.status) || {};
function popCard(c) {
  const p = c.phone ? profile(c.phone) : null;
  const cid = p?.customer_id ?? c.customer_id, lid = p?.lead_id ?? c.lead_id, known = cid || lid;
  const name = p?.name || c.contact_name;
  const who = name || (c.phone ? "Số chưa có trong CRM" : "Số ẩn");
  const loading = c.phone && !p && phoneTail(c.phone).length >= 6;
  const meta = [c.phone, p?.company || c.company, p?.email].filter(Boolean).map(esc).join(" · ");
  const prev = p ? p.prev_calls : c.prev_calls; // chỉ đếm các cuộc đã kết thúc
  const hist = p?.last_call_at || c.last_call_at ? `Đã liên hệ ${prev} lần · gần nhất ${ago(p?.last_call_at || c.last_call_at)}${(p?.last_agent_name || c.last_agent_name) ? " (" + esc(p?.last_agent_name || c.last_agent_name) + ")" : ""}` : "Chưa từng gọi";
  const kind = cid ? "Khách hàng" : lid ? `Khách tiềm năng${p?.lead_status ? " · " + esc(STATUS_LB()[p.lead_status] || p.lead_status) : ""}` : "";
  const own = known && (p?.owner_name || c.owner_name) ? "Phụ trách: " + esc(p?.owner_name || c.owner_name) : "";
  const rows = [];
  if (p) {
    if (p.open_deals) rows.push(["Cơ hội", `${p.open_deals} đang mở · ${typeof money === "function" ? money(p.open_deals_value) : p.open_deals_value}${p.deals?.[0] ? " — " + esc(p.deals[0].title) : ""}`]);
    if (p.tasks?.length) rows.push(["Việc cần làm", p.tasks.map((t) => esc(t.title) + (t.due_date ? ` (${fmtDate(t.due_date)})` : "")).join("; ")]);
    if (p.note) rows.push([cid ? "Ghi chú" : "Nhu cầu", esc(p.note)]);
    if (p.tags) rows.push(["Thẻ", esc(p.tags)]);
    if (p.last_message?.text && p.last_message.channel !== "call") rows.push(["Tin gần nhất", `${esc((CHN[p.last_message.channel]?.label) || p.last_message.channel)} · ${ago(p.last_message.at)}: ${esc(p.last_message.text)}`]);
    const act = p.activities?.find((a) => a.kind !== "call");
    if (act) rows.push(["Hoạt động", `${esc(act.content)} · ${ago(act.created_at)}${act.user_name ? " (" + esc(act.user_name) + ")" : ""}`]);
    if (p.recent_calls?.length) rows.push(["Cuộc gọi trước", p.recent_calls.slice(0, 3).map((x) => `${x.direction === "in" ? "↙" : "↗"} ${fmtTime(x.started_at)} ${esc(x.result_label)}${x.result === "answered" ? " " + mmss(x.talk_sec) : ""}`).join("<br>")]);
  }
  const key = c.pending ? "p" : c.id;
  return `<div class="cpop ${c.state} ${c.direction}${c.pending ? " pending" : ""}" data-id="${key}">
    <div class="cp-h">${icon("phone", "sm")}<b>${callTitle(c)}</b>${c.info ? "" : `<span class="cp-t" data-since="${esc(c.answered_at || c.started_at)}"></span>`}<button type="button" class="icon-btn" data-x="${key}" title="Ẩn">${icon("x", "sm")}</button></div>
    <div class="cp-b">${avatar(name || c.phone || "?", null)}<div style="min-width:0;flex:1"><b>${p?.vip || c.vip ? '<span class="vip">★</span>' : ""}${esc(who)}</b>${kind ? ` <span class="cp-kind">${kind}</span>` : ""}<div class="muted" style="font-size:12px">${meta}</div>
      <small class="muted">${[own, loading ? "Đang tra cứu hồ sơ..." : hist].filter(Boolean).join(" · ")}${c.queue ? " · hàng đợi " + esc(c.queue) : ""}${c.did ? " · gọi vào " + esc(c.did) : ""}</small></div></div>
    ${c.info ? `<div class="cp-warn">${icon("info", "sm")}<span>${esc(c.info)}</span></div>` : ""}
    ${rows.length ? `<dl class="cp-info">${rows.map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join("")}</dl>` : ""}
    <div class="cp-f">${known ? `<button type="button" class="btn sm" data-open="${cid ? "customer" : "lead"}:${cid || lid}">${icon("user", "sm")}Mở hồ sơ</button>`
      : c.phone && !loading ? `<button type="button" class="btn sm" data-newlead="${esc(c.phone)}" data-cname="${esc(c.caller_name || "")}">${icon("plus", "sm")}Tạo khách tiềm năng</button>` : ""}
      ${(p?.conversation_id || c.conversation_id) ? `<a class="btn sm" href="#/inbox?c=${p?.conversation_id || c.conversation_id}">${icon("inbox", "sm")}Lịch sử tương tác</a>` : ""}
      ${CALL.sess && CALL.sess._incoming && !CALL.sess.isEstablished() && c.state === "ringing" ? `<button type="button" class="btn sm primary" data-answer>${icon("phone", "sm")}Nghe</button>` : ""}</div></div>`;
}
function popsRender() {
  let box = $("#callPops");
  if (!box) { box = document.createElement("div"); box.id = "callPops"; box.className = "call-pops"; document.body.appendChild(box); }
  if (CALL.pending && !CALL.pending.info && Date.now() - CALL.pending.t0 > 60000) CALL.pending = null;
  const items = CALL.live.filter((c) => !CALL.dismissed.has(c.id));
  if (CALL.pending) items.unshift({ pending: true, info: CALL.pending.info, phone: CALL.pending.phone, direction: "out", state: "dialing", started_at: new Date(CALL.pending.t0).toISOString().replace("Z", "") });
  const html = items.map(popCard).join("");
  if (box._html !== html) { // chỉ vẽ lại khi nội dung đổi (đồng hồ chạy riêng) — tránh nháy
    const known = new Set($$(".cpop", box).map((e) => e.dataset.id));
    box.innerHTML = html; box._html = html;
    $$(".cpop", box).forEach((e) => { if (known.has(e.dataset.id)) e.style.animation = "none"; });
  }
  $$("[data-x]", box).forEach((b) => (b.onclick = () => { if (b.dataset.x === "p") CALL.pending = null; else CALL.dismissed.add(+b.dataset.x); ringStop(); popsRender(); }));
  $$("[data-open]", box).forEach((b) => (b.onclick = () => { const [t, id] = b.dataset.open.split(":"); openDetail(t, +id); }));
  $$("[data-newlead]", box).forEach((b) => (b.onclick = () => {
    const phone = b.dataset.newlead;
    formModal("Thêm khách tiềm năng", ENT.lead.fields(), { name: b.dataset.cname || "", phone, source: "Gọi điện" }, async (d) => {
      const r = await api("POST", "/leads", d); toast("Đã tạo khách tiềm năng"); profile(phone, true); callsLive(); openDetail("lead", r.id);
    });
  }));
  $$("[data-answer]", box).forEach((b) => (b.onclick = () => sipAnswer()));
  tickRun();
}
function tickRun() {
  const need = CALL.live.length || CALL.pending || (CALL.sess && CALL.sess.isEstablished());
  if (need && !CALL.tick) CALL.tick = setInterval(tickPaint, 1000);
  if (!need && CALL.tick) { clearInterval(CALL.tick); CALL.tick = null; }
  tickPaint();
}
function tickPaint() {
  $$(".cp-t[data-since]").forEach((el) => (el.textContent = mmss((Date.now() - parseDt(el.dataset.since)) / 1000)));
  const t = $("#pdTimer"); if (t && CALL.sess?._start) t.textContent = mmss((Date.now() - CALL.sess._start) / 1000);
  if (CALL.pending && !CALL.pending.info && Date.now() - CALL.pending.t0 > 60000) popsRender();
}

/* ------------------------------------------------------------ click-to-call */
async function dial(phone, ctx = {}) {
  phone = String(phone || "").trim();
  if (!phone) return;
  // chưa gọi được qua tổng đài: vẫn tra và hiện hồ sơ khách, kèm lý do
  const showInfo = (msg) => { CALL.pending = { phone, t0: Date.now(), info: msg }; profile(phone, true); popsRender(); toast(msg, true); };
  if (!CALL.me?.enabled) return showInfo("Chưa bật kênh gọi điện — quản trị viên cấu hình trong Cuộc gọi → Cấu hình tổng đài.");
  if (!CALL.me.extension) return showInfo("Tài khoản của bạn chưa được gán máy lẻ — gán trong Cuộc gọi → Cấu hình tổng đài → Máy lẻ của nhân viên.");
  const viaSip = CALL.me.webrtc && CALL.reg === "on";
  if (!viaSip && !CALL.me.click_to_call) return showInfo("Tổng đài chưa kết nối nên chưa gọi được từ CRM — kiểm tra trong Cuộc gọi → Cấu hình tổng đài.");
  // hiện ngay hồ sơ khách (tra CSDL theo số) trong lúc tổng đài nối máy
  CALL.pending = { phone, t0: Date.now() };
  profile(phone, true);
  popsRender();
  if (viaSip) return sipCall(phone);
  try {
    await api("POST", "/calls/dial", { phone, ...ctx });
    toast(`Điện thoại máy lẻ ${CALL.me.extension} sẽ đổ chuông — nhấc máy để nối với ${phone}`);
    setTimeout(callsLive, 600);
  } catch (e) { CALL.pending = { phone, t0: Date.now(), info: "Không gọi được: " + e.message }; popsRender(); toast(e.message, true); }
}

/* ------------------------------------------------------------ ô gọi nhanh trên thanh trên cùng: gõ số / tên → gợi ý khách → Gọi */
function quickDialRender() {
  $("#qdial")?.remove();
  const host = $(".topbar .presence");
  if (!host) return;
  const w = document.createElement("form");
  w.id = "qdial"; w.className = "qdial"; w.autocomplete = "off";
  w.innerHTML = `<span class="qd-ic">${icon("phone", "sm")}</span><input id="qdNum" inputmode="tel" placeholder="Nhập số / tên khách để gọi" aria-label="Số điện thoại cần gọi">
    <button class="btn sm primary" type="submit" title="Gọi (Enter)">${icon("phone", "sm")}<span>Gọi</span></button><div class="qd-sug hidden" id="qdSug"></div>`;
  host.parentNode.insertBefore(w, host);
  const inp = $("#qdNum", w), sug = $("#qdSug", w);
  let items = [], sel = -1, t, seq = 0;
  const close = () => { sug.classList.add("hidden"); sel = -1; };
  const paint = () => {
    const q = inp.value.trim();
    const raw = /\d{3,}/.test(q.replace(/\D/g, "")) && phoneish(q) ? `<button type="button" class="qd-item raw ${sel === items.length ? "on" : ""}" data-i="${items.length}">${icon("phone", "sm")}<div><b>Gọi ${esc(q)}</b><small>số nhập tay</small></div></button>` : "";
    sug.innerHTML = items.map((x, i) => `<button type="button" class="qd-item ${sel === i ? "on" : ""}" data-i="${i}">${avatar(x.name, null, "sm")}<div><b>${x.vip ? '<span class="vip">★</span>' : ""}${esc(x.name)}</b><small>${esc(x.phone)}${x.company ? " · " + esc(x.company) : ""} · ${x.type === "customer" ? "Khách hàng" : "Khách tiềm năng"}</small></div></button>`).join("") + raw
      || (q.length >= 2 ? `<div class="qd-empty">Không tìm thấy khách phù hợp</div>` : "");
    sug.classList.toggle("hidden", !sug.innerHTML);
    $$(".qd-item", sug).forEach((b) => (b.onmousedown = (e) => { e.preventDefault(); pick(+b.dataset.i); }));
  };
  const pick = (i) => {
    const x = items[i];
    close();
    if (x) { inp.value = x.phone; dial(x.phone, x.type === "customer" ? { customer_id: x.id } : { lead_id: x.id }); }
    else if (inp.value.trim()) dial(inp.value.trim());
  };
  inp.oninput = () => {
    clearTimeout(t); sel = -1;
    const q = inp.value.trim();
    if (q.length < 2) { items = []; return close(); }
    const my = ++seq;
    t = setTimeout(async () => { try { const r = await api("GET", "/calls/suggest?q=" + encodeURIComponent(q)); if (my === seq) { items = r.items || []; paint(); } } catch {} }, 200);
  };
  inp.onkeydown = (e) => {
    const n = items.length + (sug.querySelector(".raw") ? 1 : 0);
    if (e.key === "ArrowDown" && n) { e.preventDefault(); sel = (sel + 1) % n; paint(); }
    else if (e.key === "ArrowUp" && n) { e.preventDefault(); sel = (sel - 1 + n) % n; paint(); }
    else if (e.key === "Escape") { close(); inp.blur(); }
  };
  inp.onfocus = () => { if (items.length) paint(); };
  inp.onblur = () => setTimeout(close, 150);
  w.onsubmit = (e) => {
    e.preventDefault();
    const q = inp.value.trim();
    if (sel >= 0) return pick(sel);
    if (!q) return inp.focus();
    // gõ tên thay vì số: gọi người đầu tiên trong gợi ý
    if (!phoneish(q)) return items[0] ? pick(0) : toast("Nhập số điện thoại hoặc chọn khách trong danh sách gợi ý", true);
    close(); dial(q);
  };
}

/* bấm số điện thoại bất kỳ (data-tel) → gọi qua tổng đài; không có tổng đài thì để trình duyệt mở tel: như bình thường */
document.addEventListener("click", (e) => {
  const a = e.target.closest("[data-tel]");
  if (!a || !CALL.me?.extension) return;
  e.preventDefault(); e.stopPropagation();
  const ctx = {};
  if (a.dataset.rt === "customer") ctx.customer_id = +a.dataset.rid;
  if (a.dataset.rt === "lead") ctx.lead_id = +a.dataset.rid;
  if (a.dataset.conv) ctx.conversation_id = +a.dataset.conv;
  dial(a.dataset.tel, ctx);
}, true);

/* ------------------------------------------------------------ softphone (JsSIP) */
function loadJsSip() {
  if (window.JsSIP) return Promise.resolve();
  return (loadJsSip.p ||= new Promise((ok, bad) => {
    const s = document.createElement("script"); s.src = "/vendor/jssip.min.js"; s.onload = ok; s.onerror = () => bad(new Error("Không tải được thư viện softphone"));
    document.head.appendChild(s);
  }));
}
const pcConfig = () => ({ iceServers: (CALL.me.ice || []).filter(Boolean).map((u) => ({ urls: u })) });
async function sipStart() {
  try { await loadJsSip(); } catch (e) { CALL.reg = "error"; CALL.regErr = e.message; return dockPaint(); }
  const m = CALL.me;
  try {
    JsSIP.debug.disable("JsSIP:*");
    const ua = (CALL.ua = new JsSIP.UA({
      sockets: [new JsSIP.WebSocketInterface(m.wss_url)], uri: `sip:${m.extension}@${m.sip_domain}`, password: m.sip_password,
      display_name: S.me.name, register: true, session_timers: false, user_agent: "OMINI-CRM", connection_recovery_min_interval: 3, connection_recovery_max_interval: 60,
    }));
    CALL.reg = "wait";
    ua.on("registered", () => { CALL.reg = "on"; CALL.regErr = ""; dockPaint(); });
    ua.on("unregistered", () => { CALL.reg = "off"; dockPaint(); });
    ua.on("disconnected", () => { if (CALL.reg === "on") { CALL.reg = "wait"; dockPaint(); } });
    ua.on("registrationFailed", (e) => { CALL.reg = "error"; CALL.regErr = "Đăng ký máy lẻ thất bại: " + (e.cause || "") + (e.response?.status_code ? " (" + e.response.status_code + ")" : ""); dockPaint(); });
    ua.on("newRTCSession", (e) => sipSession(e.session, e.originator === "remote"));
    ua.start();
  } catch (e) { CALL.reg = "error"; CALL.regErr = e.message; }
  dockPaint();
}
function sipSession(sess, incoming) {
  if (CALL.sess && incoming) { sess.terminate({ status_code: 486, reason_phrase: "Busy Here" }); return; } // đang có cuộc gọi
  CALL.sess = sess; sess._incoming = incoming; CALL.muted = CALL.held = false;
  const u = sess.remote_identity?.uri?.user || "";
  sess._num = sess._num || u; sess._name = sess.remote_identity?.display_name || "";
  const audio = $("#pdAudio");
  const attach = () => sess.connection?.addEventListener("track", (ev) => { if (audio && ev.streams[0]) { audio.srcObject = ev.streams[0]; audio.play().catch(() => {}); } });
  if (sess.connection) attach(); else sess.on("peerconnection", attach);
  sess.on("accepted", () => { ringStop(); sess._start = Date.now(); dockPaint(); tickRun(); });
  sess.on("confirmed", () => { sess._start ||= Date.now(); dockPaint(); tickRun(); });
  const end = (ev) => {
    ringStop();
    if (CALL.sess === sess) CALL.sess = null;
    if (!incoming && CALL.pending) { CALL.pending = null; popsRender(); }
    const cause = ev?.cause && !["Terminated", "Canceled", "Bye"].includes(ev.cause) ? ev.cause : "";
    if (cause) toast("Cuộc gọi kết thúc: " + cause, cause !== "Busy" && cause !== "Rejected" ? false : true);
    dockPaint(); tickRun(); setTimeout(callsLive, 800);
  };
  sess.on("ended", end); sess.on("failed", end);
  if (incoming) {
    ringStart(); dockOpen(true);
    if (window.Notification && Notification.permission === "granted" && document.hidden) new Notification("Cuộc gọi đến: " + (sess._name || u), { tag: "sip-call" });
    api("GET", "/calls/lookup?phone=" + encodeURIComponent(u)).then((r) => { if (CALL.sess === sess) { sess._info = r; dockPaint(); } }).catch(() => {});
  }
  dockPaint();
}
function sipCall(number) {
  const m = CALL.me;
  const n = (m.dial_prefix || "") + String(number).replace(/[^\d+*#]/g, "");
  try {
    const s = CALL.ua.call(`sip:${n}@${m.sip_domain}`, { mediaConstraints: { audio: true, video: false }, pcConfig: pcConfig(), rtcOfferConstraints: { offerToReceiveAudio: true } });
    s._num = number; dockOpen(true);
    api("GET", "/calls/lookup?phone=" + encodeURIComponent(number)).then((r) => { if (CALL.sess === s) { s._info = r; dockPaint(); } }).catch(() => {});
  } catch (e) { CALL.pending = null; popsRender(); toast("Không gọi được: " + e.message, true); }
}
function sipAnswer() {
  const s = CALL.sess; if (!s || !s._incoming) return;
  ringStop();
  try { s.answer({ mediaConstraints: { audio: true, video: false }, pcConfig: pcConfig() }); } catch (e) { toast("Không nghe được: " + e.message + " (cho phép trình duyệt dùng micro)", true); }
}
function sipHangup() { try { CALL.sess?.terminate(); } catch {} ringStop(); }

/* ------------------------------------------------------------ bàn phím điện thoại (góc dưới phải) */
function dockRender() {
  $("#phoneDock")?.remove();
  if (!CALL.me?.extension) return;
  const d = document.createElement("div");
  d.id = "phoneDock"; d.className = "pdock";
  d.innerHTML = `<audio id="pdAudio" autoplay></audio><div class="pdock-panel hidden" id="pdPanel"></div>
    <button type="button" class="pdock-fab" id="pdFab" title="Điện thoại">${icon("phone")}<span class="pd-dot" id="pdDot"></span></button>`;
  document.body.appendChild(d);
  $("#pdFab").onclick = () => dockOpen();
  dockPaint();
}
function dockOpen(force) {
  const p = $("#pdPanel"); if (!p) return;
  p.classList.toggle("hidden", force ? false : !p.classList.contains("hidden"));
  if (!p.classList.contains("hidden")) $("#pdNum")?.focus();
}
function dockPaint() {
  const p = $("#pdPanel"), dot = $("#pdDot"), m = CALL.me;
  if (!p || !m) return;
  const st = m.webrtc ? { on: ["on", `Softphone · máy lẻ ${m.extension}`], wait: ["wait", "Đang kết nối tổng đài..."], error: ["bad", CALL.regErr || "Chưa đăng ký được máy lẻ"], off: ["bad", "Softphone chưa đăng ký"] }[CALL.reg]
    : [m.connected ? "on" : "bad", m.connected ? `Gọi qua điện thoại bàn · máy lẻ ${m.extension}` : "Tổng đài chưa kết nối"];
  dot.className = "pd-dot " + st[0];
  $("#pdFab").classList.toggle("busy", !!CALL.sess);
  const s = CALL.sess;
  const head = `<div class="pd-head"><span class="pd-dot ${st[0]}"></span><small>${esc(st[1])}</small><button type="button" class="icon-btn" id="pdClose">${icon("x", "sm")}</button></div>`;
  if (s) {
    const info = s._info || {}, est = s.isEstablished(), ring = s._incoming && !est;
    p.innerHTML = head + `<div class="pd-call">${avatar(info.name || s._name || s._num, null, "lg")}<b>${info.vip ? '<span class="vip">★</span>' : ""}${esc(info.name || s._name || s._num)}</b>
      <div class="muted">${esc(s._num)}${info.company ? " · " + esc(info.company) : ""}</div>
      <div class="pd-state">${ring ? "Cuộc gọi đến..." : est ? `<span id="pdTimer">00:00</span>` : "Đang gọi..."}</div>
      ${info.customer_id || info.lead_id ? `<button type="button" class="btn sm ghost" id="pdOpen">${icon("user", "sm")}Mở hồ sơ</button>` : ""}
      ${est ? `<div class="pd-keys mini hidden" id="pdDtmf">${[1, 2, 3, 4, 5, 6, 7, 8, 9, "*", 0, "#"].map((k) => `<button type="button" data-k="${k}">${k}</button>`).join("")}</div>` : ""}
      <div class="pd-acts">${ring ? `<button type="button" class="pd-btn ok" id="pdAns" title="Nghe">${icon("phone")}</button>` : ""}
        ${est ? `<button type="button" class="pd-btn ${CALL.muted ? "on" : ""}" id="pdMute" title="${CALL.muted ? "Bật micro" : "Tắt micro"}">${CALL.muted ? "🔇" : "🎙"}</button>
          <button type="button" class="pd-btn ${CALL.held ? "on" : ""}" id="pdHold" title="${CALL.held ? "Tiếp tục" : "Giữ máy"}">${CALL.held ? "▶" : "⏸"}</button>
          <button type="button" class="pd-btn" id="pdKp" title="Bàn phím">⌨</button>` : ""}
        <button type="button" class="pd-btn end" id="pdEnd" title="${ring ? "Từ chối" : "Kết thúc"}">${icon("phone")}</button></div></div>`;
    $("#pdAns")?.addEventListener("click", sipAnswer);
    $("#pdEnd").onclick = sipHangup;
    $("#pdOpen")?.addEventListener("click", () => openDetail(info.customer_id ? "customer" : "lead", info.customer_id || info.lead_id));
    $("#pdMute")?.addEventListener("click", () => { CALL.muted = !CALL.muted; CALL.muted ? s.mute({ audio: true }) : s.unmute({ audio: true }); dockPaint(); });
    $("#pdHold")?.addEventListener("click", () => { CALL.held = !CALL.held; CALL.held ? s.hold() : s.unhold(); dockPaint(); });
    $("#pdKp")?.addEventListener("click", () => $("#pdDtmf").classList.toggle("hidden"));
    $$("#pdDtmf [data-k]").forEach((b) => (b.onclick = () => { try { s.sendDTMF(String(b.dataset.k)); } catch {} }));
    tickPaint();
  } else {
    p.innerHTML = head + `<form class="pd-dial" id="pdForm"><input id="pdNum" inputmode="tel" placeholder="Nhập số điện thoại" autocomplete="off">
      <div class="pd-keys">${[1, 2, 3, 4, 5, 6, 7, 8, 9, "*", 0, "#"].map((k) => `<button type="button" data-k="${k}">${k}</button>`).join("")}</div>
      <button class="btn primary" style="width:100%;justify-content:center">${icon("phone", "sm")}Gọi</button>
      <small class="muted">${m.webrtc ? "Nghe / nói bằng tai nghe trên máy tính (cần cho phép micro)." : "Điện thoại bàn của bạn sẽ đổ chuông trước, nhấc máy để nối với khách."}</small>
      ${m.webrtc && CALL.reg !== "on" ? `<button type="button" class="btn sm" id="pdRetry">${icon("refresh", "sm")}Kết nối lại softphone</button>` : ""}</form>`;
    $$(".pd-keys [data-k]", p).forEach((b) => (b.onclick = () => { const i = $("#pdNum"); i.value += b.dataset.k; i.focus(); }));
    $("#pdForm").onsubmit = (e) => { e.preventDefault(); const n = $("#pdNum").value.trim(); if (n) dial(n); };
    $("#pdRetry")?.addEventListener("click", () => { try { CALL.ua?.stop(); } catch {} sipStart(); });
  }
  $("#pdClose").onclick = () => p.classList.add("hidden");
  popsRender();
}

/* ------------------------------------------------------------ ghi âm & tin "cuộc gọi" trong hộp thư */
async function playRecording(btn, id) {
  const box = btn.closest(".rec-box") || btn.parentNode;
  btn.disabled = true;
  try {
    const r = await fetch(`/api/calls/${id}/recording`, { headers: { Authorization: "Bearer " + S.token } });
    if (!r.ok) { let d = "Không tải được ghi âm"; try { d = (await r.json()).detail || d; } catch {} throw new Error(d); }
    const url = URL.createObjectURL(await r.blob());
    box.innerHTML = `<audio controls autoplay src="${url}" class="rec-audio"></audio><a class="btn xs" href="${url}" download="ghi-am-${id}.wav" title="Tải ghi âm">${icon("download", "sm")}</a>`;
  } catch (e) { toast(e.message, true); btn.disabled = false; }
}
document.addEventListener("click", (e) => { const b = e.target.closest("[data-rec]"); if (b) { e.preventDefault(); e.stopPropagation(); playRecording(b, +b.dataset.rec); } }, true);
const recBtn = (id) => `<span class="rec-box"><button type="button" class="btn xs" data-rec="${id}" title="Nghe ghi âm">${icon("play", "sm")}Nghe</button></span>`;
function callAttHtml(a) {
  const dir = a.direction === "out" ? "Gọi đi" : "Cuộc gọi đến";
  return `<div class="att-call ${a.result}"><span class="ac-ic">${icon("phone", "sm")}</span><div><b>${a.result === "missed" ? "Cuộc gọi nhỡ" : dir}</b>
    <small>${a.result === "answered" ? "Thời lượng " + mmss(a.talk_sec) : CALL_RES[a.result] || ""}${a.agent_name ? " · " + esc(a.agent_name) : ""}</small></div>${a.recording ? recBtn(a.call_id) : ""}</div>`;
}

/* ============================================================ trang Cuộc gọi */
async function viewCalls(params) {
  const v = $("#view");
  const admin = S.me.role === "admin";
  const tab = params.get("tab") || "log";
  const TABS = [["log", "Lịch sử cuộc gọi"], ["report", "Báo cáo"], ...(admin ? [["setup", "Cấu hình tổng đài"]] : [])];
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Cuộc gọi</h1><p>Tổng đài Asterisk / FreePBX · popup khách gọi đến, gọi từ CRM, ghi âm và báo cáo</p></div>
    <div class="actions">${CALL.me?.extension ? `<button class="btn primary" id="clDial">${icon("phone", "sm")}Gọi điện</button>` : ""}</div></div>
    <div class="seg" style="margin-bottom:16px">${TABS.map(([k, l]) => `<button onclick="location.hash='#/calls?tab=${k}'" class="${tab === k ? "on" : ""}">${l}</button>`).join("")}</div>
    <div id="clBody"><div class="empty"><span class="spin"></span></div></div>`;
  $("#clDial")?.addEventListener("click", () => dockOpen(true));
  if (tab === "report") return callReport();
  if (tab === "setup" && admin) return callSetup();
  return callLog();
}

async function callLog() {
  const st = (callLog.st ||= { direction: "", result: "", agent_id: "", q: "", date_from: "", date_to: "", page: 1 });
  const b = $("#clBody");
  const lead = isManager();
  b.innerHTML = `<div class="card table-card"><form class="filters" id="clf" style="padding:14px 16px 0">
      <div class="search">${icon("search", "sm")}<input name="q" placeholder="Số điện thoại / tên khách" value="${esc(st.q)}"></div>
      <select name="direction">${opts({ "": "Chiều: Tất cả", in: "Gọi đến", out: "Gọi đi" }, st.direction)}</select>
      <select name="result">${opts({ "": "Kết quả: Tất cả", answered: "Đã nghe", missed: "Gọi nhỡ", noanswer: "Không nghe máy", busy: "Máy bận", failed: "Không liên lạc được", live: "Đang diễn ra" }, st.result)}</select>
      ${lead ? `<select name="agent_id"><option value="">Nhân viên: Tất cả</option>${S.users.map((u) => `<option value="${u.id}" ${String(st.agent_id) === String(u.id) ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select>` : ""}
      <input type="date" name="date_from" value="${st.date_from}" title="Từ ngày"><input type="date" name="date_to" value="${st.date_to}" title="Đến ngày">
    </form>
    <div class="table-wrap"><table><thead><tr><th>Thời gian</th><th>Khách</th><th>Chiều</th><th>Kết quả</th><th>Nhân viên</th><th>Đổ chuông</th><th>Thời lượng</th><th>Ghi âm</th><th>Ghi chú</th><th></th></tr></thead><tbody id="clTb"><tr><td colspan="10" class="empty"><span class="spin"></span></td></tr></tbody></table></div>
    <div class="pager" id="clPg"></div></div>`;
  const f = $("#clf");
  let t;
  const read = () => { for (const k of ["q", "direction", "result", "agent_id", "date_from", "date_to"]) if (f[k]) st[k] = f[k].value; st.page = 1; load(); };
  f.oninput = (e) => { clearTimeout(t); t = setTimeout(read, e.target.name === "q" ? 350 : 0); };
  f.onsubmit = (e) => { e.preventDefault(); read(); };
  async function load() {
    const q = new URLSearchParams(Object.entries({ ...st, size: 30 }).filter(([, x]) => x !== "" && x != null));
    let r;
    try { r = await api("GET", "/calls?" + q); } catch (e) { return fail(e); }
    const tb = $("#clTb"); if (!tb) return;
    tb.innerHTML = r.items.map((c) => {
      const res = c.state !== "ended" ? `<span class="pill p-new">${c.state === "talking" ? "Đang gọi" : "Đang đổ chuông"}</span>` : `<span class="pill p-${CALL_PILL[c.result] || "low"}">${esc(c.result_label || "")}</span>`;
      const who = c.customer_id ? `<a href="#" data-cust="customer:${c.customer_id}">${esc(c.contact_name)}</a>` : c.lead_id ? `<a href="#" data-cust="lead:${c.lead_id}">${esc(c.contact_name)}</a>` : esc(c.contact_name || "");
      return `<tr><td style="white-space:nowrap">${fmtTime(c.started_at)}</td>
        <td><div>${who || '<span class="muted">Chưa có trong CRM</span>'}</div><small>${telLink(c.phone) || '<span class="muted">Số ẩn</span>'}</small></td>
        <td><span class="call-dir ${c.direction}">${c.direction === "in" ? "↙ Gọi đến" : "↗ Gọi đi"}</span>${c.did ? `<small class="muted" style="display:block">${esc(c.did)}</small>` : ""}</td>
        <td>${res}${c.note && c.state === "ended" && c.result !== "answered" && !c.note.startsWith("Khách") ? "" : ""}</td>
        <td>${c.agent_name ? esc(c.agent_name) : '<span class="muted">—</span>'}${c.extension ? `<small class="muted" style="display:block">máy lẻ ${esc(c.extension)}</small>` : ""}</td>
        <td>${c.ring_sec ? c.ring_sec + " giây" : ""}</td><td>${c.result === "answered" ? mmss(c.talk_sec) : ""}</td>
        <td>${c.has_recording ? recBtn(c.id) : ""}</td>
        <td class="cl-note" data-note="${c.id}" title="Bấm để sửa ghi chú">${c.note ? esc(c.note) : '<span class="muted">+ ghi chú</span>'}</td>
        <td style="white-space:nowrap">${c.phone ? `<button type="button" class="btn xs" data-tel="${esc(c.phone)}" ${c.customer_id ? `data-rt="customer" data-rid="${c.customer_id}"` : c.lead_id ? `data-rt="lead" data-rid="${c.lead_id}"` : ""} title="Gọi lại">${icon("phone", "sm")}</button>` : ""}
          ${c.conversation_id ? `<a class="btn xs" href="#/inbox?c=${c.conversation_id}" title="Hội thoại">${icon("inbox", "sm")}</a>` : ""}</td></tr>`;
    }).join("") || `<tr><td colspan="10" class="empty">Chưa có cuộc gọi${CALL.me?.enabled ? "" : " — quản trị viên cần cấu hình tổng đài (tab «Cấu hình tổng đài»)"}</td></tr>`;
    $$("[data-cust]", tb).forEach((a) => (a.onclick = (e) => { e.preventDefault(); const [t, id] = a.dataset.cust.split(":"); openDetail(t, +id); }));
    $$("[data-note]", tb).forEach((td) => (td.onclick = () => {
      const c = r.items.find((x) => x.id === +td.dataset.note);
      const val = prompt("Ghi chú cuộc gọi", c.note || "");
      if (val === null) return;
      api("PATCH", `/calls/${c.id}`, { note: val }).then(() => { toast("Đã lưu ghi chú"); load(); }).catch(fail);
    }));
    const pages = Math.ceil(r.total / r.size);
    $("#clPg").innerHTML = `<span>${r.total} cuộc gọi</span>${pages > 1 ? `<span style="flex:1"></span><button class="btn sm" ${st.page <= 1 ? "disabled" : ""} id="clPrev">‹</button><span>${st.page}/${pages}</span><button class="btn sm" ${st.page >= pages ? "disabled" : ""} id="clNext">›</button>` : ""}`;
    $("#clPrev")?.addEventListener("click", () => { st.page--; load(); });
    $("#clNext")?.addEventListener("click", () => { st.page++; load(); });
  }
  S.onRt = (k) => { if (k.has("call")) rtThrottle(load); };
  load();
}

async function callReport() {
  const st = (callReport.st ||= { date_from: "", date_to: "", agent_id: "" }); // để trống: máy chủ tính 7 ngày gần nhất theo giờ Việt Nam
  const b = $("#clBody");
  b.innerHTML = `<form class="card" id="crf"><div class="card-b inline-filters" style="display:flex;gap:10px;flex-wrap:wrap;align-items:center">
      <span class="lbl">Từ</span><input type="date" name="date_from" value="${st.date_from}"><span class="lbl">đến</span><input type="date" name="date_to" value="${st.date_to}">
      ${isManager() ? `<select name="agent_id"><option value="">Tất cả nhân viên</option>${S.users.map((u) => `<option value="${u.id}" ${String(st.agent_id) === String(u.id) ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select>` : ""}
      <button class="btn primary">${icon("search", "sm")}Xem</button></div></form><div id="crOut" style="margin-top:16px"><div class="empty"><span class="spin"></span></div></div>`;
  const f = $("#crf");
  f.onsubmit = (e) => { e.preventDefault(); st.date_from = f.date_from.value; st.date_to = f.date_to.value; st.agent_id = f.agent_id?.value || ""; load(); };
  async function load() {
    let r;
    try { r = await api("GET", "/calls/report?" + new URLSearchParams(Object.entries(st).filter(([, x]) => x))); } catch (e) { return fail(e); }
    if (!st.date_from) { f.date_from.value = r.date_from; f.date_to.value = r.date_to; }
    const k = r.kpi;
    const tile = (ic, cls, l, val, s) => `<div class="card kpi"><div class="ic ${cls}">${icon(ic)}</div><div><div class="l">${l}</div><div class="v">${val}</div>${s ? `<div class="s">${s}</div>` : ""}</div></div>`;
    const maxH = Math.max(1, ...r.by_hour.map((h) => h.inbound + h.outbound));
    $("#crOut").innerHTML = `<div class="grid kpis">
        ${tile("phone", "c-indigo", "Tổng cuộc gọi", k.total, `${k.inbound} gọi đến · ${k.outbound} gọi đi`)}
        ${tile("check", "c-green", "Tỷ lệ nghe máy", k.answer_rate == null ? "—" : k.answer_rate + "%", `${k.inbound_answered}/${k.inbound} cuộc gọi đến`)}
        ${tile("x", "c-red", "Gọi nhỡ", k.missed, `${k.missed_not_called_back} cuộc chưa gọi lại`)}
        ${tile("clock", "c-amber", "Thời lượng TB", mmss(k.avg_talk_sec), `Tổng ${mmss(k.total_talk_sec)} · chờ nghe TB ${k.avg_ring_sec} giây`)}
        ${tile("arrow", "c-sky", "Gọi đi kết nối", k.outbound_connect_rate == null ? "—" : k.outbound_connect_rate + "%", `${k.outbound_answered}/${k.outbound} cuộc gọi đi`)}
      </div>
      <div class="grid" style="grid-template-columns:repeat(auto-fit,minmax(min(420px,100%),1fr));gap:16px;margin-top:16px">
        <div class="card"><div class="card-h"><h2>Theo nhân viên</h2></div><div class="table-wrap"><table><thead><tr><th>Nhân viên</th><th>Nghe máy</th><th>Gọi đi</th><th>Gọi đi kết nối</th><th>Tổng thời lượng</th><th>TB / cuộc</th><th>Chờ nghe TB</th></tr></thead><tbody>
          ${r.by_agent.map((a) => `<tr><td>${esc(a.agent_name || "#" + a.agent_id)}</td><td>${a.in_answered}</td><td>${a.out_total}</td><td>${a.out_answered}</td><td>${mmss(a.talk_sec)}</td><td>${mmss(a.avg_talk_sec)}</td><td>${a.avg_ring_sec ? a.avg_ring_sec + " giây" : "—"}</td></tr>`).join("") || '<tr><td colspan="7" class="empty">Chưa có dữ liệu</td></tr>'}
        </tbody></table></div></div>
        <div class="card"><div class="card-h"><h2>Theo giờ trong ngày</h2><span class="sub">gọi đến · gọi nhỡ · gọi đi</span></div><div class="card-b"><div class="hour-bars">
          ${r.by_hour.filter((h) => h.hour >= 6 && h.hour <= 22 || h.inbound + h.outbound).map((h) => `<div class="hb" title="${h.hour}h: ${h.inbound} gọi đến (${h.missed} nhỡ), ${h.outbound} gọi đi">
            <div class="hb-col"><i class="o" style="height:${(h.outbound / maxH) * 100}%"></i><i class="a" style="height:${((h.inbound - h.missed) / maxH) * 100}%"></i><i class="m" style="height:${(h.missed / maxH) * 100}%"></i></div><small>${h.hour}</small></div>`).join("")}
        </div><div class="hb-legend"><span><i class="a"></i>Đã nghe</span><span><i class="m"></i>Gọi nhỡ</span><span><i class="o"></i>Gọi đi</span></div></div></div>
      </div>
      <div class="card" style="margin-top:16px"><div class="card-h"><h2>Theo ngày</h2></div><div class="table-wrap"><table><thead><tr><th>Ngày</th><th>Gọi đến</th><th>Đã nghe</th><th>Gọi nhỡ</th><th>Gọi đi</th></tr></thead><tbody>
        ${r.by_day.slice().reverse().map((d) => `<tr><td>${fmtDate(d.date)}</td><td>${d.inbound}</td><td>${d.answered}</td><td>${d.missed ? `<b style="color:var(--bad)">${d.missed}</b>` : 0}</td><td>${d.outbound}</td></tr>`).join("")}
      </tbody></table></div></div>`;
  }
  load();
}

async function callSetup() {
  const b = $("#clBody");
  let c;
  try { c = await api("GET", "/calls/settings"); } catch (e) { b.innerHTML = ""; return fail(e); }
  const inp = (k, label, ph, secret) => `<label>${label}<input name="${k}" type="text" value="${esc(c[k])}" placeholder="${esc(ph || "")}" autocomplete="off" spellcheck="false" data-lpignore="true" data-1p-ignore data-form-type="other"${secret ? ' class="secret"' : ""}></label>`;
  const s = c.status || {};
  const origin = new URL(c.crm_origin || location.origin).host;
  b.innerHTML = `<div class="stack" style="display:grid;gap:16px">
    <form class="card ch-card" id="pbxForm"><div class="card-h"><div class="ch-logo ch-call">${icon("phone")}</div><div style="margin-right:auto"><h2>Tổng đài Asterisk / FreePBX</h2><div class="muted" style="font-size:12px">Kết nối qua AMI (Asterisk Manager Interface) để nhận sự kiện cuộc gọi và gọi ra từ CRM</div></div>
      <span class="status ${s.connected ? "on" : "off"}">${s.connected ? "● Đã kết nối" : "Chưa kết nối"}</span></div>
      <div class="card-b" style="display:grid;gap:12px">
        ${s.connected ? `<small class="muted">${esc(s.banner || "")} · từ ${fmtTime(s.since)}</small>` : s.error ? `<div class="claim-bar busy">${icon("info", "sm")}<span>${esc(s.error)}</span></div>` : ""}
        <label class="switch"><input type="checkbox" name="pbx_enabled" ${c.pbx_enabled === "1" ? "checked" : ""}>Bật kênh gọi điện</label>
        <div class="sub-h">Kết nối AMI</div>
        <div class="form three">${inp("pbx_ami_host", "Địa chỉ tổng đài (IP / tên miền)", "192.168.1.10")}${inp("pbx_ami_port", "Cổng AMI", "5038")}${inp("pbx_ami_user", "Tài khoản AMI", "omini")}</div>
        ${inp("pbx_ami_secret", "Mật khẩu AMI", "", 1)}
        <div class="sub-h">Gọi ra (click-to-call)</div>
        <div class="form three">${inp("pbx_context", "Context gọi ra", "from-internal")}${inp("pbx_originate_channel", "Kênh máy lẻ", "PJSIP/{ext}")}${inp("pbx_dial_prefix", "Tiền tố gọi ra ngoài", "để trống, hoặc 9")}</div>
        <div class="form">${inp("pbx_ext_maxlen", "Máy lẻ tối đa bao nhiêu chữ số", "5")}<label class="switch" style="align-self:end"><input type="checkbox" name="pbx_popup" ${c.pbx_popup !== "0" ? "checked" : ""}>Hiện popup thông tin khách khi có cuộc gọi đến</label></div>
        <div class="sub-h">Softphone trên trình duyệt (WebRTC)</div>
        <div class="form three">${inp("pbx_wss_url", "Địa chỉ WebSocket của tổng đài", "wss://pbx.congty.vn:8089/ws")}${inp("pbx_sip_domain", "SIP domain", "pbx.congty.vn")}${inp("pbx_ice", "STUN/TURN (cách nhau dấu phẩy)", "stun:stun.l.google.com:19302")}</div>
        <div class="sub-h">Ghi âm</div>
        <small class="muted">Cách 1 (khuyên dùng khi tổng đài cùng máy chủ / mạng nội bộ): gắn thư mục ghi âm vào container — biến <code>RECORDING_PATH</code> trong <code>.env</code>. Hiện tại: <code>${esc(c.recording_dir)}</code> ${c.recording_dir_ok ? '<b style="color:var(--ok)">✓ có dữ liệu</b>' : '<b style="color:var(--warn)">chưa có tệp</b>'}.<br>Cách 2: tải qua HTTP từ tổng đài (máy chủ web phục vụ thư mục <code>/var/spool/asterisk/monitor</code>).</small>
        <div class="form three">${inp("pbx_recording_url", "Địa chỉ tải ghi âm (HTTP)", "https://pbx.congty.vn/recordings")}${inp("pbx_recording_user", "Tài khoản (Basic auth)")}${inp("pbx_recording_pass", "Mật khẩu", "", 1)}</div>
        <details><summary class="t2" style="cursor:pointer;font-weight:500">Hướng dẫn cấu hình FreePBX / Asterisk</summary><ol class="steps" style="margin-top:8px">
          <li>Tạo tài khoản AMI: FreePBX → <b>Settings → Asterisk Manager Users → Add</b> (hoặc thêm vào <code>/etc/asterisk/manager_custom.conf</code>):<pre class="api-doc">[omini]
secret = MatKhauManh
deny = 0.0.0.0/0.0.0.0
permit = &lt;IP máy chủ CRM&gt;/255.255.255.255
read = system,call,agent,user,dialplan,cdr,reporting
write = system,call,originate,reporting</pre>Rồi <code>asterisk -rx "manager reload"</code>. Mở cổng 5038 trên tường lửa của tổng đài <b>chỉ cho IP máy chủ CRM</b>.</li>
          <li>Gán máy lẻ cho từng nhân viên ở bảng bên dưới (số máy lẻ giống trên FreePBX).</li>
          <li>Ghi âm: bật <b>Call Recording</b> trong Inbound Routes / Extensions. CRM lấy tên tệp từ sự kiện <code>MIXMONITOR_FILENAME</code>.</li>
          <li>Softphone trình duyệt: trên FreePBX bật <b>WebRTC</b> cho máy lẻ (PJSIP: Transport <code>0.0.0.0-wss</code>, Media Encryption DTLS-SRTP, ICE Support = Yes, AVPF = Yes), dùng chứng chỉ HTTPS hợp lệ cho cổng 8089 và nhập Secret của máy lẻ vào cột «Mật khẩu SIP». Website CRM phải chạy HTTPS (trình duyệt chỉ cho dùng micro trên HTTPS) — tên miền CRM: <code>${esc(origin)}</code>.</li>
        </ol></details>
      </div>
      <div class="m-foot"><button type="button" class="btn" id="pbxTest">${icon("refresh", "sm")}Kiểm tra kết nối</button><button class="btn primary">Lưu</button></div></form>

    <div class="card"><div class="card-h"><h2>Máy lẻ của nhân viên</h2><span class="sub">để trống số máy lẻ = không dùng tổng đài</span></div>
      <div class="table-wrap"><table><thead><tr><th>Nhân viên</th><th>Máy lẻ</th><th>Mật khẩu SIP (softphone)</th><th>Softphone trình duyệt</th><th></th></tr></thead><tbody>
      ${c.extensions.map((x) => `<tr data-u="${x.user_id}"><td><div class="cell-main">${avatar(x.name, null, "sm")}<div><div>${esc(x.name)}</div><small class="muted">${esc(LABELS.role[x.role] || x.role)}</small></div></div></td>
        <td><input name="extension" value="${esc(x.extension || "")}" placeholder="vd: 101" style="width:110px" autocomplete="off"></td>
        <td><input name="sip_password" class="secret" value="${esc(x.sip_password || "")}" placeholder="${x.extension ? "giữ nguyên" : ""}" style="width:180px" autocomplete="off" data-lpignore="true" data-1p-ignore></td>
        <td><label class="switch"><input type="checkbox" name="webrtc" ${x.webrtc ? "checked" : ""}>Bật</label></td>
        <td><button type="button" class="btn sm" data-save>Lưu</button></td></tr>`).join("")}
      </tbody></table></div></div></div>`;
  const form = $("#pbxForm");
  form.onsubmit = (e) => {
    e.preventDefault();
    const data = {};
    $$("input[name], select[name]", form).forEach((i) => { data[i.name] = i.type === "checkbox" ? (i.checked ? "1" : "0") : i.value; });
    busy(e.submitter, async () => { await api("PUT", "/calls/settings", data); toast("Đã lưu — đang kết nối tổng đài..."); setTimeout(() => { if (location.hash.includes("tab=setup")) callSetup(); }, 4000); callSetup(); callsInit(); });
  };
  $("#pbxTest").onclick = (e) => busy(e.currentTarget, async () => {
    const r = await api("POST", "/calls/settings/test");
    r.ok ? toast("Kết nối thành công: " + r.name) : toast("Lỗi: " + r.error, true);
  });
  $$("[data-save]", b).forEach((btn) => (btn.onclick = () => {
    const tr = btn.closest("tr");
    const d = { extension: $("[name=extension]", tr).value.trim(), sip_password: $("[name=sip_password]", tr).value, webrtc: $("[name=webrtc]", tr).checked };
    busy(btn, async () => { await api("PUT", `/calls/extensions/${tr.dataset.u}`, d); toast("Đã lưu máy lẻ"); if (+tr.dataset.u === S.me.id) callsInit(); callSetup(); });
  }));
}
