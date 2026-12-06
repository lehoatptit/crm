/* SaleFlow CRM – frontend (vanilla JS, no build step) */
"use strict";
const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];
const esc = (v) => String(v ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const money = (v) => new Intl.NumberFormat("vi-VN").format(Math.round(v || 0)) + " ₫";
const short = (v) => (v >= 1e9 ? (v / 1e9).toFixed(1).replace(".0", "") + " tỷ" : v >= 1e6 ? (v / 1e6).toFixed(1).replace(".0", "") + " tr" : new Intl.NumberFormat("vi-VN").format(v || 0));
const parseDt = (v) => new Date(v.length <= 10 ? v + "T00:00:00" : v.endsWith("Z") ? v : v + "Z");
const fmtDate = (v) => (v ? parseDt(v).toLocaleDateString("vi-VN") : "");
const fmtTime = (v) => (v ? parseDt(v).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit" }) : "");
const hhmm = (v) => parseDt(v).toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" });
function ago(v) {
  const s = (Date.now() - parseDt(v)) / 1000;
  if (s < 60) return "vừa xong";
  if (s < 3600) return Math.floor(s / 60) + " phút";
  if (s < 86400) return Math.floor(s / 3600) + " giờ";
  if (s < 86400 * 7) return Math.floor(s / 86400) + " ngày";
  return fmtDate(v);
}

/* ------------------------------------------------------------ icons */
const IC = {
  logo: '<path d="M4 17l5-5 4 4 7-8" stroke-width="2.6"/>',
  grid: '<rect x="3" y="3" width="7" height="9" rx="1.5"/><rect x="14" y="3" width="7" height="5" rx="1.5"/><rect x="14" y="12" width="7" height="9" rx="1.5"/><rect x="3" y="16" width="7" height="5" rx="1.5"/>',
  inbox: '<path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/>',
  target: '<circle cx="12" cy="12" r="10"/><circle cx="12" cy="12" r="6"/><circle cx="12" cy="12" r="2"/>',
  users: '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>',
  briefcase: '<rect x="2" y="7" width="20" height="14" rx="2"/><path d="M16 21V5a2 2 0 0 0-2-2h-4a2 2 0 0 0-2 2v16"/>',
  check: '<path d="m9 11 3 3L22 4"/><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11"/>',
  sparkles: '<path d="M12 3l1.9 5.8L20 11l-6.1 2.2L12 19l-1.9-5.8L4 11l6.1-2.2z"/><path d="M19 3v4M17 5h4"/>',
  plug: '<path d="M12 22v-5"/><path d="M9 8V2"/><path d="M15 8V2"/><path d="M18 8v5a4 4 0 0 1-4 4h-4a4 4 0 0 1-4-4V8z"/>',
  shield: '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/>',
  settings: '<path d="M4 21v-7M4 10V3M12 21v-9M12 8V3M20 21v-5M20 12V3M1 14h6M9 8h6M17 16h6"/>',
  search: '<circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  download: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><path d="m7 10 5 5 5-5"/><path d="M12 15V3"/>',
  upload: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><path d="m17 8-5-5-5 5"/><path d="M12 3v12"/>',
  x: '<path d="M18 6 6 18M6 6l12 12"/>',
  edit: '<path d="M12 20h9"/><path d="M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4z"/>',
  trash: '<path d="M3 6h18"/><path d="M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6"/><path d="M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2"/>',
  phone: '<path d="M22 16.9v3a2 2 0 0 1-2.2 2 19.8 19.8 0 0 1-8.6-3.1 19.5 19.5 0 0 1-6-6A19.8 19.8 0 0 1 2.1 4.2 2 2 0 0 1 4.1 2h3a2 2 0 0 1 2 1.7c.1.9.4 1.8.7 2.7a2 2 0 0 1-.5 2.1L8 9.8a16 16 0 0 0 6 6l1.3-1.3a2 2 0 0 1 2.1-.4c.9.3 1.8.6 2.7.7a2 2 0 0 1 1.7 2z"/>',
  mail: '<rect x="2" y="4" width="20" height="16" rx="2"/><path d="m22 7-10 6L2 7"/>',
  note: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><path d="M14 2v6h6M16 13H8M16 17H8"/>',
  meeting: '<rect x="3" y="4" width="18" height="18" rx="2"/><path d="M16 2v4M8 2v4M3 10h18"/>',
  logout: '<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><path d="m16 17 5-5-5-5"/><path d="M21 12H9"/>',
  send: '<path d="m22 2-7 20-4-9-9-4z"/><path d="M22 2 11 13"/>',
  left: '<path d="m15 18-6-6 6-6"/>',
  right: '<path d="m9 18 6-6-6-6"/>',
  link: '<path d="M10 13a5 5 0 0 0 7.5.5l3-3a5 5 0 0 0-7-7l-1.7 1.7"/><path d="M14 11a5 5 0 0 0-7.5-.5l-3 3a5 5 0 0 0 7 7l1.7-1.7"/>',
  trend: '<path d="m22 7-8.5 8.5-5-5L2 17"/><path d="M16 7h6v6"/>',
  coin: '<circle cx="12" cy="12" r="10"/><path d="M15 9.5c0-1.4-1.3-2.5-3-2.5s-3 1-3 2.5 1.3 2 3 2.5 3 1.1 3 2.5-1.3 2.5-3 2.5-3-1.1-3-2.5M12 5v2M12 17v2"/>',
  clock: '<circle cx="12" cy="12" r="10"/><path d="M12 6v6l4 2"/>',
  bell: '<path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.9 1.9 0 0 0 3.4 0"/>',
  refresh: '<path d="M21 12a9 9 0 1 1-3-6.7L21 8"/><path d="M21 3v5h-5"/>',
  userplus: '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M19 8v6M22 11h-6"/>',
  copy: '<rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/>',
  arrow: '<path d="M5 12h14"/><path d="m12 5 7 7-7 7"/>',
  info: '<circle cx="12" cy="12" r="10"/><path d="M12 16v-4M12 8h.01"/>',
  post: '<rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="8.5" cy="8.5" r="1.5"/><path d="m21 15-5-5L5 21"/>',
  cog: '<path d="M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z"/>',
};
const icon = (n, cls = "") => `<svg class="i ${cls}" viewBox="0 0 24 24">${IC[n] || ""}</svg>`;
const hydrateIcons = (root = document) => $$("[data-icon]", root).forEach((el) => { el.innerHTML = icon(el.dataset.icon); el.removeAttribute("data-icon"); });

const PALETTE = ["#4f46e5", "#0ea5e9", "#10b981", "#f59e0b", "#ef4444", "#8b5cf6", "#ec4899", "#14b8a6", "#64748b"];
function avatar(name, img, cls = "", channel) {
  const n = String(name || "?").trim();
  const parts = n.split(/\s+/);
  const ini = (parts.length > 1 ? parts[parts.length - 1][0] + parts[0][0] : n.slice(0, 2)).toUpperCase();
  let h = 0; for (const ch of n) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  const ch = channel ? `<span class="ch">${chBadge(channel)}</span>` : "";
  const inner = img ? `<img src="${esc(img)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : "";
  return `<span class="av ${cls}" style="background:${PALETTE[h % PALETTE.length]}">${esc(ini)}${inner}${ch}</span>`;
}
const chBadge = (c) => `<span class="ch-badge ch-${c}" title="${c === "zalo" ? "Zalo" : "Messenger"}">${c === "zalo" ? "Z" : "M"}</span>`;

const S = { token: localStorage.getItem("token"), me: null, users: [], timers: [] };
const LABELS = {
  status: { new: "Mới", contacted: "Đã liên hệ", qualified: "Tiềm năng", lost: "Thất bại", converted: "Đã chuyển đổi" },
  stage: { prospect: "Tiếp cận", proposal: "Gửi báo giá", negotiation: "Đàm phán", won: "Thành công", lost: "Thất bại" },
  kind: { person: "Cá nhân", company: "Doanh nghiệp" },
  priority: { low: "Thấp", normal: "Bình thường", high: "Cao" },
  role: { admin: "Quản trị viên", manager: "Quản lý", leader: "Trưởng nhóm", sales: "Nhân viên kinh doanh" },
  cstatus: { new: "Chờ trả lời", replied: "Đã trả lời", done: "Đã xong", hidden: "Đã ẩn", removed: "Đã xóa" },
  act: { note: "Ghi chú", call: "Cuộc gọi", email: "Email", meeting: "Cuộc họp", system: "Hệ thống" },
  rtype: { customer: "Khách hàng", lead: "Lead", deal: "Cơ hội" },
  channel: { zalo: "Zalo", messenger: "Messenger" },
};
const STAGE_COLOR = { prospect: "#6366f1", proposal: "#0ea5e9", negotiation: "#f59e0b", won: "#10b981", lost: "#ef4444" };
const ACT_STYLE = { note: ["note", "c-indigo"], call: ["phone", "c-green"], email: ["mail", "c-sky"], meeting: ["meeting", "c-amber"], system: ["cog", "c-violet"] };
const SOURCES = ["Website", "Zalo", "Messenger", "Facebook", "Google Ads", "TikTok", "Giới thiệu", "Sự kiện", "Gọi điện", "Khác"];
const pill = (cls, text) => `<span class="pill p-${cls}">${esc(text)}</span>`;

/* ------------------------------------------------------------ api */
async function api(method, path, body, isForm) {
  const opt = { method, headers: {} };
  if (S.token) opt.headers.Authorization = "Bearer " + S.token;
  if (body !== undefined) {
    if (isForm) opt.body = body;
    else { opt.headers["Content-Type"] = "application/json"; opt.body = JSON.stringify(body); }
  }
  const r = await fetch("/api" + path, opt);
  if (r.status === 401 && path !== "/auth/login") { logout(); throw new Error("Phiên đăng nhập hết hạn"); }
  const ct = r.headers.get("content-type") || "";
  const data = ct.includes("json") ? await r.json() : await r.text();
  if (!r.ok) {
    let d = data.detail ?? data;
    if (Array.isArray(d)) d = d.map((e) => `${(e.loc || []).slice(-1)[0]}: ${e.msg}`).join("; ");
    throw new Error(typeof d === "string" ? d : "Có lỗi xảy ra");
  }
  return data;
}
function toast(msg, bad) {
  const t = $("#toast");
  t.innerHTML = icon(bad ? "info" : "check", "sm") + esc(msg);
  t.className = "toast" + (bad ? " bad" : "");
  clearTimeout(toast._t);
  toast._t = setTimeout(() => t.classList.add("hidden"), 3200);
}
const fail = (e) => toast(e.message || String(e), true);
async function busy(btn, fn) {
  const old = btn.innerHTML; btn.disabled = true; btn.innerHTML = `<span class="spin"></span> Đang xử lý...`;
  try { return await fn(); } catch (e) { fail(e); } finally { btn.disabled = false; btn.innerHTML = old; }
}

/* ------------------------------------------------------------ auth */
$("#loginForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const f = new FormData(e.target);
  try {
    const r = await api("POST", "/auth/login", { email: f.get("email"), password: f.get("password") });
    S.token = r.token; localStorage.setItem("token", r.token);
    $("#loginErr").textContent = "";
    await boot();
  } catch (err) { $("#loginErr").textContent = err.message; }
});
$("#logout").onclick = logout;
function logout() {
  S.token = null; localStorage.removeItem("token");
  clearTimers(); clearInterval(S.unreadTimer);
  $("#shell").classList.add("hidden"); $("#login").classList.remove("hidden");
}
async function boot() {
  hydrateIcons();
  if (!S.token) return logout();
  try { S.me = await api("GET", "/auth/me"); } catch { return; }
  S.users = await api("GET", "/users");
  $("#login").classList.add("hidden"); $("#shell").classList.remove("hidden");
  $("#meAv").innerHTML = avatar(S.me.name, null, "sm");
  $("#meName").textContent = S.me.name;
  $("#meRole").textContent = LABELS.role[S.me.role];
  $$(".admin-only").forEach((el) => el.classList.toggle("hidden", S.me.role !== "admin"));
  pollUnread(); clearInterval(S.unreadTimer); S.unreadTimer = setInterval(pollUnread, 15000);
  route();
}
async function pollUnread() {
  try {
    const { count } = await api("GET", "/conversations/unread");
    $("#navUnread").textContent = count; $("#navUnread").classList.toggle("hidden", !count);
    const fb = await api("GET", "/fb/counts").catch(() => ({ badge: 0 }));
    $("#navPosts").textContent = fb.badge; $("#navPosts").classList.toggle("hidden", !fb.badge);
    $("#bellDot").classList.toggle("hidden", !count && !fb.badge);
  } catch {}
}
const isManager = () => S.me && ["admin", "manager", "leader"].includes(S.me.role);

/* ------------------------------------------------------------ router */
const ROUTES = {
  dashboard: ["Tổng quan", viewDashboard], inbox: ["Hộp thư", viewInbox], posts: ["Bài viết Fanpage", viewPosts], leads: ["Lead", () => viewList("lead")],
  customers: ["Khách hàng", () => viewList("customer")], deals: ["Cơ hội bán hàng", viewDeals], tasks: ["Công việc", () => viewList("task")],
  assistant: ["Trợ lý AI", viewAssistant], channels: ["Kênh kết nối", viewChannels], users: ["Người dùng", viewUsers], settings: ["Cài đặt", viewSettings],
};
const clearTimers = () => { S.timers.forEach(clearInterval); S.timers = []; };
window.addEventListener("hashchange", route);
function route() {
  clearTimers();
  if (!S.me) return;
  const [r, qs] = (location.hash.replace("#/", "") || "dashboard").split("?");
  const [title, fn] = ROUTES[r] || ROUTES.dashboard;
  $$("#nav a").forEach((a) => a.classList.toggle("active", a.dataset.r === r));
  $("#crumb").textContent = title;
  $("#view").style.padding = r === "inbox" ? "0" : "";
  fn(new URLSearchParams(qs || ""));
}

/* ------------------------------------------------------------ global search */
(() => {
  let t;
  const q = $("#gq"), res = $("#gres");
  q.addEventListener("input", () => {
    clearTimeout(t);
    if (!q.value.trim()) return res.classList.add("hidden");
    t = setTimeout(async () => {
      const p = encodeURIComponent(q.value.trim());
      const [c, l] = await Promise.all([api("GET", `/customers?q=${p}&size=6`), api("GET", `/leads?q=${p}&size=6`)]).catch(() => [{ items: [] }, { items: [] }]);
      const rows = [...c.items.map((x) => ["customer", x]), ...l.items.map((x) => ["lead", x])];
      res.innerHTML = rows.length ? rows.map(([t, x]) => `<a href="#" data-t="${t}" data-id="${x.id}">${avatar(x.name, null, "sm")}<div style="flex:1;min-width:0"><b>${esc(x.name)}</b><div class="muted" style="font-size:12px">${esc(x.phone || x.email || x.company || "")}</div></div><span class="pill plain">${LABELS.rtype[t]}</span></a>`).join("")
        : `<div class="empty" style="padding:20px">Không tìm thấy kết quả</div>`;
      res.classList.remove("hidden");
      $$("a", res).forEach((a) => (a.onclick = (e) => { e.preventDefault(); res.classList.add("hidden"); q.value = ""; openDetail(a.dataset.t, +a.dataset.id); }));
    }, 250);
  });
  document.addEventListener("click", (e) => { if (!e.target.closest(".gsearch")) res.classList.add("hidden"); });
})();

/* ------------------------------------------------------------ modal + forms */
function openModal(html, wide) {
  const c = $("#modalCard");
  c.className = "modal-card" + (wide ? " wide" : "");
  c.innerHTML = html;
  $("#modal").classList.remove("hidden");
  $$("[data-close]", c).forEach((b) => (b.onclick = closeModal));
  return c;
}
function closeModal() { $("#modal").classList.add("hidden"); }
$("#modal").addEventListener("mousedown", (e) => { if (e.target.id === "modal") closeModal(); });
document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeModal(); });
const opts = (map, val) => Object.entries(map).map(([k, v]) => `<option value="${esc(k)}" ${String(k) === String(val ?? "") ? "selected" : ""}>${esc(v)}</option>`).join("");

function field(f, val) {
  const name = `name="${f.k}"`, req = f.required ? "required" : "";
  let input;
  if (f.type === "select") input = `<select ${name}>${opts(f.options, val ?? f.default)}</select>`;
  else if (f.type === "user") input = `<select ${name} ${isManager() ? "" : "disabled"}><option value="">— Tôi —</option>${S.users.filter((u) => u.active).map((u) => `<option value="${u.id}" ${u.id == val ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select>`;
  else if (f.type === "customer") input = `<select ${name}><option value="">— Không chọn —</option>${(f.list || []).map((c) => `<option value="${c.id}" ${c.id == val ? "selected" : ""}>${esc(c.name)}</option>`).join("")}</select>`;
  else if (f.type === "textarea") input = `<textarea ${name} ${req} placeholder="${esc(f.ph || "")}">${esc(val)}</textarea>`;
  else if (f.type === "datalist") input = `<input ${name} list="dl-${f.k}" value="${esc(val)}"><datalist id="dl-${f.k}">${f.options.map((o) => `<option value="${esc(o)}">`).join("")}</datalist>`;
  else input = `<input ${name} type="${f.type || "text"}" value="${esc(val)}" ${req} placeholder="${esc(f.ph || "")}" ${f.type === "number" ? 'step="any" min="0"' : ""}>`;
  return `<label class="${f.full ? "full" : ""}">${esc(f.label)}${f.required ? ' <span style="color:var(--bad)">*</span>' : ""}${input}</label>`;
}
function formModal(title, fields, values, onSubmit) {
  const c = openModal(`<form id="mform"><div class="m-head"><h2>${esc(title)}</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="m-body"><div class="form">${fields.map((f) => field(f, values[f.k])).join("")}</div></div>
    <div class="m-foot"><button type="button" class="btn" data-close>Hủy</button><button class="btn primary">Lưu</button></div></form>`);
  $("input,textarea", c)?.focus();
  $("#mform", c).onsubmit = async (e) => {
    e.preventDefault();
    const data = {};
    for (const f of fields) {
      const el = e.target.elements[f.k];
      if (f.type === "user" && el.disabled) continue;
      let v = el.value;
      if (f.type === "number") v = v === "" ? 0 : Number(v);
      else if (["user", "customer"].includes(f.type)) v = v ? Number(v) : null;
      else if (v === "") v = null;
      data[f.k] = v;
    }
    await busy(e.submitter, async () => { await onSubmit(data); closeModal(); });
  };
}

/* ------------------------------------------------------------ entities */
const scoreHtml = (s) => {
  if (s == null) return '<span class="muted">—</span>';
  const col = s >= 70 ? "var(--ok)" : s >= 40 ? "var(--warn)" : "var(--bad)";
  return `<span class="score"><span style="color:${col}">${s}</span><i><b style="width:${s}%;background:${col}"></b></i></span>`;
};
const nameCell = (r, sub) => `<div class="cell-main">${avatar(r.name)}<div style="min-width:0"><b>${esc(r.name)}</b><small>${esc(sub || "")}</small></div></div>`;
const contactCell = (r) => `<div>${esc(r.phone || "")}</div><small class="muted">${esc(r.email || "")}</small>`;
const ownerCell = (r) => (r.owner_name ? `<div class="cell-main">${avatar(r.owner_name, null, "sm")}<span>${esc(r.owner_name)}</span></div>` : '<span class="muted">—</span>');

const ENT = {
  lead: {
    title: "Lead", plural: "leads", sub: "Khách hàng tiềm năng từ mọi kênh",
    fields: () => [
      { k: "name", label: "Họ tên / Tên công ty", required: true },
      { k: "phone", label: "Điện thoại", type: "tel" },
      { k: "email", label: "Email", type: "email" },
      { k: "company", label: "Công ty" },
      { k: "source", label: "Nguồn", type: "datalist", options: SOURCES },
      { k: "status", label: "Trạng thái", type: "select", options: LABELS.status, default: "new" },
      { k: "owner_id", label: "Phụ trách", type: "user" },
      { k: "need", label: "Nhu cầu", type: "textarea", full: true, ph: "Khách quan tâm sản phẩm/dịch vụ gì?" },
    ],
    filters: [{ k: "status", label: "Trạng thái", options: LABELS.status }, { k: "source", label: "Nguồn", options: Object.fromEntries(SOURCES.map((s) => [s, s])) }],
    cols: [
      ["Lead", (r) => nameCell(r, r.company)],
      ["Liên hệ", contactCell],
      ["Nguồn", (r) => (r.source ? `<span class="tag">${esc(r.source)}</span>` : "")],
      ["Trạng thái", (r) => pill(r.status, LABELS.status[r.status])],
      ["Điểm AI", (r) => scoreHtml(r.score)],
      ["Phụ trách", ownerCell],
      ["Ngày tạo", (r) => `<span class="t2">${fmtDate(r.created_at)}</span>`],
    ],
    csv: true,
  },
  customer: {
    title: "Khách hàng", plural: "customers", sub: "Danh bạ khách hàng & doanh nghiệp",
    fields: () => [
      { k: "name", label: "Tên khách hàng", required: true },
      { k: "kind", label: "Loại", type: "select", options: LABELS.kind, default: "person" },
      { k: "phone", label: "Điện thoại", type: "tel" },
      { k: "email", label: "Email", type: "email" },
      { k: "company", label: "Công ty" },
      { k: "source", label: "Nguồn", type: "datalist", options: SOURCES },
      { k: "tags", label: "Thẻ", ph: "VIP, Bán lẻ, ..." },
      { k: "owner_id", label: "Phụ trách", type: "user" },
      { k: "address", label: "Địa chỉ", full: true },
      { k: "note", label: "Ghi chú", type: "textarea", full: true },
    ],
    filters: [{ k: "kind", label: "Loại", options: LABELS.kind }],
    cols: [
      ["Khách hàng", (r) => nameCell(r, r.company || LABELS.kind[r.kind])],
      ["Liên hệ", contactCell],
      ["Thẻ", (r) => (r.tags || "").split(",").filter((t) => t.trim()).map((t) => `<span class="tag">${esc(t.trim())}</span>`).join("")],
      ["Nguồn", (r) => esc(r.source || "")],
      ["Phụ trách", ownerCell],
      ["Ngày tạo", (r) => `<span class="t2">${fmtDate(r.created_at)}</span>`],
    ],
    csv: true,
  },
  deal: {
    title: "Cơ hội", plural: "deals",
    fields: (customers) => [
      { k: "title", label: "Tên cơ hội", required: true, full: true },
      { k: "customer_id", label: "Khách hàng", type: "customer", list: customers },
      { k: "value", label: "Giá trị (VNĐ)", type: "number" },
      { k: "stage", label: "Giai đoạn", type: "select", options: LABELS.stage, default: "prospect" },
      { k: "close_date", label: "Ngày dự kiến chốt", type: "date" },
      { k: "owner_id", label: "Phụ trách", type: "user" },
      { k: "note", label: "Ghi chú", type: "textarea", full: true },
    ],
  },
  task: {
    title: "Công việc", plural: "tasks", sub: "Việc cần làm của đội kinh doanh",
    fields: () => [
      { k: "title", label: "Nội dung công việc", required: true, full: true },
      { k: "due_date", label: "Hạn", type: "date" },
      { k: "priority", label: "Ưu tiên", type: "select", options: LABELS.priority, default: "normal" },
      { k: "owner_id", label: "Người thực hiện", type: "user" },
    ],
    filters: [{ k: "done", label: "Trạng thái", options: { 0: "Chưa xong", 1: "Đã xong" } }, { k: "priority", label: "Ưu tiên", options: LABELS.priority }],
    cols: [
      ["", (r) => `<input type="checkbox" data-done="${r.id}" ${r.done ? "checked" : ""} style="width:16px;height:16px;accent-color:var(--primary)">`],
      ["Công việc", (r) => `<b style="font-weight:500;${r.done ? "text-decoration:line-through;color:var(--muted)" : ""}">${esc(r.title)}</b>${r.related_type ? `<div><small class="muted">${LABELS.rtype[r.related_type]} #${r.related_id}</small></div>` : ""}`],
      ["Hạn", (r) => { const od = !r.done && r.due_date && r.due_date < new Date().toISOString().slice(0, 10); return r.due_date ? `<span style="display:inline-flex;gap:6px;align-items:center;${od ? "color:var(--bad);font-weight:600" : ""}">${icon("clock", "sm")}${fmtDate(r.due_date)}</span>` : ""; }],
      ["Ưu tiên", (r) => pill(r.priority, LABELS.priority[r.priority])],
      ["Người thực hiện", ownerCell],
    ],
  },
};

/* ------------------------------------------------------------ list view */
async function viewList(type) {
  const E = ENT[type];
  const st = ((viewList.st ||= {})[type] ||= { q: "", page: 1, f: type === "task" ? { done: "0" } : {} });
  const v = $("#view");
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>${E.title}</h1><p>${E.sub}</p></div>
      ${E.csv ? `<button class="btn" id="exp">${icon("download", "sm")}Xuất CSV</button><label class="btn" style="flex-direction:row;color:var(--text)">${icon("upload", "sm")}Nhập CSV<input type="file" id="imp" accept=".csv" hidden></label>` : ""}
      <button class="btn primary" id="add">${icon("plus", "sm")}Thêm ${E.title.toLowerCase()}</button></div>
    <div class="card table-card">
      <div class="filters" style="padding:14px 16px 0">
        <div class="search">${icon("search", "sm")}<input id="q" placeholder="Tìm kiếm..." value="${esc(st.q)}"></div>
        ${(E.filters || []).map((f) => `<select data-f="${f.k}"><option value="">${f.label}: Tất cả</option>${opts(f.options, st.f[f.k])}</select>`).join("")}
      </div>
      <div class="table-wrap"><table><thead><tr>${E.cols.map((c) => `<th>${c[0]}</th>`).join("")}</tr></thead><tbody id="tb"><tr><td colspan="9" class="empty"><span class="spin"></span></td></tr></tbody></table></div>
      <div class="pager" id="pager"></div></div>`;
  let timer;
  $("#q").oninput = (e) => { clearTimeout(timer); timer = setTimeout(() => { st.q = e.target.value; st.page = 1; load(); }, 300); };
  $$("[data-f]", v).forEach((s) => (s.onchange = () => { st.f[s.dataset.f] = s.value; st.page = 1; load(); }));
  $("#add").onclick = () => formModal("Thêm " + E.title.toLowerCase(), E.fields(), {}, async (d) => { await api("POST", `/${E.plural}`, d); toast("Đã lưu"); load(); });
  if (E.csv) {
    $("#exp").onclick = () => download(`/export/${type}`, `${E.plural}.csv`);
    $("#imp").onchange = async (e) => {
      const fd = new FormData(); fd.append("file", e.target.files[0]);
      try { const r = await api("POST", `/import/${type}`, fd, true); toast(`Đã nhập ${r.imported} dòng${r.errors.length ? ` · ${r.errors.length} lỗi` : ""}`); load(); } catch (err) { fail(err); }
      e.target.value = "";
    };
  }
  async function load() {
    const p = new URLSearchParams({ q: st.q, page: st.page, size: 25, ...st.f });
    const r = await api("GET", `/${E.plural}?${p}`).catch(fail);
    if (!r) return;
    $("#tb").innerHTML = r.items.length ? r.items.map((it) => `<tr class="click" data-id="${it.id}">${E.cols.map((c) => `<td>${c[1](it)}</td>`).join("")}</tr>`).join("")
      : `<tr><td colspan="${E.cols.length}"><div class="empty"><div class="ic">${icon(type === "task" ? "check" : type === "lead" ? "target" : "users", "lg")}</div>Chưa có dữ liệu</div></td></tr>`;
    const pages = Math.max(1, Math.ceil(r.total / r.size));
    $("#pager").innerHTML = `<span>${r.total} bản ghi</span><span style="display:flex;gap:6px;align-items:center">Trang ${st.page}/${pages}
      <button class="btn sm" id="pp" ${st.page <= 1 ? "disabled" : ""}>${icon("left", "sm")}</button><button class="btn sm" id="np" ${st.page >= pages ? "disabled" : ""}>${icon("right", "sm")}</button></span>`;
    $("#pp").onclick = () => { st.page--; load(); };
    $("#np").onclick = () => { st.page++; load(); };
    $$("tr.click", $("#tb")).forEach((tr) => (tr.onclick = (e) => {
      if (e.target.dataset.done) return;
      const item = r.items.find((x) => x.id == tr.dataset.id);
      if (type === "task") formModal("Sửa công việc", E.fields(), item, async (d) => { await api("PATCH", `/tasks/${item.id}`, d); load(); });
      else openDetail(type, item.id, load);
    }));
    $$("[data-done]", $("#tb")).forEach((cb) => (cb.onchange = async () => { await api("PATCH", `/tasks/${cb.dataset.done}`, { done: cb.checked }).catch(fail); load(); }));
  }
  load();
}
async function download(path, name) {
  const r = await fetch("/api" + path, { headers: { Authorization: "Bearer " + S.token } });
  if (!r.ok) return fail(new Error("Không xuất được file"));
  const a = document.createElement("a");
  a.href = URL.createObjectURL(await r.blob()); a.download = name; a.click();
}

/* ------------------------------------------------------------ detail */
async function openDetail(type, id, onChange) {
  const E = ENT[type];
  let d;
  try { d = await api("GET", `/${E.plural}/${id}`); } catch (e) { return fail(e); }
  const refresh = () => { openDetail(type, id, onChange); onChange && onChange(); };
  const info = {
    lead: [["Điện thoại", d.phone], ["Email", d.email], ["Công ty", d.company], ["Nguồn", d.source], ["Phụ trách", d.owner_name], ["Ngày tạo", fmtDate(d.created_at)], ["Nhu cầu", d.need]],
    customer: [["Loại", LABELS.kind[d.kind]], ["Điện thoại", d.phone], ["Email", d.email], ["Công ty", d.company], ["Địa chỉ", d.address], ["Nguồn", d.source], ["Thẻ", d.tags], ["Phụ trách", d.owner_name], ["Ghi chú", d.note]],
    deal: [["Khách hàng", d.customer_name], ["Giá trị", money(d.value)], ["Ngày chốt", fmtDate(d.close_date)], ["Phụ trách", d.owner_name], ["Ghi chú", d.note]],
  }[type];
  const status = type === "lead" ? pill(d.status, LABELS.status[d.status]) : type === "deal" ? pill(d.stage, LABELS.stage[d.stage]) : "";
  const aiOn = S.me.ai_enabled;
  const convs = d.conversations || [];
  const c = openModal(`
    <div class="m-head">${avatar(d.name || d.title, null, "lg")}
      <div style="margin-right:auto;min-width:0"><div class="muted" style="font-size:12px;font-weight:500">${LABELS.rtype[type]}</div><h2 style="margin:0">${esc(d.name || d.title)}</h2></div>
      ${status}
      <button class="btn" id="dEdit">${icon("edit", "sm")}Sửa</button><button class="btn danger" id="dDel">${icon("trash", "sm")}</button><button class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="detail">
      <div class="stack">
        <div class="card"><div class="card-h"><h2>Thông tin</h2></div><div class="card-b"><dl class="kv" style="margin:0">${info.map(([k, v]) => `<dt>${k}</dt><dd>${esc(v) || '<span class="muted">—</span>'}</dd>`).join("")}</dl></div></div>
        ${convs.length ? `<div class="card"><div class="card-h"><h2>Hội thoại</h2></div><div class="card-b" style="display:grid;gap:8px">${convs.map((x) => `<a class="link-card" href="#/inbox?c=${x.id}" data-close>${chBadge(x.channel)}<div style="flex:1;min-width:0"><b>${esc(x.name)}</b><div class="muted" style="font-size:12px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">${esc(x.last_text || "")}</div></div>${icon("arrow", "sm")}</a>`).join("")}</div></div>` : ""}
        ${type === "lead" ? `<div class="card"><div class="card-h"><h2>Chấm điểm AI</h2><span class="sub">${scoreHtml(d.score)}</span></div><div class="card-b">
          ${d.ai_reason ? `<div class="ai-box">${esc(d.ai_reason)}</div>` : '<p class="muted" style="margin:0">Chưa chấm điểm.</p>'}
          <div style="display:flex;gap:8px;margin-top:12px;flex-wrap:wrap"><button class="btn ai" id="aiScore" ${aiOn ? "" : "disabled"}>${icon("sparkles", "sm")}Chấm điểm bằng AI</button>
          ${d.status !== "converted" ? `<button class="btn primary" id="convert">${icon("arrow", "sm")}Chuyển thành khách hàng</button>` : ""}</div></div></div>` : ""}
        ${type === "customer" ? `<div class="card"><div class="card-h"><h2>Cơ hội bán hàng</h2><span class="sub">${d.deals.length}</span></div><div class="card-b">
          ${d.deals.map((x) => `<div class="list-row"><div class="grow"><b style="font-weight:500">${esc(x.title)}</b></div>${pill(x.stage, LABELS.stage[x.stage])}<b>${short(x.value)}</b></div>`).join("") || '<p class="muted" style="margin:0 0 8px">Chưa có cơ hội</p>'}
          <button class="btn sm" id="addDeal">${icon("plus", "sm")}Tạo cơ hội</button></div></div>` : ""}
        <div class="card"><div class="card-h"><h2>Công việc</h2></div><div class="card-b">
          ${d.tasks.map((t) => `<div class="list-row"><input type="checkbox" style="width:16px;height:16px;accent-color:var(--primary)" data-t="${t.id}" ${t.done ? "checked" : ""}><div class="grow" style="${t.done ? "text-decoration:line-through;color:var(--muted)" : ""}">${esc(t.title)}</div><small class="muted">${fmtDate(t.due_date)}</small></div>`).join("") || '<p class="muted" style="margin:0 0 8px">Chưa có công việc</p>'}
          <button class="btn sm" id="addTask">${icon("plus", "sm")}Thêm công việc</button></div></div>
      </div>
      <div class="stack">
        <div class="card"><div class="card-h"><h2>${icon("sparkles", "sm")} Trợ lý AI</h2></div><div class="card-b">
          ${aiOn ? "" : '<div class="notice" style="margin-bottom:10px">' + icon("info", "sm") + "<div>Đặt <code>ANTHROPIC_API_KEY</code> trên server để bật AI.</div></div>"}
          <div style="display:flex;gap:8px;flex-wrap:wrap"><button class="btn ai" id="aiSum" ${aiOn ? "" : "disabled"}>Tóm tắt</button>
          <input id="aiPurpose" placeholder="Mục đích email: gửi báo giá, cảm ơn, nhắc thanh toán..." style="flex:1;min-width:200px">
          <button class="btn ai" id="aiMail" ${aiOn ? "" : "disabled"}>Soạn email</button></div>
          <div id="aiOut"></div></div></div>
        <div class="card"><div class="card-h"><h2>Lịch sử tương tác</h2></div><div class="card-b">
          <form id="actForm" style="display:grid;gap:8px;margin-bottom:18px">
            <div class="seg" id="actKind">${["note", "call", "email", "meeting"].map((k, i) => `<button type="button" data-k="${k}" class="${i ? "" : "on"}">${icon(ACT_STYLE[k][0], "sm")}${LABELS.act[k]}</button>`).join("")}</div>
            <div style="display:flex;gap:8px"><input name="content" placeholder="Ghi lại nội dung trao đổi..." required><button class="btn primary">Lưu</button></div></form>
          <div class="timeline">${d.activities.map((a) => { const [ic, cl] = ACT_STYLE[a.kind] || ACT_STYLE.note; return `<div class="act"><div class="ic ${cl}">${icon(ic, "sm")}</div><div style="min-width:0"><div class="h"><b style="color:var(--text-2)">${esc(a.user_name || "Hệ thống")}</b> · ${LABELS.act[a.kind]} · ${fmtTime(a.created_at)}</div><div class="c">${esc(a.content)}</div></div></div>`; }).join("") || '<p class="muted">Chưa có tương tác</p>'}</div>
        </div></div>
      </div>
    </div>`, true);
  let kind = "note";
  $$("#actKind button", c).forEach((b) => (b.onclick = () => { kind = b.dataset.k; $$("#actKind button", c).forEach((x) => x.classList.toggle("on", x === b)); }));
  $("#dEdit", c).onclick = async () => {
    const customers = type === "deal" ? (await api("GET", "/customers?size=1000")).items : [];
    formModal("Sửa " + E.title.toLowerCase(), E.fields(customers), d, async (data) => { await api("PATCH", `/${E.plural}/${id}`, data); toast("Đã lưu"); refresh(); });
  };
  $("#dDel", c).onclick = async () => {
    if (!confirm("Xóa bản ghi này? Thao tác không thể hoàn tác.")) return;
    try { await api("DELETE", `/${E.plural}/${id}`); closeModal(); toast("Đã xóa"); onChange && onChange(); } catch (e) { fail(e); }
  };
  $("#actForm", c).onsubmit = async (e) => {
    e.preventDefault();
    try { await api("POST", "/activities", { kind, content: e.target.content.value, related_type: type, related_id: id }); refresh(); } catch (err) { fail(err); }
  };
  $("#addTask", c).onclick = () => formModal("Thêm công việc", ENT.task.fields(), {}, async (data) => { await api("POST", "/tasks", { ...data, related_type: type, related_id: id }); refresh(); });
  $$("[data-t]", c).forEach((cb) => (cb.onchange = () => api("PATCH", `/tasks/${cb.dataset.t}`, { done: cb.checked }).catch(fail)));
  $("#addDeal", c)?.addEventListener("click", () => formModal("Tạo cơ hội", ENT.deal.fields([{ id: d.id, name: d.name }]), { customer_id: d.id, title: "Cơ hội - " + d.name }, async (data) => { await api("POST", "/deals", data); refresh(); }));
  $("#convert", c)?.addEventListener("click", async () => {
    const val = prompt("Giá trị cơ hội dự kiến (VNĐ), để 0 nếu chưa rõ:", "0");
    if (val === null) return;
    try { const r = await api("POST", `/leads/${id}/convert?deal_value=${Number(val) || 0}`); toast("Đã tạo khách hàng #" + r.customer_id); refresh(); } catch (e) { fail(e); }
  });
  $("#aiScore", c)?.addEventListener("click", (e) => busy(e.currentTarget, async () => { await api("POST", `/ai/score-lead/${id}`); refresh(); }));
  $("#aiSum", c).onclick = (e) => busy(e.currentTarget, async () => { const r = await api("POST", `/ai/summary/${type}/${id}`); $("#aiOut", c).innerHTML = `<div class="ai-box" style="margin-top:12px">${esc(r.text)}</div>`; });
  $("#aiMail", c).onclick = (e) => busy(e.currentTarget, async () => {
    const r = await api("POST", `/ai/email/${type}/${id}`, { purpose: $("#aiPurpose", c).value || "chăm sóc khách hàng" });
    $("#aiOut", c).innerHTML = `<div class="ai-box" style="margin-top:12px">${esc(r.text)}</div><button class="btn sm" id="cp" style="margin-top:8px">${icon("copy", "sm")}Sao chép</button>`;
    $("#cp", c).onclick = () => { navigator.clipboard.writeText(r.text); toast("Đã sao chép"); };
  });
}

/* ------------------------------------------------------------ deals kanban */
async function viewDeals() {
  const v = $("#view");
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Cơ hội bán hàng</h1><p id="dsum">Kéo-thả thẻ để chuyển giai đoạn</p></div>
    <div class="search">${icon("search", "sm")}<input id="q" placeholder="Tìm cơ hội, khách hàng..."></div>
    <button class="btn primary" id="add">${icon("plus", "sm")}Thêm cơ hội</button></div><div class="kanban" id="kb"></div>`;
  let all = [];
  const load = async () => { const r = await api("GET", "/deals?size=1000").catch(fail); if (r) { all = r.items; draw(); } };
  const draw = () => {
    const q = $("#q").value.toLowerCase();
    const items = all.filter((d) => !q || (d.title + " " + (d.customer_name || "")).toLowerCase().includes(q));
    const open = items.filter((d) => !["won", "lost"].includes(d.stage));
    $("#dsum").textContent = `${open.length} cơ hội đang mở · ${money(open.reduce((s, d) => s + d.value, 0))}`;
    $("#kb").innerHTML = Object.entries(LABELS.stage).map(([k, label]) => {
      const list = items.filter((d) => d.stage === k);
      return `<div class="col" data-stage="${k}"><div class="col-h"><span class="dot" style="background:${STAGE_COLOR[k]}"></span><h3>${label}</h3><span class="n">${list.length}</span><span class="sum">${short(list.reduce((s, d) => s + d.value, 0))}</span></div>
        ${list.map((d) => `<div class="deal" draggable="true" data-id="${d.id}" style="border-top:3px solid ${STAGE_COLOR[k]}"><div class="t">${esc(d.title)}</div>
          ${d.customer_name ? `<div class="m">${icon("users", "sm")}${esc(d.customer_name)}</div>` : ""}
          ${d.close_date ? `<div class="m" style="margin-top:4px">${icon("clock", "sm")}${fmtDate(d.close_date)}</div>` : ""}
          <div class="f"><span class="val">${money(d.value)}</span>${d.owner_name ? avatar(d.owner_name, null, "sm") : ""}</div></div>`).join("")}</div>`;
    }).join("");
    $$(".deal", $("#kb")).forEach((el) => {
      el.ondragstart = (e) => e.dataTransfer.setData("id", el.dataset.id);
      el.onclick = () => openDetail("deal", +el.dataset.id, load);
    });
    $$(".col", $("#kb")).forEach((col) => {
      col.ondragover = (e) => { e.preventDefault(); col.classList.add("over"); };
      col.ondragleave = () => col.classList.remove("over");
      col.ondrop = async (e) => {
        e.preventDefault(); col.classList.remove("over");
        const id = e.dataTransfer.getData("id");
        const d = all.find((x) => x.id == id);
        if (!d || d.stage === col.dataset.stage) return;
        d.stage = col.dataset.stage; draw();
        try { await api("PATCH", `/deals/${id}`, { stage: col.dataset.stage }); if (d.stage === "won") toast("🎉 Chúc mừng chốt đơn!"); } catch (err) { fail(err); load(); }
      };
    });
  };
  $("#q").oninput = draw;
  $("#add").onclick = async () => {
    const customers = (await api("GET", "/customers?size=1000")).items;
    formModal("Thêm cơ hội", ENT.deal.fields(customers), {}, async (d) => { await api("POST", "/deals", d); load(); });
  };
  load();
}

/* ------------------------------------------------------------ dashboard */
function areaChart(points) {
  const W = 640, H = 220, P = { l: 52, r: 30, t: 16, b: 28 };
  const max = Math.max(1, ...points.map((p) => p.value)) * 1.15;
  const x = (i) => P.l + (i * (W - P.l - P.r)) / Math.max(1, points.length - 1);
  const y = (v) => P.t + (H - P.t - P.b) * (1 - v / max);
  const line = points.map((p, i) => `${i ? "L" : "M"}${x(i)},${y(p.value)}`).join(" ");
  const grid = [0, 0.25, 0.5, 0.75, 1].map((f) => `<line x1="${P.l}" x2="${W - P.r}" y1="${y(max * f)}" y2="${y(max * f)}" stroke="#eef0f5"/><text x="${P.l - 8}" y="${y(max * f) + 4}" text-anchor="end" font-size="11" fill="#8a94a6">${short(max * f)}</text>`).join("");
  return `<svg viewBox="0 0 ${W} ${H}" style="width:100%;height:auto"><defs><linearGradient id="ag" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#4f46e5" stop-opacity=".25"/><stop offset="1" stop-color="#4f46e5" stop-opacity="0"/></linearGradient></defs>
    ${grid}<path d="${line} L${x(points.length - 1)},${y(0)} L${x(0)},${y(0)} Z" fill="url(#ag)"/><path d="${line}" fill="none" stroke="#4f46e5" stroke-width="2.5" stroke-linejoin="round"/>
    ${points.map((p, i) => `<circle cx="${x(i)}" cy="${y(p.value)}" r="4" fill="#fff" stroke="#4f46e5" stroke-width="2"><title>${p.month}: ${money(p.value)}</title></circle><text x="${x(i)}" y="${H - 8}" text-anchor="middle" font-size="11" fill="#8a94a6">${p.month}</text>`).join("")}</svg>`;
}
function donut(obj, labels) {
  const entries = Object.entries(obj).sort((a, b) => b[1] - a[1]);
  const total = entries.reduce((s, [, v]) => s + v, 0);
  if (!total) return '<div class="empty">Chưa có dữ liệu</div>';
  let acc = 0;
  const stops = entries.map(([, v], i) => { const a = acc; acc += (v / total) * 360; return `${PALETTE[i % PALETTE.length]} ${a}deg ${acc}deg`; }).join(",");
  return `<div class="donut-wrap"><div class="donut" style="background:conic-gradient(${stops})"><span><div><b>${total}</b>lead</div></span></div>
    <div class="legend" style="flex:1">${entries.map(([k, v], i) => `<div><i style="background:${PALETTE[i % PALETTE.length]}"></i>${esc((labels && labels[k]) || k)}<b>${v}</b><span class="muted" style="width:38px;text-align:right">${Math.round((100 * v) / total)}%</span></div>`).join("")}</div></div>`;
}
async function viewDashboard() {
  const v = $("#view");
  v.innerHTML = '<div class="empty"><span class="spin"></span></div>';
  const d = await api("GET", "/dashboard").catch(fail);
  if (!d) return;
  const hour = new Date().getHours();
  const greet = hour < 11 ? "Chào buổi sáng" : hour < 14 ? "Chào buổi trưa" : hour < 18 ? "Chào buổi chiều" : "Chào buổi tối";
  const stageMax = Math.max(1, ...Object.values(d.by_stage).map((s) => s.value));
  const kpi = (ic, cls, l, val, s) => `<div class="card kpi"><div class="ic ${cls}">${icon(ic)}</div><div><div class="l">${l}</div><div class="v">${val}</div>${s ? `<div class="s">${s}</div>` : ""}</div></div>`;
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>${greet}, ${esc(S.me.name)} 👋</h1><p>Đây là tình hình kinh doanh hôm nay, ${new Date().toLocaleDateString("vi-VN", { weekday: "long", day: "numeric", month: "long" })}.</p></div>
    <a class="btn" href="#/inbox">${icon("inbox", "sm")}Hộp thư</a><a class="btn primary" href="#/leads">${icon("plus", "sm")}Thêm lead</a></div>
  <div class="grid kpis">
    ${kpi("coin", "c-green", "Doanh số tháng này", short(d.won_month) + (d.won_month >= 1e6 ? "" : " ₫"), `Tỉ lệ thắng ${d.win_rate}%`)}
    ${kpi("briefcase", "c-indigo", "Pipeline đang mở", short(d.open_pipeline), `${d.open_deals} cơ hội`)}
    ${kpi("target", "c-amber", "Lead mới tháng này", d.new_leads_month, `Tổng ${d.leads} lead`)}
    ${kpi("users", "c-sky", "Khách hàng", d.customers)}
    ${kpi("clock", d.overdue_tasks ? "c-red" : "c-violet", "Việc quá hạn", d.overdue_tasks, d.overdue_tasks ? "Cần xử lý ngay" : "Tuyệt vời!")}
  </div>
  <div class="grid dash" style="margin-top:16px">
    <div class="card span-2"><div class="card-h"><h2>Doanh số 6 tháng</h2><span class="sub">Cơ hội thành công</span></div><div class="card-b">${areaChart(d.revenue)}</div></div>
    <div class="card"><div class="card-h"><h2>Lead theo nguồn</h2></div><div class="card-b">${donut(d.lead_source)}</div></div>
    <div class="card span-2"><div class="card-h"><h2>Pipeline theo giai đoạn</h2></div><div class="card-b">
      ${Object.entries(LABELS.stage).map(([k, l]) => { const s = d.by_stage[k] || { count: 0, value: 0 }; return `<div class="funnel-row"><span class="t2">${l}</span><div class="bar"><i style="width:${Math.max(4, (100 * s.value) / stageMax)}%;background:${STAGE_COLOR[k]}">${s.count}</i></div><span class="v">${short(s.value)}</span></div>`; }).join("")}
    </div></div>
    <div class="card"><div class="card-h"><h2>Top nhân viên</h2><span class="sub">Doanh số</span></div><div class="card-b">
      ${d.top_sales.map((s, i) => `<div class="list-row"><b style="width:18px;color:var(--muted)">${i + 1}</b>${avatar(s.name, null, "sm")}<div class="grow">${esc(s.name)}</div><b>${short(s.value)}</b></div>`).join("") || '<div class="empty">Chưa có dữ liệu</div>'}</div></div>
    <div class="card"><div class="card-h"><h2>Lead theo trạng thái</h2></div><div class="card-b">${donut(d.lead_status, LABELS.status)}</div></div>
    <div class="card"><div class="card-h"><h2>Việc cần làm 7 ngày tới</h2><a class="sub" href="#/tasks">Xem tất cả</a></div><div class="card-b">
      ${d.upcoming_tasks.map((t) => `<div class="list-row"><span class="ic" style="color:var(--muted)">${icon("check", "sm")}</span><div class="grow">${esc(t.title)}</div>${pill(t.priority, LABELS.priority[t.priority])}<small class="muted">${fmtDate(t.due_date)}</small></div>`).join("") || '<div class="empty">Không có việc sắp tới</div>'}</div></div>
    <div class="card"><div class="card-h"><h2>Hoạt động gần đây</h2></div><div class="card-b timeline" style="max-height:340px">
      ${d.recent_activities.map((a) => { const [ic, cl] = ACT_STYLE[a.kind] || ACT_STYLE.note; return `<div class="act"><div class="ic ${cl}">${icon(ic, "sm")}</div><div style="min-width:0"><div class="h">${LABELS.rtype[a.related_type]} #${a.related_id} · ${ago(a.created_at)}</div><div class="c">${esc(a.content)}</div></div></div>`; }).join("") || '<div class="empty">Chưa có hoạt động</div>'}</div></div>
  </div>`;
}

/* ------------------------------------------------------------ inbox */
async function viewInbox(params) {
  const st = (viewInbox.st ||= { q: "", channel: "", unread: false, mine: false, active: null });
  if (params.get("c")) st.active = +params.get("c");
  const v = $("#view");
  v.innerHTML = `<div class="ib-bar" style="padding:16px 28px;border-bottom:1px solid var(--line);background:#fff;display:flex;gap:12px;align-items:center;height:56px">
      <div class="seg" id="chFilter">${[["", "Tất cả"], ["zalo", "Zalo"], ["messenger", "Messenger"]].map(([k, l]) => `<button data-c="${k}" class="${st.channel === k ? "on" : ""}">${k ? chBadge(k) : ""}${l}</button>`).join("")}</div>
      <label class="switch" style="font-size:13px"><input type="checkbox" id="fUnread" ${st.unread ? "checked" : ""}>Chưa đọc</label>
      <label class="switch" style="font-size:13px"><input type="checkbox" id="fMine" ${st.mine ? "checked" : ""}>Của tôi</label>
      ${S.me.role === "admin" ? `<a class="btn sm" href="#/channels" style="margin-left:auto">${icon("plug", "sm")}Cấu hình kênh</a>` : ""}
    </div>
    <div class="inbox" style="background:#fff">
      <div class="ib-list"><div class="head"><div class="search">${icon("search", "sm")}<input id="cq" placeholder="Tìm hội thoại..." value="${esc(st.q)}" style="min-width:0"></div></div><div class="ib-items" id="convs"></div></div>
      <div class="ib-chat" id="chat"></div>
      <div class="ib-info" id="cinfo"></div>
    </div>`;
  let convs = [], lastMsgId = 0, chatData = null;
  const loadList = async () => {
    const p = new URLSearchParams({ q: st.q, channel: st.channel, unread: st.unread, mine: st.mine });
    convs = await api("GET", "/conversations?" + p).catch(() => convs);
    drawList();
  };
  const drawList = () => {
    $("#convs").innerHTML = convs.length ? convs.map((c) => `<div class="conv ${c.id === st.active ? "on" : ""} ${c.unread ? "unread" : ""}" data-id="${c.id}">
      ${avatar(c.name, c.avatar, "", c.channel)}<div class="grow"><div class="top"><b>${esc(c.name)}</b><small>${ago(c.last_message_at)}</small></div>
      <div style="display:flex;gap:6px"><div class="last" style="flex:1">${esc(c.last_text || "")}</div>${c.unread ? `<span class="badge-n">${c.unread}</span>` : ""}</div></div></div>`).join("")
      : `<div class="empty"><div class="ic">${icon("inbox", "lg")}</div>${st.q || st.unread || st.mine ? "Không có hội thoại phù hợp bộ lọc"
          : `Chưa nhận được tin nhắn ${st.channel ? LABELS.channel[st.channel] + " " : ""}nào`}<div style="margin-top:6px;font-size:12px">Tin nhắn khách gửi tới ${st.channel === "zalo" ? "Zalo OA" : st.channel === "messenger" ? "Fanpage" : "Zalo OA / Fanpage"} sẽ tự hiện ở đây.</div>${S.me.role === "admin" ? '<div style="margin-top:8px"><a href="#/channels">Xem cấu hình kênh</a></div>' : ""}</div>`;
    $$(".conv", $("#convs")).forEach((el) => (el.onclick = () => { st.active = +el.dataset.id; history.replaceState(null, "", "#/inbox"); openConv(); drawList(); }));
  };
  const bubble = (m) => {
    const atts = (m.attachments || []).map((a) => (a.type === "image" || a.type === "sticker" || a.type === "gif") && a.url ? `<a href="${esc(a.url)}" target="_blank" rel="noopener"><img src="${esc(a.url)}" alt="" referrerpolicy="no-referrer" onerror="this.replaceWith('[Hình ảnh]')"></a>` : a.url ? `<a href="${esc(a.url)}" target="_blank" rel="noopener" style="color:inherit;text-decoration:underline">[${esc(a.type || "tệp")}]</a>` : `[${esc(a.type || "đính kèm")}]`).join("");
    const cls = m.status === "failed" ? "out failed" : m.direction;
    return `<div class="bubble ${cls}">${atts}${esc(m.text || "")}</div><div class="bmeta ${m.direction}">${m.direction === "out" ? esc(m.sender_name || "Trang/OA") + " · " : ""}${hhmm(m.created_at)}${m.status === "failed" ? ` · <span style="color:var(--bad)">Gửi lỗi: ${esc(m.error)}</span>` : ""}</div>`;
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
  async function openConv() {
    if (!st.active) {
      $("#chat").innerHTML = `<div class="empty" style="margin:auto"><div class="ic">${icon("inbox", "lg")}</div>Chọn một hội thoại để bắt đầu</div>`;
      $("#cinfo").innerHTML = ""; return;
    }
    let c;
    try { c = await api("GET", `/conversations/${st.active}`); } catch (e) { st.active = null; return fail(e); }
    chatData = c; lastMsgId = 0;
    const hint = c.channel === "messenger" ? "Messenger chỉ cho phép trả lời trong 24 giờ kể từ tin nhắn cuối của khách." : "Zalo OA: tin tư vấn gửi được khi khách đã tương tác với OA gần đây.";
    $("#chat").innerHTML = `<div class="head">${avatar(c.name, c.avatar, "", c.channel)}<div style="flex:1;min-width:0"><b>${esc(c.name)}</b><div class="muted" style="font-size:12px">${LABELS.channel[c.channel]}${c.owner_name ? " · Phụ trách: " + esc(c.owner_name) : ""}</div></div>
        <button class="btn sm ai" id="aiReply" ${S.me.ai_enabled ? "" : 'disabled title="Chưa bật AI"'}>${icon("sparkles", "sm")}Gợi ý trả lời</button></div>
      <div class="thread" id="thread"></div>
      <form class="composer" id="composer"><textarea id="msgText" placeholder="Nhập tin nhắn... (Enter để gửi, Shift+Enter xuống dòng)"></textarea>
        <div class="row"><small class="muted" style="flex:1">${icon("info", "sm")} ${hint}</small><button class="btn primary">${icon("send", "sm")}Gửi</button></div></form>`;
    renderMsgs(c.messages);
    drawInfo(c);
    const ta = $("#msgText");
    ta.onkeydown = (e) => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); $("#composer").requestSubmit(); } };
    ta.oninput = () => { ta.style.height = "auto"; ta.style.height = Math.min(160, ta.scrollHeight) + "px"; };
    $("#composer").onsubmit = async (e) => {
      e.preventDefault();
      const text = ta.value.trim();
      if (!text) return;
      ta.value = ""; ta.style.height = "";
      const btn = e.submitter || $("button.primary", e.target);
      await busy(btn, async () => {
        const m = await api("POST", `/conversations/${c.id}/messages`, { text });
        renderMsgs([m], true);
        if (m.status === "failed") { toast("Gửi thất bại: " + m.error, true); ta.value = text; }
        loadList();
      });
    };
    $("#aiReply").onclick = (e) => busy(e.currentTarget, async () => { const r = await api("POST", `/ai/reply/${c.id}`); ta.value = r.text; ta.oninput(); ta.focus(); });
    pollUnread(); ta.focus();
  }
  function drawInfo(c) {
    const box = $("#cinfo");
    box.innerHTML = `<div class="who">${avatar(c.name, c.avatar, "lg", c.channel)}<h2>${esc(c.name)}</h2><div class="muted" style="font-size:12px;margin-top:4px">${LABELS.channel[c.channel]} · ID …${esc(c.external_user_id.slice(-6))}</div></div>
      <section><h3>Người phụ trách</h3><select id="cOwner" ${isManager() ? "" : "disabled"}><option value="">— Chưa phân công —</option>${S.users.filter((u) => u.active).map((u) => `<option value="${u.id}" ${u.id === c.owner_id ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select></section>
      <section><h3>Lead</h3>${c.lead ? `<div class="link-card" id="goLead">${icon("target")}<div style="flex:1;min-width:0"><b>${esc(c.lead.name)}</b><div>${pill(c.lead.status, LABELS.status[c.lead.status])}</div></div>${icon("right", "sm")}</div>`
        : `<button class="btn block" id="mkLead">${icon("userplus", "sm")}Tạo lead từ hội thoại</button>`}</section>
      <section><h3>Khách hàng</h3>${c.customer ? `<div class="link-card" id="goCust">${avatar(c.customer.name, null, "sm")}<div style="flex:1;min-width:0"><b>${esc(c.customer.name)}</b><div class="muted" style="font-size:12px">${esc(c.customer.phone || c.customer.email || "")}</div></div>${icon("right", "sm")}</div>`
        : `<button class="btn block" id="linkCust">${icon("link", "sm")}Gắn với khách hàng có sẵn</button>`}</section>`;
    $("#cOwner", box).onchange = async (e) => { await api("PATCH", `/conversations/${c.id}`, { owner_id: e.target.value ? +e.target.value : null }).catch(fail); toast("Đã phân công"); openConv(); loadList(); };
    $("#goLead", box)?.addEventListener("click", () => openDetail("lead", c.lead.id, openConv));
    $("#goCust", box)?.addEventListener("click", () => openDetail("customer", c.customer.id, openConv));
    $("#mkLead", box)?.addEventListener("click", (e) => busy(e.currentTarget, async () => { await api("POST", `/conversations/${c.id}/lead`); toast("Đã tạo lead"); openConv(); }));
    $("#linkCust", box)?.addEventListener("click", async () => {
      const list = (await api("GET", "/customers?size=1000")).items;
      formModal("Gắn với khách hàng", [{ k: "customer_id", label: "Khách hàng", type: "customer", list, full: true }], {}, async (d) => { await api("PATCH", `/conversations/${c.id}`, d); openConv(); });
    });
  }
  let qt;
  $("#cq").oninput = (e) => { clearTimeout(qt); qt = setTimeout(() => { st.q = e.target.value; loadList(); }, 250); };
  $$("#chFilter button").forEach((b) => (b.onclick = () => { st.channel = b.dataset.c; $$("#chFilter button").forEach((x) => x.classList.toggle("on", x === b)); loadList(); }));
  $("#fUnread").onchange = (e) => { st.unread = e.target.checked; loadList(); };
  $("#fMine").onchange = (e) => { st.mine = e.target.checked; loadList(); };
  await loadList();
  openConv();
  S.timers.push(setInterval(loadList, 8000));
  S.timers.push(setInterval(async () => {
    if (!chatData || chatData.id !== st.active) return;
    const c = await api("GET", `/conversations/${st.active}?after=${lastMsgId}`).catch(() => null);
    if (c && c.messages.length) renderMsgs(c.messages, true);
  }, 4000));
}

/* ------------------------------------------------------------ fanpage posts & comments */
const CSTAT_PILL = { new: "qualified", replied: "won", done: "low", hidden: "low", removed: "lost" };
const userSelect = (val, attrs = "", empty = "— Chưa giao —") => `<select ${attrs}><option value="">${empty}</option>${S.users.filter((u) => u.active).map((u) => `<option value="${u.id}" ${u.id === val ? "selected" : ""}>${esc(u.name)} · ${esc(LABELS.role[u.role] || "")}</option>`).join("")}</select>`;
const fbLink = (fbId) => (fbId && !fbId.startsWith("local-") ? `https://www.facebook.com/${encodeURIComponent(fbId)}` : "");

async function viewPosts(params) {
  const st = (viewPosts.st ||= { tab: "posts", filter: "", q: "", active: null, scope: "pending" });
  if (params.get("p")) { st.tab = "posts"; st.active = +params.get("p"); }
  if (params.get("tab")) st.tab = params.get("tab");
  const v = $("#view");
  const lead = isManager();
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Bài viết Fanpage</h1><p>Bài đăng của Trang tự hiện ở đây. ${lead ? "Phân bổ bài viết hoặc từng bình luận cho nhân viên" : "Trả lời các bình luận được giao cho bạn"} — trả lời sẽ đăng lên Facebook dưới tên Trang.</p></div>
      <div class="seg" id="ptab"><button data-t="posts">${icon("post", "sm")}Bài viết</button><button data-t="queue">${icon("inbox", "sm")}${lead ? "Bình luận cần xử lý" : "Bình luận của tôi"}</button></div>
      ${lead ? `<button class="btn" id="syncFb">${icon("refresh", "sm")}Đồng bộ từ Facebook</button>` : ""}</div>
    <div id="pbody"></div>`;
  $$("#ptab button").forEach((b) => { b.classList.toggle("on", b.dataset.t === st.tab); b.onclick = () => { st.tab = b.dataset.t; history.replaceState(null, "", "#/posts"); viewPosts(new URLSearchParams()); }; });
  $("#syncFb")?.addEventListener("click", (e) => busy(e.currentTarget, async () => {
    const r = await api("POST", "/fb/sync");
    toast(`Đã đồng bộ ${r.posts} bài viết, ${r.comments} bình luận từ "${r.page}"`); viewPosts(new URLSearchParams()); pollUnread();
  }));
  if (st.tab === "queue") return drawQueue();

  /* ---------- posts tab */
  $("#pbody").innerHTML = `<div class="posts-wrap"><div class="card posts-list"><div class="head">
      <div class="search">${icon("search", "sm")}<input id="pq" placeholder="Tìm bài viết..." value="${esc(st.q)}"></div>
      <select id="pf">${opts(lead ? { "": "Tất cả bài viết", pending: "Còn bình luận chờ", unowned: "Chưa phân bổ", mine: "Tôi phụ trách" } : { "": "Tất cả", pending: "Còn bình luận chờ" }, st.filter)}</select></div>
      <div id="plist" class="plist"></div></div><div class="card post-detail" id="pdetail"></div></div>`;
  let posts = [];
  const loadList = async () => {
    posts = await api("GET", "/fb/posts?" + new URLSearchParams({ filter: st.filter, q: st.q })).catch((e) => (fail(e), posts));
    $("#plist").innerHTML = posts.length ? posts.map((p) => `<div class="pitem ${p.id === st.active ? "on" : ""}" data-id="${p.id}">
        ${p.picture ? `<img src="${esc(p.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : `<div class="pthumb">${icon("post")}</div>`}
        <div class="grow"><div class="ptext">${esc(p.message || "(Bài viết không có nội dung chữ)")}</div>
        <div class="pmeta"><span>${fmtTime(p.created_time)}</span><span>${icon("inbox", "sm")}${p.comments || 0}</span>
        ${p.pending ? `<span class="pend">${p.pending} chờ trả lời</span>` : ""}${p.owner_name ? `<span>${icon("users", "sm")}${esc(p.owner_name)}</span>` : lead ? '<span class="muted">Chưa phân bổ</span>' : ""}</div></div></div>`).join("")
      : `<div class="empty"><div class="ic">${icon("post", "lg")}</div>${st.q || st.filter ? "Không có bài viết phù hợp" : lead ? "Chưa có bài viết nào." : "Chưa có bài viết nào được giao cho bạn."}
         ${lead && !st.q && !st.filter ? '<div style="margin-top:6px;font-size:12px">Bài đăng mới của Trang sẽ tự hiện (cần đăng ký webhook trường <b>feed</b>). Bấm <b>Đồng bộ từ Facebook</b> để lấy các bài đã đăng.</div>' : ""}</div>`;
    $$(".pitem").forEach((el) => (el.onclick = () => { st.active = +el.dataset.id; $$(".pitem").forEach((x) => x.classList.toggle("on", x === el)); openPost(); }));
    if (!st.active && posts.length && innerWidth > 1000) { st.active = posts[0].id; $(".pitem").classList.add("on"); openPost(); }
  };
  async function openPost() {
    const box = $("#pdetail");
    if (!st.active) { box.innerHTML = `<div class="empty">${icon("post", "lg")}<div>Chọn một bài viết để xem bình luận</div></div>`; return; }
    let p;
    try { p = await api("GET", `/fb/posts/${st.active}`); } catch (e) { st.active = null; box.innerHTML = ""; return fail(e); }
    const tops = p.comments.filter((c) => !c.parent_fb_id);
    const kids = (c) => p.comments.filter((x) => x.parent_fb_id === c.fb_id);
    const orphans = p.comments.filter((c) => c.parent_fb_id && !p.comments.some((x) => x.fb_id === c.parent_fb_id));
    box.innerHTML = `<div class="post-head">
        <div class="post-meta">${avatar("Fanpage", null, "sm")}<div style="flex:1"><b>Fanpage</b><div class="muted" style="font-size:12px">${fmtTime(p.created_time)}</div></div>
          ${p.permalink_url || p.permalink ? `<a class="btn sm ghost" href="${esc(p.permalink)}" target="_blank" rel="noopener">${icon("link", "sm")}Xem trên Facebook</a>` : ""}</div>
        <div class="post-body">${esc(p.message || "")}</div>${p.picture ? `<img class="post-img" src="${esc(p.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : ""}
        <div class="post-assign"><div><b>${p.comments_count ?? p.comments.filter((c) => !c.is_page).length}</b> bình luận · <b style="color:var(--warn)">${p.pending || 0}</b> chờ trả lời${lead ? ` · <b>${p.unassigned || 0}</b> chưa giao` : ""}</div>
          ${lead ? `<label>Nhân viên phụ trách bài viết ${userSelect(p.owner_id, 'id="pOwner"', "— Chưa phân bổ —")}</label>` : p.owner_name ? `<span class="muted">Phụ trách: <b>${esc(p.owner_name)}</b></span>` : ""}</div></div>
      <div class="cthread">${[...tops, ...orphans].map((c) => commentHtml(c, kids(c))).join("") || '<div class="empty">Bài viết chưa có bình luận</div>'}</div>`;
    $("#pOwner")?.addEventListener("change", async (e) => {
      const r = await api("PATCH", `/fb/posts/${p.id}`, { assignee_id: e.target.value ? +e.target.value : null }).catch(fail);
      if (r) toast(e.target.value ? `Đã phân bổ bài viết${r.assigned_comments ? ` và ${r.assigned_comments} bình luận chờ` : ""}` : "Đã bỏ phân bổ");
      openPost(); loadList(); pollUnread();
    });
    bindComments(box, p.comments, () => { openPost(); loadList(); });
  }
  let qt;
  $("#pq").oninput = (e) => { clearTimeout(qt); qt = setTimeout(() => { st.q = e.target.value; loadList(); }, 250); };
  $("#pf").onchange = (e) => { st.filter = e.target.value; loadList(); };
  await loadList();
  if (st.active) openPost(); else $("#pdetail").innerHTML = `<div class="empty">${icon("post", "lg")}<div>Chọn một bài viết để xem bình luận</div></div>`;
  S.timers.push(setInterval(loadList, 20000));
}

function commentHtml(c, replies = [], withPost) {
  const lead = isManager();
  const mine = c.assignee_id === S.me.id;
  const canAct = lead || mine || !c.assignee_id;
  const one = (x, child) => `<div class="cmt ${x.is_page ? "page" : ""} ${child ? "child" : ""} ${x.status === "new" && !x.is_page ? "pending" : ""}" data-id="${x.id}">
    ${avatar(x.is_page ? "Fanpage" : x.from_name, null, "sm")}
    <div class="grow"><div class="cbub"><b>${esc(x.is_page ? "Trang" + (x.replied_by_name ? " · " + x.replied_by_name : "") : x.from_name)}</b><div class="ctext">${esc(x.message || "")}</div>${x.attachment ? `<a href="${esc(x.attachment)}" target="_blank" rel="noopener"><img src="${esc(x.attachment)}" alt="" referrerpolicy="no-referrer" onerror="this.replaceWith('[Đính kèm]')"></a>` : ""}</div>
      <div class="cmeta"><span>${fmtTime(x.created_time)}</span>
      ${x.is_page ? "" : `${pill(CSTAT_PILL[x.status] || "low", LABELS.cstatus[x.status] || x.status)}
        ${lead ? userSelect(x.assignee_id, `class="cassign" data-id="${x.id}"`) : x.assignee_name ? `<span>${icon("users", "sm")}${esc(x.assignee_name)}</span>` : ""}
        ${x.status !== "removed" && (lead || x.assignee_id === S.me.id || !x.assignee_id) ? `<a data-a="reply">Trả lời</a><a data-a="private">Nhắn riêng</a>
          ${x.lead_id ? `<a data-a="openlead">Xem lead</a>` : `<a data-a="lead">Tạo lead</a>`}
          ${x.status === "hidden" ? '<a data-a="unhide">Bỏ ẩn</a>' : '<a data-a="hide">Ẩn</a>'}
          ${x.status === "new" ? '<a data-a="done">Đánh dấu xong</a>' : x.status === "done" ? '<a data-a="reopen">Mở lại</a>' : ""}` : ""}`}
      ${fbLink(x.fb_id) ? `<a href="${fbLink(x.fb_id)}" target="_blank" rel="noopener" class="muted">Facebook</a>` : ""}</div>
      <div class="rbox"></div></div></div>`;
  void canAct;
  return `<div class="cgroup">${withPost && c.post ? `<a class="cpost" href="#/posts?p=${c.post.id}">${icon("post", "sm")}<span>${esc(c.post.message || "(Bài viết)")}</span></a>` : ""}${one(c)}${replies.map((r) => one(r, true)).join("")}</div>`;
}

function bindComments(root, comments, refresh) {
  const byId = (id) => comments.find((c) => c.id === +id);
  $$(".cassign", root).forEach((sel) => (sel.onchange = async () => {
    await api("PATCH", `/fb/comments/${sel.dataset.id}`, { assignee_id: sel.value ? +sel.value : null }).then(() => toast("Đã giao bình luận"), fail);
    refresh(); pollUnread();
  }));
  $$(".cmt [data-a]", root).forEach((a) => (a.onclick = async (e) => {
    e.preventDefault();
    const el = a.closest(".cmt"), c = byId(el.dataset.id), act = a.dataset.a;
    if (act === "reply" || act === "private") {
      const rb = $(".rbox", el);
      const priv = act === "private";
      rb.innerHTML = `<form class="rform"><textarea placeholder="${priv ? "Tin nhắn Messenger gửi riêng cho " + esc(c.from_name) + " (mỗi bình luận chỉ nhắn được 1 lần, trong 7 ngày)" : "Trả lời công khai " + esc(c.from_name) + "..."}"></textarea>
        <div class="row">${priv ? "" : `<button type="button" class="btn sm ai" data-ai ${S.me.ai_enabled ? "" : 'disabled title="Chưa bật AI"'}>${icon("sparkles", "sm")}Gợi ý</button>`}<span style="flex:1"></span>
        <button type="button" class="btn sm ghost" data-x>Hủy</button><button class="btn sm primary">${icon("send", "sm")}${priv ? "Gửi tin nhắn" : "Trả lời"}</button></div></form>`;
      const ta = $("textarea", rb); ta.focus();
      ta.onkeydown = (ev) => { if (ev.key === "Enter" && !ev.shiftKey) { ev.preventDefault(); $("form", rb).requestSubmit(); } };
      $("[data-x]", rb).onclick = () => (rb.innerHTML = "");
      $("[data-ai]", rb)?.addEventListener("click", (ev) => busy(ev.currentTarget, async () => { ta.value = (await api("POST", `/fb/comments/${c.id}/suggest`)).text; ta.focus(); }));
      $("form", rb).onsubmit = (ev) => { ev.preventDefault(); const text = ta.value.trim(); if (!text) return;
        busy(ev.submitter || $("button.primary", rb), async () => {
          const r = await api("POST", `/fb/comments/${c.id}/${priv ? "private-reply" : "reply"}`, { text });
          toast(priv ? "Đã gửi tin nhắn riêng — hội thoại nằm trong Hộp thư" : "Đã đăng trả lời lên Facebook");
          if (priv && r.conversation_id) setTimeout(() => (location.hash = `#/inbox?c=${r.conversation_id}`), 600); else refresh();
          pollUnread();
        }); };
      return;
    }
    try {
      if (act === "lead") { const r = await api("POST", `/fb/comments/${c.id}/lead`); toast("Đã tạo lead"); return openDetail("lead", r.lead_id, refresh); }
      if (act === "openlead") return openDetail("lead", c.lead_id, refresh);
      if (act === "hide" || act === "unhide") { await api("POST", `/fb/comments/${c.id}/hide?hidden=${act === "hide"}`); toast(act === "hide" ? "Đã ẩn bình luận trên Facebook" : "Đã bỏ ẩn"); }
      if (act === "done" || act === "reopen") await api("PATCH", `/fb/comments/${c.id}`, { status: act === "done" ? "done" : "new" });
      refresh(); pollUnread();
    } catch (err) { fail(err); }
  }));
}

async function drawQueue() {
  const st = viewPosts.st, lead = isManager();
  const scopes = lead ? { pending: "Tất cả chờ trả lời", unassigned: "Chưa giao", mine: "Giao cho tôi", all: "Tất cả bình luận" } : { pending: "Chờ trả lời", all: "Tất cả" };
  if (!scopes[st.scope]) st.scope = "pending";
  const body = $("#pbody");
  body.innerHTML = `<div class="card"><div class="qbar"><div class="seg" id="qscope">${Object.entries(scopes).map(([k, l]) => `<button data-s="${k}" class="${k === st.scope ? "on" : ""}">${l}</button>`).join("")}</div>
      ${lead ? `<span style="flex:1"></span><span class="muted" id="qsel"></span>${userSelect(null, 'id="qto"', "— Giao cho... —")}<button class="btn sm" id="qassign" disabled>Giao đã chọn</button>
      <button class="btn sm primary" id="qdist" title="Chia đều các bình luận chưa giao cho nhân viên kinh doanh đang ít việc nhất">${icon("users", "sm")}Chia đều tự động</button>` : ""}</div>
    <div id="qlist" class="qlist"></div></div>`;
  const load = async () => {
    const items = await api("GET", "/fb/comments?scope=" + st.scope).catch((e) => (fail(e), []));
    $("#qlist").innerHTML = items.length ? items.map((c) => `<div class="qrow">${lead ? `<input type="checkbox" class="qchk" value="${c.id}">` : ""}<div class="grow">${commentHtml(c, [], true)}</div></div>`).join("")
      : `<div class="empty"><div class="ic">${icon("check", "lg")}</div>${st.scope === "pending" || st.scope === "unassigned" ? "Tuyệt! Không còn bình luận nào chờ xử lý." : "Chưa có bình luận"}</div>`;
    bindComments($("#qlist"), items, load);
    const upd = () => { const n = $$(".qchk:checked").length; if ($("#qsel")) $("#qsel").textContent = n ? `Đã chọn ${n}` : ""; if ($("#qassign")) $("#qassign").disabled = !n; };
    $$(".qchk").forEach((x) => (x.onchange = upd)); upd();
  };
  $$("#qscope button").forEach((b) => (b.onclick = () => { st.scope = b.dataset.s; $$("#qscope button").forEach((x) => x.classList.toggle("on", x === b)); load(); }));
  $("#qassign")?.addEventListener("click", (e) => busy(e.currentTarget, async () => {
    const ids = $$(".qchk:checked").map((x) => +x.value);
    const r = await api("POST", "/fb/comments/assign", { ids, assignee_id: $("#qto").value ? +$("#qto").value : null });
    toast(`Đã giao ${r.assigned} bình luận`); load(); pollUnread();
  }));
  $("#qdist")?.addEventListener("click", (e) => busy(e.currentTarget, async () => { const r = await api("POST", "/fb/comments/distribute"); toast(r.assigned ? `Đã chia ${r.assigned} bình luận cho nhân viên` : "Không còn bình luận chưa giao"); load(); pollUnread(); }));
  await load();
  S.timers.push(setInterval(() => { if (!$(".rbox form") && !$$(".qchk:checked").length) load(); }, 20000));
}

/* ------------------------------------------------------------ assistant */
function viewAssistant() {
  const v = $("#view");
  const sugg = ["Tình hình pipeline hiện tại thế nào?", "Nên ưu tiên chăm sóc nguồn lead nào?", "Tóm tắt kết quả kinh doanh tháng này", "Đề xuất 3 việc cần làm tuần này"];
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Trợ lý AI</h1><p>Hỏi đáp dựa trên số liệu CRM của bạn</p></div></div>
    ${S.me.ai_enabled ? "" : `<div class="notice" style="margin-bottom:16px">${icon("info", "sm")}<div>AI chưa được bật. Quản trị viên cần đặt <code>ANTHROPIC_API_KEY</code> trong file <code>.env</code> trên server.</div></div>`}
    <div class="card" style="max-width:900px"><div class="chat" id="chat"><div class="bubble in">Xin chào! Tôi có thể phân tích dữ liệu bán hàng và đưa ra gợi ý cho bạn. Hãy thử một câu hỏi bên dưới.</div></div>
    <div style="padding:0 20px 12px" class="suggest">${sugg.map((s) => `<button>${esc(s)}</button>`).join("")}</div>
    <form id="askF" class="composer" style="border-radius:0 0 var(--r) var(--r)"><div class="row"><input name="q" placeholder="Nhập câu hỏi..." required style="border:0;box-shadow:none"><button class="btn ai" ${S.me.ai_enabled ? "" : "disabled"}>${icon("send", "sm")}Gửi</button></div></form></div>`;
  const ask = async (q) => {
    const chat = $("#chat");
    chat.insertAdjacentHTML("beforeend", `<div class="bubble out">${esc(q)}</div><div class="bubble in" id="pending"><span class="spin"></span></div>`);
    chat.scrollTop = chat.scrollHeight;
    try { const r = await api("POST", "/ai/ask", { question: q }); $("#pending").textContent = r.text; } catch (err) { $("#pending").textContent = "⚠ " + err.message; }
    $("#pending").removeAttribute("id"); chat.scrollTop = chat.scrollHeight;
  };
  $("#askF").onsubmit = (e) => { e.preventDefault(); const q = e.target.q.value; e.target.q.value = ""; ask(q); };
  $$(".suggest button", v).forEach((b) => (b.onclick = () => S.me.ai_enabled ? ask(b.textContent) : toast("AI chưa được bật", true)));
}

/* ------------------------------------------------------------ channels (admin) */
async function viewChannels() {
  const v = $("#view");
  let c;
  try { c = await api("GET", "/channels"); } catch (e) { v.innerHTML = ""; return fail(e); }
  // Secrets use a text input masked by CSS (no type=password) so browsers never pair these fields with the saved CRM login.
  const inp = (k, label, ph, type = "text") => `<label>${label}<input name="${k}" type="text" value="${esc(c[k])}" placeholder="${esc(ph || "")}" autocomplete="off" spellcheck="false" data-lpignore="true" data-1p-ignore data-form-type="other"${type === "password" ? ' class="secret"' : ""}></label>`;
  const copy = (val) => `<div class="copy-field"><input readonly value="${esc(val)}"><button type="button" class="btn sm" data-copy="${esc(val)}">${icon("copy", "sm")}</button></div>`;
  const status = (on) => `<span class="status ${on ? "on" : "off"}">${on ? "● Đã cấu hình" : "Chưa kết nối"}</span>`;
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Kênh kết nối</h1><p>Nhận và trả lời tin nhắn Zalo OA, Facebook Messenger ngay trong CRM</p></div></div>
  <div class="card" style="margin-bottom:16px"><div class="card-b" style="display:flex;align-items:center;gap:16px;flex-wrap:wrap">
    <label class="switch"><input type="checkbox" id="autoLead" ${c.auto_create_lead === "1" ? "checked" : ""}>Tự động tạo lead khi có người lạ nhắn tin lần đầu</label>
    <span class="muted" style="font-size:13px">Lead được chia đều cho nhân viên kinh doanh đang hoạt động.</span></div></div>
  <div class="grid" style="grid-template-columns:repeat(auto-fit,minmax(460px,1fr))">
    <form class="card ch-card" id="fZalo"><div class="card-h"><div class="ch-logo" style="background:var(--zalo)">Z</div><div style="margin-right:auto"><h2>Zalo Official Account</h2><div class="muted" style="font-size:12px">Nhắn tin tư vấn qua Zalo OA</div></div>${status(c.zalo_ready)}</div>
      <div class="card-b" style="display:grid;gap:12px">
        <label>Webhook URL (dán vào Zalo Developers)${copy(c.zalo_webhook)}</label>
        <div class="form">${inp("zalo_app_id", "App ID")}${inp("zalo_app_secret", "App Secret Key", "", "password")}</div>
        ${inp("zalo_oa_secret_key", "OA Secret Key (dùng xác thực webhook)", "", "password")}
        ${inp("zalo_access_token", "OA Access Token", "", "password")}
        ${inp("zalo_refresh_token", "OA Refresh Token (để tự gia hạn access token)", "", "password")}
        ${c.zalo_token_expires ? `<small class="muted">Access token hết hạn lúc ${new Date(+c.zalo_token_expires * 1000).toLocaleString("vi-VN")} — hệ thống tự gia hạn.</small>` : ""}
        <details><summary class="t2" style="cursor:pointer;font-weight:500">Hướng dẫn kết nối</summary><ol class="steps" style="margin-top:8px">
          <li>Vào <b>developers.zalo.me</b> → tạo ứng dụng, liên kết với Official Account của bạn.</li>
          <li>Lấy <b>App ID</b>, <b>App Secret Key</b>; trong mục Webhook lấy <b>OA Secret Key</b>.</li>
          <li>Dán Webhook URL ở trên, bật các sự kiện <code>user_send_text</code>, <code>user_send_image</code>, <code>follow</code>, <code>oa_send_text</code>.</li>
          <li>Dùng công cụ <b>API Explorer</b> để lấy OA Access Token và Refresh Token, dán vào đây.</li>
          <li>Webhook URL phải là <b>HTTPS</b> và truy cập được từ Internet.</li></ol></details>
      </div>
      <div class="m-foot"><button type="button" class="btn" data-test="zalo">${icon("refresh", "sm")}Kiểm tra kết nối</button><button type="button" class="btn" id="zRefresh">Gia hạn token</button><button class="btn primary">Lưu</button></div></form>

    <form class="card ch-card" id="fFb"><div class="card-h"><div class="ch-logo ch-messenger">M</div><div style="margin-right:auto"><h2>Facebook Messenger</h2><div class="muted" style="font-size:12px">Tin nhắn Fanpage</div></div>${status(c.messenger_ready)}</div>
      <div class="card-b" style="display:grid;gap:12px">
        <label>Callback URL (dán vào Meta for Developers)${copy(c.messenger_webhook)}</label>
        ${inp("fb_verify_token", "Verify Token (tự đặt, dán giống hệt bên Meta)", "vd: saleflow-" + Math.random().toString(36).slice(2, 8))}
        ${inp("fb_app_secret", "App Secret", "", "password")}
        ${inp("fb_page_token", "Page Access Token", "", "password")}
        <details><summary class="t2" style="cursor:pointer;font-weight:500">Hướng dẫn kết nối</summary><ol class="steps" style="margin-top:8px">
          <li>Vào <b>developers.facebook.com</b> → tạo App loại Business, thêm sản phẩm <b>Messenger</b>.</li>
          <li>Lưu Verify Token ở đây trước, rồi cấu hình Webhook với Callback URL + Verify Token, đăng ký <code>messages</code>, <code>message_echoes</code> và <code>feed</code> (để nhận bài viết &amp; bình luận).</li>
          <li>Tạo <b>Page Access Token</b> cho Fanpage và subscribe Page vào App.</li>
          <li>Lấy <b>App Secret</b> trong Cài đặt ứng dụng → Thông tin cơ bản.</li>
          <li>App cần quyền <code>pages_messaging</code>; để quản lý bài viết/bình luận cần thêm <code>pages_read_engagement</code>, <code>pages_read_user_content</code>, <code>pages_manage_engagement</code>, <code>pages_manage_metadata</code> (cần Meta duyệt khi dùng với khách thật).</li></ol></details>
      </div>
      <div class="m-foot"><button type="button" class="btn" data-test="messenger">${icon("refresh", "sm")}Kiểm tra kết nối</button><button class="btn primary">Lưu</button></div></form>
  </div>`;
  $$("[data-copy]", v).forEach((b) => (b.onclick = () => { navigator.clipboard.writeText(b.dataset.copy); toast("Đã sao chép"); }));
  const save = async (form) => {
    const data = {};
    $$("input[name]", form).forEach((i) => { data[i.name] = i.value; });
    await api("PUT", "/channels", data);
    toast("Đã lưu cấu hình"); viewChannels();
  };
  $("#fZalo").onsubmit = (e) => { e.preventDefault(); busy(e.submitter, () => save(e.target)); };
  $("#fFb").onsubmit = (e) => { e.preventDefault(); busy(e.submitter, () => save(e.target)); };
  $("#autoLead").onchange = (e) => api("PUT", "/channels", { auto_create_lead: e.target.checked ? "1" : "0" }).then(() => toast("Đã lưu")).catch(fail);
  $$("[data-test]", v).forEach((b) => (b.onclick = () => busy(b, async () => { const r = await api("POST", `/channels/${b.dataset.test}/test`); toast("Kết nối thành công: " + r.name); })));
  $("#zRefresh").onclick = (e) => busy(e.currentTarget, async () => { await api("POST", "/channels/zalo/refresh"); toast("Đã gia hạn token Zalo"); viewChannels(); });
}

/* ------------------------------------------------------------ users */
async function viewUsers() {
  const v = $("#view");
  S.users = await api("GET", "/users");
  const fields = (isNew) => [
    { k: "name", label: "Họ tên", required: true }, { k: "email", label: "Email", type: "email", required: true },
    { k: "role", label: "Vai trò", type: "select", options: LABELS.role, default: "sales" },
    { k: "active", label: "Trạng thái", type: "select", options: { true: "Hoạt động", false: "Khóa" }, default: "true" },
    { k: "password", label: isNew ? "Mật khẩu" : "Mật khẩu mới (để trống nếu giữ nguyên)", type: "password", required: isNew, full: true },
  ];
  const save = (u) => async (d) => { d.active = d.active === "true"; await api(u ? "PUT" : "POST", u ? `/users/${u.id}` : "/users", d); toast("Đã lưu"); viewUsers(); };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Người dùng</h1><p>Quản trị, Quản lý & Trưởng nhóm xem toàn bộ dữ liệu và phân bổ việc; Nhân viên kinh doanh chỉ xem dữ liệu mình phụ trách.</p></div>
    <button class="btn primary" id="add">${icon("userplus", "sm")}Thêm người dùng</button></div>
    <div class="card table-card"><div class="table-wrap"><table><thead><tr><th>Người dùng</th><th>Vai trò</th><th>Trạng thái</th><th>Ngày tạo</th></tr></thead><tbody>
    ${S.users.map((u) => `<tr class="click" data-id="${u.id}"><td>${nameCell(u, u.email)}</td><td>${pill(u.role === "admin" ? "converted" : u.role === "manager" ? "proposal" : u.role === "leader" ? "qualified" : "low", LABELS.role[u.role])}</td><td>${u.active ? pill("won", "Hoạt động") : pill("lost", "Đã khóa")}</td><td class="t2">${fmtDate(u.created_at)}</td></tr>`).join("")}</tbody></table></div></div>`;
  $("#add").onclick = () => formModal("Thêm người dùng", fields(true), {}, save(null));
  $$("tr.click", v).forEach((tr) => (tr.onclick = () => {
    const u = S.users.find((x) => x.id == tr.dataset.id);
    formModal("Sửa người dùng", fields(false), { ...u, active: String(u.active), password: "" }, save(u));
  }));
}

/* ------------------------------------------------------------ settings */
function viewSettings() {
  const v = $("#view");
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Cài đặt</h1><p>Tài khoản và tích hợp</p></div></div>
  <div class="grid" style="grid-template-columns:repeat(auto-fit,minmax(380px,1fr))">
    <form class="card" id="pw"><div class="card-h"><h2>Đổi mật khẩu</h2></div><div class="card-b" style="display:grid;gap:12px">
      <label>Mật khẩu hiện tại<input type="password" name="old" required></label>
      <label>Mật khẩu mới (tối thiểu 6 ký tự)<input type="password" name="new" required minlength="6"></label></div>
      <div class="m-foot"><button class="btn primary">Cập nhật mật khẩu</button></div></form>
    <div class="card"><div class="card-h"><h2>Trí tuệ nhân tạo</h2><span class="sub">${S.me.ai_enabled ? '<span class="status on">● Đang bật</span>' : '<span class="status off">Chưa bật</span>'}</span></div><div class="card-b t2" style="font-size:13px">
      ${S.me.ai_enabled ? "AI đang hoạt động: chấm điểm lead, gợi ý trả lời tin nhắn, soạn email, tóm tắt và trợ lý phân tích." : "Đặt <code>ANTHROPIC_API_KEY</code> trong file <code>.env</code> trên server rồi khởi động lại dịch vụ để bật AI."}</div></div>
    <div class="card" style="grid-column:1/-1"><div class="card-h"><h2>Thu lead tự động từ website / landing page</h2></div><div class="card-b">
      <p class="t2" style="margin-top:0">Đặt <code>PUBLIC_LEAD_KEY</code> trong <code>.env</code>, sau đó gọi API từ <b>backend</b> của website. Lead được tự động chia đều cho nhân viên kinh doanh.</p>
<pre>curl -X POST ${esc(location.origin)}/api/public/leads \\
  -H "Content-Type: application/json" -H "X-API-Key: &lt;PUBLIC_LEAD_KEY&gt;" \\
  -d '{"name":"Nguyễn Văn A","phone":"0900000000","email":"a@example.com","need":"Cần tư vấn","source":"Website"}'</pre></div></div>
  </div>`;
  $("#pw").onsubmit = (e) => { e.preventDefault(); busy(e.submitter, async () => { await api("POST", "/auth/password", { old_password: e.target.old.value, new_password: e.target.new.value }); toast("Đã đổi mật khẩu"); e.target.reset(); }); };
}

boot();
