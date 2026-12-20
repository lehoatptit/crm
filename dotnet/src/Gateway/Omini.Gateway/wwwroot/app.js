/* OMINI-CRM – frontend (vanilla JS, no build step) */
"use strict";
const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];

/* Kéo thả tệp từ máy tính vào một vùng để tải lên. onFiles(mảng File); accept(file) lọc loại tệp; enabled() bật/tắt vùng. */
function dropZone(el, onFiles, { label = "Thả tệp vào đây để tải lên", accept = null, enabled = () => true } = {}) {
  if (!el) return;
  el._dzo = { onFiles, label, accept, enabled }; // gọi lại để cập nhật hành vi (vùng được vẽ lại nhiều lần)
  if (el._dz) return;
  el._dz = true;
  let n = 0;
  const has = (e) => e.dataTransfer?.types?.includes("Files");
  const o = () => el._dzo;
  el.addEventListener("dragenter", (e) => { if (!has(e) || !o().enabled()) return; e.preventDefault(); if (++n === 1) { el.dataset.dz = o().label; el.classList.add("dz-on"); } });
  el.addEventListener("dragover", (e) => { if (has(e) && o().enabled()) { e.preventDefault(); e.dataTransfer.dropEffect = "copy"; } });
  el.addEventListener("dragleave", (e) => { if (!has(e)) return; if (--n <= 0) { n = 0; el.classList.remove("dz-on"); } });
  // Ctrl+V: ảnh / tệp vừa Ctrl+C ở ngoài máy tính (hoặc ảnh chụp màn hình) dán vào vùng này cũng tải lên luôn
  el.addEventListener("paste", (e) => {
    if (!o().enabled()) return;
    let f = [...(e.clipboardData?.files || [])];
    if (o().accept) f = f.filter(o().accept);
    if (!f.length) return;
    e.preventDefault(); e.stopPropagation(); o().onFiles(f);
  });
  el.addEventListener("drop", (e) => {
    if (!has(e) || !o().enabled()) return;
    e.preventDefault(); e.stopPropagation(); n = 0; el.classList.remove("dz-on");
    let f = [...e.dataTransfer.files];
    if (o().accept) { const ok = f.filter(o().accept); if (f.length && !ok.length) toast("Loại tệp này không được hỗ trợ ở đây", true); f = ok; }
    if (f.length) o().onFiles(f);
  });
}
// thả trượt ra ngoài vùng nhận thì không để trình duyệt mở tệp thay trang
["dragover", "drop"].forEach((t) => window.addEventListener(t, (e) => { if (e.dataTransfer?.types?.includes("Files")) e.preventDefault(); }));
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
  menu: '<path d="M4 6h16M4 12h16M4 18h16"/>',
  home: '<path d="M3 10.5 12 3l9 7.5"/><path d="M5 9.5V20a1 1 0 0 0 1 1h4v-6h4v6h4a1 1 0 0 0 1-1V9.5"/>',
  logo: '<path d="M4 17l5-5 4 4 7-8" stroke-width="2.6"/>',
  moon: '<path d="M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z"/>',
  sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
  monitor: '<rect x="2" y="3" width="20" height="14" rx="2"/><path d="M8 21h8M12 17v4"/>',
  grid: '<rect x="3" y="3" width="7" height="9" rx="1.5"/><rect x="14" y="3" width="7" height="5" rx="1.5"/><rect x="14" y="12" width="7" height="9" rx="1.5"/><rect x="3" y="16" width="7" height="5" rx="1.5"/>',
  inbox: '<path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/>',
  target: '<circle cx="12" cy="12" r="10"/><circle cx="12" cy="12" r="6"/><circle cx="12" cy="12" r="2"/>',
  user: '<circle cx="12" cy="8" r="4"/><path d="M4 21v-1a6 6 0 0 1 6-6h4a6 6 0 0 1 6 6v1"/>',
  play: '<path d="M7 4.5v15l12-7.5z"/>',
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
  route: '<circle cx="6" cy="19" r="3"/><path d="M9 19h8.5a3.5 3.5 0 0 0 0-7h-11a3.5 3.5 0 0 1 0-7H15"/><circle cx="18" cy="5" r="3"/>',
  post: '<rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="8.5" cy="8.5" r="1.5"/><path d="m21 15-5-5L5 21"/>',
  clip: '<path d="m21.4 11.1-9.2 9.2a6 6 0 0 1-8.5-8.5l9.2-9.2a4 4 0 0 1 5.7 5.7l-9.2 9.2a2 2 0 0 1-2.8-2.8l8.5-8.5"/>',
  star: '<path d="m12 2 3.1 6.3 6.9 1-5 4.9 1.2 6.8L12 17.8 5.8 21l1.2-6.8-5-4.9 6.9-1z"/>',
  chart: '<path d="M3 3v18h18"/><path d="M7 16v-4M12 16V8M17 16v-7"/>',
  cog: '<path d="M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z"/>',
};
const icon = (n, cls = "") => `<svg class="i ${cls}" viewBox="0 0 24 24">${IC[n] || ""}</svg>`;
const hydrateIcons = (root = document) => $$("[data-icon]", root).forEach((el) => { el.innerHTML = icon(el.dataset.icon); el.removeAttribute("data-icon"); });

const PALETTE = ["#4f46e5", "#0369a1", "#047857", "#b45309", "#dc2626", "#7c3aed", "#be185d", "#0f766e", "#475569"]; // chữ trắng trên các màu này đạt tương phản ≥ 4.5:1
function avatar(name, img, cls = "", channel) {
  const n = String(name || "?").trim();
  const parts = n.split(/\s+/).map((p) => p.replace(/[^\p{L}\p{N}]/gu, "")).filter(Boolean);
  const ini = (parts.length > 1 ? parts[parts.length - 1][0] + parts[0][0] : (parts[0] || "?").slice(0, 2)).toUpperCase();
  let h = 0; for (const ch of n) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  const ch = channel ? `<span class="ch">${chBadge(channel)}</span>` : "";
  const inner = img ? `<img src="${esc(img)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : "";
  return `<span class="av ${cls}" style="background:${PALETTE[h % PALETTE.length]}">${esc(ini)}${inner}${ch}</span>`;
}
const chBadge = (c) => `<span class="ch-badge ${CHN[c]?.cls || ""}" title="${esc(CHN[c]?.label || c)}">${CHN[c]?.short || "?"}</span>`;

const S = { token: localStorage.getItem("token"), me: null, users: [], timers: [] };
const LABELS = {
  status: { new: "Mới", contacted: "Đã liên hệ", qualified: "Tiềm năng", lost: "Thất bại", converted: "Đã chuyển đổi" },
  stage: { prospect: "Tiếp cận", proposal: "Gửi báo giá", negotiation: "Đàm phán", won: "Thành công", lost: "Thất bại" },
  kind: { person: "Cá nhân", company: "Doanh nghiệp" },
  priority: { low: "Thấp", normal: "Bình thường", high: "Cao" },
  role: { admin: "Quản trị viên", manager: "Quản lý", leader: "Trưởng nhóm", sales: "Nhân viên kinh doanh" },
  cstatus: { new: "Chờ trả lời", replied: "Đã trả lời", done: "Đã xong", hidden: "Đã ẩn", removed: "Đã xóa" },
  act: { note: "Ghi chú", call: "Cuộc gọi", email: "Email", meeting: "Cuộc họp", system: "Hệ thống" },
  rtype: { customer: "Khách hàng", lead: "Khách tiềm năng", deal: "Cơ hội" },
  channel: { zalo: "Zalo", messenger: "Messenger", whatsapp: "WhatsApp", email: "Email", sms: "SMS", call: "Cuộc gọi", web: "Chat website", app: "Chat ứng dụng" },
};
const STAGE_COLOR = { prospect: "#4f46e5", proposal: "#0369a1", negotiation: "#b45309", won: "#047857", lost: "#dc2626" };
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
  // máy chủ đang khởi động lại (cập nhật) → GET tự thử lại vài lần thay vì báo lỗi ngay
  let r;
  for (let attempt = 0; ; attempt++) {
    try { r = await fetch("/api" + path, opt); }
    catch { if (method === "GET" && attempt < 4) { await new Promise((ok) => setTimeout(ok, 1500 * (attempt + 1))); continue; } throw new Error("Mất kết nối tới máy chủ — kiểm tra mạng rồi thử lại"); }
    if ([502, 503, 504].includes(r.status) && method === "GET" && attempt < 4) { await new Promise((ok) => setTimeout(ok, 1500 * (attempt + 1))); continue; }
    break;
  }
  if ([502, 503, 504].includes(r.status) && !(r.headers.get("content-type") || "").includes("json"))
    throw new Error(r.status === 504 ? "Máy chủ phản hồi quá lâu — thử lại sau ít phút" : "Máy chủ đang khởi động lại hoặc đang cập nhật — đợi vài giây rồi thử lại");
  if (r.status === 401 && path !== "/auth/login") { logout(); throw new Error("Phiên đăng nhập hết hạn"); }
  const ct = r.headers.get("content-type") || "";
  const data = ct.includes("json") ? await r.json() : await r.text();
  if (!r.ok) {
    let d = data.detail ?? data;
    if (Array.isArray(d)) d = d.map((e) => `${(e.loc || []).slice(-1)[0]}: ${e.msg}`).join("; ");
    if (typeof d === "string" && /^\s*</.test(d)) d = `Lỗi máy chủ (${r.status}) — thử lại sau`; // trang lỗi HTML của Nginx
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
    if (location.hash !== "#/home") history.replaceState(null, "", "#/home"); // luôn mở Bảng điều khiển sau khi đăng nhập
    await boot();
  } catch (err) { $("#loginErr").textContent = err.message; }
});
$("#logout").onclick = logout;
/* ------------------------------------------------------------ bố cục co giãn: menu thu gọn / ngăn kéo trên điện thoại
   > 1180px: menu đầy đủ (bấm ‹ để thu gọn, ghi nhớ) · 901–1180px (laptop nhỏ, zoom 125–150%): tự thu gọn thành cột biểu tượng
   ≤ 900px (điện thoại, máy tính bảng, zoom lớn): menu thành ngăn kéo mở bằng nút ☰ */
const SIDE_KEY = "sf_side";
function layout() {
  let pref = ""; try { pref = localStorage.getItem(SIDE_KEY) || ""; } catch {}
  const w = innerWidth, root = document.documentElement;
  const mini = w > 900 && (pref === "mini" || (pref !== "full" && w <= 1180));
  root.classList.toggle("side-mini", mini);
  if (w > 900) root.classList.remove("nav-open");
  const b = $("#sideCollapse"); if (b) b.title = mini ? "Mở rộng menu" : "Thu gọn menu";
}
$$("#nav a").forEach((a) => (a.title = a.textContent.trim()));
$("#sideCollapse").onclick = () => {
  const mini = document.documentElement.classList.contains("side-mini");
  try { localStorage.setItem(SIDE_KEY, mini ? "full" : "mini"); } catch {}
  layout();
};
const closeNav = () => document.documentElement.classList.remove("nav-open");
$("#navToggle").onclick = () => document.documentElement.classList.toggle("nav-open");
$("#navBackdrop").onclick = closeNav;
document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeNav(); });
$("#nav").addEventListener("click", (e) => { if (e.target.closest("a")) closeNav(); });
addEventListener("resize", () => { clearTimeout(layout.t); layout.t = setTimeout(layout, 80); });
layout();
$("#brandHome").addEventListener("click", (e) => { if (location.hash === "#/home") { e.preventDefault(); route(); } }); // đang ở Bảng điều khiển: tải lại
function logout() {
  const tok = S.token;
  S.token = null; localStorage.removeItem("token");
  clearTimers(); clearInterval(S.unreadTimer); clearInterval(S.hbTimer); rtClose();
  if (tok && S.me) fetch("/api/me/presence", { method: "POST", headers: { "Content-Type": "application/json", Authorization: "Bearer " + tok }, body: '{"status":"offline","source":"logout"}' }).catch(() => {});
  S.me = null;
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
  $$(".lead-only").forEach((el) => el.classList.toggle("hidden", !isManager()));
  await heartbeat(); renderPresence();
  pollUnread(); clearInterval(S.unreadTimer); S.unreadTimer = setInterval(() => { if (!S.rtLive) pollUnread(); }, 15000);
  rtConnect();
  if (typeof callsInit === "function") callsInit();
  if (typeof tsInit === "function") tsInit();
  if (typeof fbpInit === "function") fbpInit();
  clearInterval(S.hbTimer); S.hbTimer = setInterval(heartbeat, 60000);
  route();
}
/* thông báo tin nhắn mới: âm thanh + toast + thông báo trình duyệt */
function beep() {
  try {
    const ctx = (beep.ctx ||= new (window.AudioContext || window.webkitAudioContext)());
    [0, 0.16].forEach((t, i) => {
      const o = ctx.createOscillator(), g = ctx.createGain();
      o.type = "sine"; o.frequency.value = i ? 1046 : 784;
      g.gain.setValueAtTime(0.0001, ctx.currentTime + t); g.gain.exponentialRampToValueAtTime(0.18, ctx.currentTime + t + 0.02);
      g.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + t + 0.22);
      o.connect(g).connect(ctx.destination); o.start(ctx.currentTime + t); o.stop(ctx.currentTime + t + 0.25);
    });
  } catch {}
}
function notifyAlerts(alerts) {
  const first = !S.seenAlerts;
  S.seenAlerts ||= new Set();
  const fresh = alerts.filter((a) => !S.seenAlerts.has(a.key));
  alerts.forEach((a) => S.seenAlerts.add(a.key));
  if (first || !fresh.length) return;
  if (S.me?.presence === "busy" && !fresh.some((a) => a.mine)) return; // đang Bận: không làm phiền với khách mới
  const a = fresh[0], label = CHN[a.channel]?.label || a.channel;
  const title = a.mine ? `${a.name} vừa nhắn (${label})` : `Khách mới chờ tiếp nhận: ${a.name} (${label})`;
  beep();
  if (!(location.hash.startsWith("#/inbox") && viewInbox.st?.active === a.id)) toast(title + (a.text ? " — " + a.text.slice(0, 60) : ""));
  if (document.hidden && window.Notification && Notification.permission === "granted") {
    const n = new Notification(title, { body: a.text || "", tag: "sf-" + a.id });
    n.onclick = () => { window.focus(); location.hash = "#/inbox?c=" + a.id; n.close(); };
  }
}
document.addEventListener("click", () => { if (window.Notification && Notification.permission === "default") Notification.requestPermission().catch(() => {}); }, { once: true });

async function pollUnread() {
  try {
    const [c, fb, ic] = await Promise.all([api("GET", "/conversations/unread"), api("GET", "/fb/counts").catch(() => ({ badge: 0 })), api("GET", "/internal/unread").catch(() => ({ count: 0 }))]);
    const set = (id, n) => { const el = $(id); if (el) { el.textContent = n; el.classList.toggle("hidden", !n); } };
    set("#navUnread", c.count); set("#navPosts", fb.badge); set("#navInternal", ic.count); set("#navQueue", isManager() ? c.queue : 0);
    if (c.presence && S.me && c.presence !== S.me.presence) { S.me.presence = c.presence; renderPresence(); }
    $("#bellDot").classList.toggle("hidden", !c.count && !fb.badge && !ic.count);
    TITLE.pre = c.count + ic.count ? `(${c.count + ic.count}) ` : ""; titleTick(true);
    notifyAlerts(c.alerts || []);
  } catch {}
}
/* ------------------------------------------------------------ tiêu đề tab chạy chữ từ phải sang trái (số tin chưa đọc giữ cố định ở đầu) */
const TITLE = { text: "OMINI CRM - The All-in-One Platform for Smarter Customer Management", gap: "\u00a0\u00a0\u00a0\u00a0•\u00a0\u00a0\u00a0\u00a0", pre: "", i: 0 };
function titleTick(now) {
  const s = TITLE.text + TITLE.gap;
  if (!now) TITLE.i = (TITLE.i + 1) % s.length;
  document.title = TITLE.pre + s.slice(TITLE.i) + s.slice(0, TITLE.i);
}
titleTick(true);
setInterval(titleTick, 300);
const isManager = () => S.me && ["admin", "manager", "leader"].includes(S.me.role);

/* ------------------------------------------------------------ router */
const ROUTES = {
  home: ["Bảng điều khiển", viewHome], dashboard: ["Tổng quan kinh doanh", viewDashboard], inbox: ["Hộp thư đa kênh", (p) => viewInbox(p)], posts: ["Bình luận Fanpage", viewPosts], fbhome: ["Tổng quan Fanpage", () => viewFbHome()], fbposts: ["Bài viết & lịch đăng", (p) => viewFbPosts(p)], fbnew: ["Tạo bài viết", (p) => viewFbNew(p)], fbcamps: ["Chiến dịch đăng bài", (p) => viewFbCamps(p)], fbtpl: ["Mẫu bài viết", () => viewFbTpl()], fbcfg: ["Cài đặt Fanpage", () => viewFbCfg()], leads: ["Khách tiềm năng", () => viewList("lead")],
  customers: ["Khách hàng", () => viewList("customer")], deals: ["Cơ hội bán hàng", viewDeals], tasks: ["Công việc", () => viewList("task")],
  routing: ["Điều phối tương tác", (p) => viewRouting(p)], monitor: ["Giám sát nhân viên", (p) => viewMonitor(p)], reports: ["Báo cáo CSKH", (p) => viewReports(p)], calls: ["Cuộc gọi", (p) => viewCalls(p)], internal: ["Chat nội bộ", (p) => viewInternal(p)], quick: ["Mẫu trả lời nhanh", () => viewQuick()],
  dial: ["Gọi tiếp", (p) => viewDial(p)], campaigns: ["Chiến dịch gọi", (p) => viewCampaigns(p)], tsdata: ["Kho data & phân bổ", (p) => viewTsData(p)], callbacks: ["Lịch gọi lại", (p) => viewCallbacks(p)], tsreport: ["Báo cáo telesale", (p) => viewTsReport(p)],
  assistant: ["Trợ lý AI", viewAssistant], channels: ["Kênh kết nối", () => viewChannels()], users: ["Người dùng", viewUsers], settings: ["Cài đặt", viewSettings],
};
const clearTimers = () => { S.timers.forEach(clearInterval); S.timers = []; S.onRt = null; };

/* ------------------------------------------------------------ realtime (Server-Sent Events)
   Máy chủ đẩy sự kiện "change" ngay khi có tin nhắn / khách mới / đổi trạng thái... (trễ < 1 giây).
   Màn hình đang mở đăng ký S.onRt(keys) để tự làm mới; số trên menu + thông báo cập nhật ở mọi màn hình. */
function rtClose() { if (S.es) { S.es.close(); S.es = null; } S.rtLive = false; rtBadge(); }
function rtBadge() {
  const el = $("#rtDot"); if (!el) return;
  el.className = "rt-dot " + (S.rtLive ? "on" : S.token ? "wait" : "");
  el.title = S.rtLive ? "Đang nhận thông báo thời gian thực" : "Đang kết nối lại thông báo thời gian thực... (vẫn tự cập nhật định kỳ)";
}
function rtConnect() {
  rtClose();
  if (!S.token || !window.EventSource) return;
  const es = (S.es = new EventSource("/api/stream?token=" + encodeURIComponent(S.token)));
  let keys = new Set(), t = null, fails = 0;
  es.addEventListener("hello", () => { fails = 0; S.rtLive = true; rtBadge(); pollUnread(); S.onRt?.(new Set(["msg"])); });
  es.addEventListener("change", (e) => {
    try { JSON.parse(e.data).keys.forEach((k) => keys.add(k)); } catch { return; }
    clearTimeout(t);
    t = setTimeout(() => { // gom các thay đổi liên tiếp trong 200 ms thành một lần làm mới
      const k = keys; keys = new Set();
      pollUnread();
      try { S.onRt?.(k); } catch (err) { console.error(err); }
      try { if (typeof callsOnRt === "function") callsOnRt(k); } catch (err) { console.error(err); }
    }, 200);
  });
  es.onerror = () => {
    S.rtLive = false; rtBadge();
    if (++fails > 5 && es.readyState === EventSource.CLOSED) setTimeout(() => S.token && S.es === es && rtConnect(), 15000);
  };
}
document.addEventListener("visibilitychange", () => { if (!document.hidden && S.token && S.me && (!S.es || S.es.readyState === EventSource.CLOSED)) rtConnect(); });
window.addEventListener("hashchange", route);
/* ------------------------------------------------------------ theme (sáng / tối) */
const THEME_KEY = "sf_theme";
const themePref = () => { try { return localStorage.getItem(THEME_KEY) || "light"; } catch { return "light"; } };
const darkMQ = window.matchMedia("(prefers-color-scheme: dark)");
function applyTheme(pref = themePref()) {
  const dark = pref === "dark" || (pref === "auto" && darkMQ.matches);
  document.documentElement.dataset.theme = dark ? "dark" : "light";
  const b = $("#themeBtn");
  if (b) { b.innerHTML = icon(dark ? "sun" : "moon"); b.title = dark ? "Chuyển sang giao diện sáng" : "Chuyển sang giao diện tối"; }
}
function setTheme(pref) { try { localStorage.setItem(THEME_KEY, pref); } catch {} applyTheme(pref); }
darkMQ.addEventListener?.("change", () => themePref() === "auto" && applyTheme());
$("#themeBtn")?.addEventListener("click", () => { setTheme(document.documentElement.dataset.theme === "dark" ? "light" : "dark"); if (location.hash.startsWith("#/settings")) viewSettings(); });
applyTheme();
$$(".cp-year").forEach((el) => (el.textContent = new Date().getFullYear()));

function route() {
  clearTimers();
  if (!S.me) return;
  const [r, qs] = (location.hash.replace("#/", "") || "home").split("?");
  const [title, fn] = ROUTES[r] || ROUTES.home;
  $$("#nav a").forEach((a) => a.classList.toggle("active", a.dataset.r === r));
  $("#crumb").textContent = title;
  const view = $("#view");
  view.style.padding = r === "inbox" || r === "internal" ? "0" : "";
  view.classList.toggle("full", r === "inbox" || r === "internal");
  closeNav();
  view.classList.remove("enter"); void view.offsetWidth; view.classList.add("enter");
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
const contactCell = (r) => `<div>${telLink(r.phone)}</div><small class="muted">${esc(r.email || "")}</small>`;
const ownerCell = (r) => (r.owner_name ? `<div class="cell-main">${avatar(r.owner_name, null, "sm")}<span>${esc(r.owner_name)}</span></div>` : '<span class="muted">—</span>');

const ENT = {
  lead: {
    title: "Khách tiềm năng", plural: "leads", sub: "Khách hàng tiềm năng từ mọi kênh",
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
      ["Khách tiềm năng", (r) => nameCell(r, r.company)],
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
      { k: "tags", label: "Thẻ", ph: "Bán lẻ, Đại lý, ..." },
      { k: "vip", label: "Khách VIP (ưu tiên phân bổ & phản hồi)", type: "select", options: { false: "Không", true: "Có" } },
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
    const importCsv = async (file, e) => {
      const fd = new FormData(); fd.append("file", file);
      try { const r = await api("POST", `/import/${type}`, fd, true); toast(`Đã nhập ${r.imported} dòng${r.errors.length ? ` · ${r.errors.length} lỗi` : ""}`); load(); } catch (err) { fail(err); }
    };
    $("#imp").onchange = async (e) => { const f = e.target.files[0]; e.target.value = ""; if (f) importCsv(f); };
    dropZone($(".table-card", v), (fs) => importCsv(fs[0]), { label: `Thả tệp CSV để nhập ${E.title.toLowerCase()}`, accept: (f) => /\.csv$/i.test(f.name) });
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
    customer: [["Loại", LABELS.kind[d.kind]], ["Khách VIP", d.vip ? "Có" : "Không"], ["Điện thoại", d.phone], ["Email", d.email], ["Công ty", d.company], ["Địa chỉ", d.address], ["Nguồn", d.source], ["Thẻ", d.tags], ["Phụ trách", d.owner_name], ["Ghi chú", d.note]],
    deal: [["Khách hàng", d.customer_name], ["Giá trị", money(d.value)], ["Ngày chốt", fmtDate(d.close_date)], ["Phụ trách", d.owner_name], ["Ghi chú", d.note]],
  }[type];
  const status = type === "lead" ? pill(d.status, LABELS.status[d.status]) : type === "deal" ? pill(d.stage, LABELS.stage[d.stage]) : "";
  const aiOn = S.me.ai_enabled;
  const convs = d.conversations || [];
  const c = openModal(`
    <div class="m-head">${avatar(d.name || d.title, null, "lg")}
      <div style="margin-right:auto;min-width:0"><div class="muted" style="font-size:12px;font-weight:500">${LABELS.rtype[type]}</div><h2 style="margin:0">${d.vip ? '<span class="vip" title="Khách VIP">★</span>' : ""}${esc(d.name || d.title)}</h2></div>
      ${status}
      ${d.email && ["customer", "lead"].includes(type) ? `<button class="btn" id="dMail">${icon("mail", "sm")}Gửi email</button>` : ""}
      ${d.phone && ["customer", "lead"].includes(type) ? `<button class="btn" data-tel="${esc(d.phone)}" data-rt="${type}" data-rid="${id}">${icon("phone", "sm")}Gọi</button>` : ""}
      <button class="btn" id="dEdit">${icon("edit", "sm")}Sửa</button><button class="btn danger" id="dDel">${icon("trash", "sm")}</button><button class="icon-btn" data-close>${icon("x")}</button></div>
    <div class="detail">
      <div class="stack">
        <div class="card"><div class="card-h"><h2>Thông tin</h2></div><div class="card-b"><dl class="kv" style="margin:0">${info.map(([k, v]) => `<dt>${k}</dt><dd>${k === "Điện thoại" && v ? `<a href="tel:${esc(v)}" class="tel" data-tel="${esc(v)}" data-rt="${type}" data-rid="${id}" title="Bấm để gọi">${esc(v)}</a>` : esc(v) || '<span class="muted">—</span>'}</dd>`).join("")}</dl></div></div>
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
        ${["customer", "lead"].includes(type) ? `<div class="card" id="omniHist"><div class="card-b muted">Đang tải lịch sử đa kênh...</div></div>` : ""}
        <div class="card"><div class="card-h"><h2>Ghi chú & hoạt động</h2></div><div class="card-b">
          <form id="actForm" style="display:grid;gap:8px;margin-bottom:18px">
            <div class="seg" id="actKind">${["note", "call", "email", "meeting"].map((k, i) => `<button type="button" data-k="${k}" class="${i ? "" : "on"}">${icon(ACT_STYLE[k][0], "sm")}${LABELS.act[k]}</button>`).join("")}</div>
            <div style="display:flex;gap:8px"><input name="content" placeholder="Ghi lại nội dung trao đổi..." required><button class="btn primary">Lưu</button></div></form>
          <div class="timeline">${d.activities.map((a) => { const [ic, cl] = ACT_STYLE[a.kind] || ACT_STYLE.note; return `<div class="act"><div class="ic ${cl}">${icon(ic, "sm")}</div><div style="min-width:0"><div class="h"><b style="color:var(--text-2)">${esc(a.user_name || "Hệ thống")}</b> · ${LABELS.act[a.kind]} · ${fmtTime(a.created_at)}</div><div class="c">${esc(a.content)}</div></div></div>`; }).join("") || '<p class="muted">Chưa có tương tác</p>'}</div>
        </div></div>
      </div>
    </div>`, true);
  loadHistoryInto(type, id, $("#omniHist", c));
  $("#dMail", c)?.addEventListener("click", () => composeEmail({ to: d.email, name: d.name, [type + "_id"]: id }, () => refresh()));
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
  const grid = [0, 0.25, 0.5, 0.75, 1].map((f) => `<line x1="${P.l}" x2="${W - P.r}" y1="${y(max * f)}" y2="${y(max * f)}" style="stroke:var(--line-2)"/><text x="${P.l - 8}" y="${y(max * f) + 4}" text-anchor="end" font-size="11" style="fill:var(--muted)">${short(max * f)}</text>`).join("");
  return `<svg viewBox="0 0 ${W} ${H}" style="width:100%;height:auto"><defs><linearGradient id="ag" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#4f46e5" stop-opacity=".25"/><stop offset="1" stop-color="#4f46e5" stop-opacity="0"/></linearGradient></defs>
    ${grid}<path d="${line} L${x(points.length - 1)},${y(0)} L${x(0)},${y(0)} Z" fill="url(#ag)"/><path d="${line}" fill="none" style="stroke:var(--primary)" stroke-width="2.5" stroke-linejoin="round"/>
    ${points.map((p, i) => `<circle cx="${x(i)}" cy="${y(p.value)}" r="4" style="fill:var(--surface);stroke:var(--primary)" stroke-width="2"><title>${p.month}: ${money(p.value)}</title></circle><text x="${x(i)}" y="${H - 8}" text-anchor="middle" font-size="11" style="fill:var(--muted)">${p.month}</text>`).join("")}</svg>`;
}
function donut(obj, labels) {
  const entries = Object.entries(obj).sort((a, b) => b[1] - a[1]);
  const total = entries.reduce((s, [, v]) => s + v, 0);
  if (!total) return '<div class="empty">Chưa có dữ liệu</div>';
  let acc = 0;
  const stops = entries.map(([, v], i) => { const a = acc; acc += (v / total) * 360; return `${PALETTE[i % PALETTE.length]} ${a}deg ${acc}deg`; }).join(",");
  return `<div class="donut-wrap"><div class="donut" style="background:conic-gradient(${stops})"><span><div><b>${total}</b>khách</div></span></div>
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
    <a class="btn" href="#/inbox">${icon("inbox", "sm")}Hộp thư</a><a class="btn primary" href="#/leads">${icon("plus", "sm")}Thêm khách tiềm năng</a></div>
  <div class="grid kpis">
    ${kpi("coin", "c-green", "Doanh số tháng này", short(d.won_month) + (d.won_month >= 1e6 ? "" : " ₫"), `Tỉ lệ thắng ${d.win_rate}%`)}
    ${kpi("briefcase", "c-indigo", "Giá trị cơ hội đang mở", short(d.open_pipeline), `${d.open_deals} cơ hội`)}
    ${kpi("target", "c-amber", "Khách tiềm năng mới tháng này", d.new_leads_month, `Tổng ${d.leads} khách tiềm năng`)}
    ${kpi("users", "c-sky", "Khách hàng", d.customers)}
    ${kpi("clock", d.overdue_tasks ? "c-red" : "c-violet", "Việc quá hạn", d.overdue_tasks, d.overdue_tasks ? "Cần xử lý ngay" : "Tuyệt vời!")}
  </div>
  <div class="grid dash" style="margin-top:16px">
    <div class="card span-2"><div class="card-h"><h2>Doanh số 6 tháng</h2><span class="sub">Cơ hội thành công</span></div><div class="card-b">${areaChart(d.revenue)}</div></div>
    <div class="card"><div class="card-h"><h2>Khách tiềm năng theo nguồn</h2></div><div class="card-b">${donut(d.lead_source)}</div></div>
    <div class="card span-2"><div class="card-h"><h2>Cơ hội theo giai đoạn</h2></div><div class="card-b">
      ${Object.entries(LABELS.stage).map(([k, l]) => { const s = d.by_stage[k] || { count: 0, value: 0 }; return `<div class="funnel-row"><span class="t2">${l}</span><div class="bar"><i style="width:${Math.max(4, (100 * s.value) / stageMax)}%;background:${STAGE_COLOR[k]}">${s.count}</i></div><span class="v">${short(s.value)}</span></div>`; }).join("")}
    </div></div>
    <div class="card"><div class="card-h"><h2>Top nhân viên</h2><span class="sub">Doanh số</span></div><div class="card-b">
      ${d.top_sales.map((s, i) => `<div class="list-row"><b style="width:18px;color:var(--muted)">${i + 1}</b>${avatar(s.name, null, "sm")}<div class="grow">${esc(s.name)}</div><b>${short(s.value)}</b></div>`).join("") || '<div class="empty">Chưa có dữ liệu</div>'}</div></div>
    <div class="card"><div class="card-h"><h2>Khách tiềm năng theo trạng thái</h2></div><div class="card-b">${donut(d.lead_status, LABELS.status)}</div></div>
    <div class="card"><div class="card-h"><h2>Việc cần làm 7 ngày tới</h2><a class="sub" href="#/tasks">Xem tất cả</a></div><div class="card-b">
      ${d.upcoming_tasks.map((t) => `<div class="list-row"><span class="ic" style="color:var(--muted)">${icon("check", "sm")}</span><div class="grow">${esc(t.title)}</div>${pill(t.priority, LABELS.priority[t.priority])}<small class="muted">${fmtDate(t.due_date)}</small></div>`).join("") || '<div class="empty">Không có việc sắp tới</div>'}</div></div>
    <div class="card"><div class="card-h"><h2>Hoạt động gần đây</h2></div><div class="card-b timeline" style="max-height:340px">
      ${d.recent_activities.map((a) => { const [ic, cl] = ACT_STYLE[a.kind] || ACT_STYLE.note; return `<div class="act"><div class="ic ${cl}">${icon(ic, "sm")}</div><div style="min-width:0"><div class="h">${LABELS.rtype[a.related_type]} #${a.related_id} · ${ago(a.created_at)}</div><div class="c">${esc(a.content)}</div></div></div>`; }).join("") || '<div class="empty">Chưa có hoạt động</div>'}</div></div>
  </div>`;
}

/* ------------------------------------------------------------ inbox */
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
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Bình luận Fanpage</h1><p>Bài đăng của Trang tự hiện ở đây. ${lead ? "Phân bổ bài viết hoặc từng bình luận cho nhân viên" : "Trả lời các bình luận được giao cho bạn"} — trả lời sẽ đăng lên Facebook dưới tên Trang.</p></div>
      <div class="seg" id="ptab"><button data-t="posts">${icon("post", "sm")}Bài viết</button><button data-t="queue">${icon("inbox", "sm")}${lead ? "Bình luận cần xử lý" : "Bình luận của tôi"}</button></div>
      ${lead ? `<button class="btn" id="syncFb">${icon("refresh", "sm")}Đồng bộ từ Facebook</button>` : ""}</div>
    <div id="pbody"></div>`;
  $$("#ptab button").forEach((b) => { b.classList.toggle("on", b.dataset.t === st.tab); b.onclick = () => { st.tab = b.dataset.t; history.replaceState(null, "", "#/posts"); viewPosts(new URLSearchParams()); }; });
  fbpMountBar(() => viewPosts(new URLSearchParams(st.tab === "queue" ? "tab=queue" : "")));
  $("#syncFb")?.addEventListener("click", (e) => busy(e.currentTarget, async () => {
    const r = await api("POST", "/fb/sync" + (fbpQ() ? "?" + fbpQ() : ""));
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
    posts = await api("GET", "/fb/posts?" + new URLSearchParams({ filter: st.filter, q: st.q, page: fbpSel() })).catch((e) => (fail(e), posts));
    $("#plist").innerHTML = posts.length ? posts.map((p) => `<div class="pitem ${p.id === st.active ? "on" : ""}" data-id="${p.id}">
        <div class="pthumb-w">${p.picture ? `<img src="${esc(p.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : `<div class="pthumb">${icon("post")}</div>`}${p.media_type === "video" ? '<span class="pvid-badge">▶</span>' : ""}</div>
        <div class="grow"><div class="ptext">${esc(p.message || "(Bài viết không có nội dung chữ)")}</div>
        <div class="pmeta">${fbpChip(p.page_id)}<span>${fmtTime(p.created_time)}</span><span>${icon("inbox", "sm")}${p.comments || 0}</span>
        ${p.pending ? `<span class="pend">${p.pending} chờ trả lời</span>` : ""}${p.owner_name ? `<span>${icon("users", "sm")}${esc(p.owner_name)}</span>` : lead ? '<span class="muted">Chưa phân bổ</span>' : ""}</div></div></div>`).join("")
      : `<div class="empty"><div class="ic">${icon("post", "lg")}</div>${st.q || st.filter ? "Không có bài viết phù hợp" : lead ? "Chưa có bài viết nào." : "Chưa có bài viết nào được giao cho bạn."}
         ${lead && !st.q && !st.filter ? '<div style="margin-top:6px;font-size:12px">Bài đăng mới của Trang sẽ tự hiện (cần đăng ký webhook trường <b>feed</b>). Bấm <b>Đồng bộ từ Facebook</b> để lấy các bài đã đăng.</div>' : ""}</div>`;
    $$(".pitem").forEach((el) => (el.onclick = () => { st.active = +el.dataset.id; $$(".pitem").forEach((x) => x.classList.toggle("on", x === el)); openPost(); }));
    if (!st.active && posts.length && innerWidth > 1000) { st.active = posts[0].id; $(".pitem").classList.add("on"); openPost(); }
  };
  async function openPost(soft) {
    const box = $("#pdetail");
    if (!st.active) { box.innerHTML = `<div class="empty">${icon("post", "lg")}<div>Chọn một bài viết để xem bình luận</div></div>`; return; }
    let p;
    try { p = await api("GET", `/fb/posts/${st.active}`); } catch (e) { if (soft) return; st.active = null; box.innerHTML = ""; return fail(e); }
    if (p.id !== st.active) return;
    const tops = p.comments.filter((c) => !c.parent_fb_id);
    const kids = (c) => p.comments.filter((x) => x.parent_fb_id === c.fb_id);
    const orphans = p.comments.filter((c) => c.parent_fb_id && !p.comments.some((x) => x.fb_id === c.parent_fb_id));
    const thread = [...tops, ...orphans].map((c) => commentHtml(c, kids(c))).join("") || '<div class="empty">Bài viết chưa có bình luận</div>';
    const counts = `<b>${p.comments_count ?? p.comments.filter((c) => !c.is_page).length}</b> bình luận · <b style="color:var(--warn)">${p.pending || 0}</b> chờ trả lời${lead ? ` · <b>${p.unassigned || 0}</b> chưa giao` : ""}`;
    // làm mới nhẹ: chỉ vẽ lại luồng bình luận (giữ video đang phát, vị trí cuộn); bỏ qua khi đang gõ trả lời
    if (soft && +box.dataset.pid === p.id) {
      if ($(".rbox form", box)) return;
      const th = $(".cthread", box);
      if ($("#pCounts", box)) $("#pCounts", box).innerHTML = counts;
      if (th && th._html !== thread) { th.innerHTML = thread; th._html = thread; bindComments(th, p.comments, () => { openPost(true); loadList(); }); }
      return;
    }
    box.dataset.pid = p.id;
    const media = p.media_type === "video"
      ? `<div class="post-video" id="pVid">${p.picture ? `<img src="${esc(p.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : ""}<button type="button" class="pv-play" title="Phát video">▶</button><span class="pv-tag">${icon("play", "sm")}Video</span></div>`
      : p.picture ? `<img class="post-img" src="${esc(p.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : "";
    box.innerHTML = `<div class="post-head">
        <div class="post-meta">${avatar("Fanpage", null, "sm")}<div style="flex:1"><b>Fanpage</b><div class="muted" style="font-size:12px">${fmtTime(p.created_time)}</div></div>
          ${p.permalink_url || p.permalink ? `<a class="btn sm ghost" href="${esc(p.permalink)}" target="_blank" rel="noopener">${icon("link", "sm")}Xem trên Facebook</a>` : ""}</div>
        <div class="post-body">${esc(p.message || "")}</div>${media}
        <div class="post-assign"><div id="pCounts">${counts}</div>
          ${lead ? `<label>Nhân viên phụ trách bài viết ${userSelect(p.owner_id, 'id="pOwner"', "— Chưa phân bổ —")}</label>` : p.owner_name ? `<span class="muted">Phụ trách: <b>${esc(p.owner_name)}</b></span>` : ""}</div></div>
      <div class="cthread">${thread}</div>`;
    $(".cthread", box)._html = thread;
    $("#pOwner")?.addEventListener("change", async (e) => {
      const r = await api("PATCH", `/fb/posts/${p.id}`, { assignee_id: e.target.value ? +e.target.value : null }).catch(fail);
      if (r) toast(e.target.value ? `Đã phân bổ bài viết${r.assigned_comments ? ` và ${r.assigned_comments} bình luận chờ` : ""}` : "Đã bỏ phân bổ");
      openPost(); loadList(); pollUnread();
    });
    $("#pVid")?.addEventListener("click", async (e) => {
      const w = e.currentTarget;
      if (w.querySelector("video")) return;
      w.classList.add("loading");
      try {
        const v = await api("GET", `/fb/posts/${p.id}/video`);
        w.innerHTML = `<video src="${esc(v.source)}" ${v.picture ? `poster="${esc(v.picture)}"` : ""} controls autoplay playsinline preload="metadata"></video>`;
      } catch (err) { w.classList.remove("loading"); fail(err); }
    });
    bindComments($(".cthread", box), p.comments, () => { openPost(true); loadList(); });
    if (openPost.rx !== p.id) { openPost.rx = p.id; api("POST", `/fb/posts/${p.id}/reactions`).then((r) => { if (r.changed && st.active === p.id) openPost(true); }).catch(() => {}); }
  }
  let qt;
  $("#pq").oninput = (e) => { clearTimeout(qt); qt = setTimeout(() => { st.q = e.target.value; loadList(); }, 250); };
  $("#pf").onchange = (e) => { st.filter = e.target.value; loadList(); };
  await loadList();
  if (st.active) openPost(); else $("#pdetail").innerHTML = `<div class="empty">${icon("post", "lg")}<div>Chọn một bài viết để xem bình luận</div></div>`;
  S.onRt = (k) => { if (k.has("fb")) { loadList(); if (st.active) openPost(true); } };
  // mỗi 10 giây: lấy bài & bình luận mới từ Facebook, vẽ lại danh sách + luồng bình luận; ~30 giây lấy lại cảm xúc
  let tick = 0;
  S.timers.push(setInterval(async () => {
    if (document.hidden || !$("#plist")) return;
    tick++;
    await api("POST", "/fb/poll").catch(() => null);
    loadList();
    if (st.active) {
      await api("POST", `/fb/posts/${st.active}/reactions?force=1`).catch(() => null); // 10 giây: lấy lại thích / tim của bình luận bài đang mở
      openPost(true);
    }
  }, 10000));
}

const FB_RX = { LIKE: "👍", LOVE: "❤️", CARE: "🥰", HAHA: "😆", WOW: "😮", SAD: "😢", ANGRY: "😡" };
const FB_RX_LB = { LIKE: "Thích", LOVE: "Yêu thích", CARE: "Thương thương", HAHA: "Haha", WOW: "Wow", SAD: "Buồn", ANGRY: "Phẫn nộ" };
const FB_STICKERS = ["like", "heart", "heart-eyes", "love", "smile", "joy", "rofl", "kiss", "thanks", "clap", "party", "celebrate", "fire", "hundred", "deal", "ok", "wow", "star-eyes", "cool", "sad", "hug", "strong", "done", "gift", "flowers", "star", "call", "cart"];
const FB_EMOJI = ["😊", "😍", "🥰", "😂", "👍", "❤️", "🙏", "🎉", "🔥", "💯", "👏", "😘", "🤗", "😉", "😎", "🌹", "🎁", "✅", "📞", "💪"];
function fbReactions(x) {
  const r = x.reactions || {};
  const types = Object.entries(r).sort((a, b) => b[1] - a[1]);
  if (!x.reaction_total) return "";
  const tip = types.map(([t, n]) => `${FB_RX_LB[t] || t}: ${n}`).join(" · ") + (x.page_reaction ? " · Trang đã thích" : "");
  return `<span class="crx" title="${esc(tip)}">${types.slice(0, 3).map(([t]) => `<i>${FB_RX[t] || "👍"}</i>`).join("")}<b>${x.reaction_total}</b></span>`;
}
function fbAttachment(x) {
  if (!x.attachment) return "";
  const u = esc(x.attachment);
  if (x.attachment_type === "video") return /^\/files\//.test(x.attachment) ? `<video class="catt-v" src="${u}" controls preload="metadata"></video>` : `<a class="catt-link" href="${u}" target="_blank" rel="noopener">${icon("play", "sm")}Xem video</a>`;
  return `<a class="catt ${x.attachment_type === "sticker" ? "stk" : ""}" href="${u}" target="_blank" rel="noopener"><img src="${u}" alt="" referrerpolicy="no-referrer" onerror="this.replaceWith('[Đính kèm]')"></a>`;
}
function commentHtml(c, replies = [], withPost) {
  const lead = isManager();
  const can = (x) => lead || x.assignee_id === S.me.id || !x.assignee_id;
  const one = (x, child) => {
    const msg = x.attachment_type === "video" ? (x.message || "").replace(/\s*https?:\/\/\S+\/files\/\S+\s*$/, "") : x.message;
    const onlyAtt = !msg && x.attachment && ["sticker", "animated_image", "photo"].includes(x.attachment_type);
    const likeable = x.status !== "removed" && !String(x.fb_id).startsWith("local-") && (x.is_page || can(x));
    return `<div class="cmt ${x.is_page ? "page" : ""} ${child ? "child" : ""} ${x.status === "new" && !x.is_page ? "pending" : ""}" data-id="${x.id}">
    ${avatar(x.is_page ? "Fanpage" : x.from_name, null, "sm")}
    <div class="grow"><div class="cbub-wrap"><div class="cbub ${onlyAtt ? "bare" : ""}"><b>${esc(x.is_page ? "Trang" + (x.replied_by_name ? " · " + x.replied_by_name : "") : x.from_name)}</b>${msg ? `<div class="ctext">${esc(msg)}</div>` : ""}${fbAttachment(x)}</div>${fbReactions(x)}</div>
      <div class="cmeta"><span>${fmtTime(x.created_time)}</span>
      ${likeable ? `<a data-a="like" class="clike ${x.page_reaction === "LIKE" ? "on" : ""}" title="${x.page_reaction === "LIKE" ? "Bỏ thích (dưới tên Trang)" : "Thích dưới tên Trang — Facebook chỉ cho Trang thả Thích qua API, không thả được tim / cảm xúc khác"}">${x.page_reaction === "LIKE" ? "👍 Đã thích" : "Thích"}</a>` : ""}
      ${x.is_page ? "" : `${pill(CSTAT_PILL[x.status] || "low", LABELS.cstatus[x.status] || x.status)}
        ${lead ? userSelect(x.assignee_id, `class="cassign" data-id="${x.id}"`) : x.assignee_name ? `<span>${icon("users", "sm")}${esc(x.assignee_name)}</span>` : ""}
        ${x.status !== "removed" && can(x) ? `<a data-a="reply">Trả lời</a><a data-a="private">Nhắn riêng</a>
          ${x.lead_id ? `<a data-a="openlead">Xem khách tiềm năng</a>` : `<a data-a="lead">Tạo khách tiềm năng</a>`}
          ${x.status === "hidden" ? '<a data-a="unhide">Bỏ ẩn</a>' : '<a data-a="hide">Ẩn</a>'}
          ${x.status === "new" ? '<a data-a="done">Đánh dấu xong</a>' : x.status === "done" ? '<a data-a="reopen">Mở lại</a>' : ""}` : ""}`}
      ${fbLink(x.fb_id) ? `<a href="${fbLink(x.fb_id)}" target="_blank" rel="noopener" class="muted">Facebook</a>` : ""}</div>
      <div class="rbox"></div></div></div>`;
  };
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
        <div class="rpend hidden"></div>
        <div class="rpanel hidden" data-panel="emoji">${FB_EMOJI.map((e) => `<button type="button" class="remo" data-emo="${e}">${e}</button>`).join("")}</div>
        <div class="rpanel stk hidden" data-panel="sticker">${FB_STICKERS.map((n) => `<button type="button" class="rstk" data-stk="${n}" title="Gửi sticker"><img src="/stickers/${n}.png" alt="${n}" loading="lazy"></button>`).join("")}</div>
        <div class="row">${priv ? "" : `<button type="button" class="ricon" data-p="emoji" title="Biểu tượng cảm xúc">😊</button><button type="button" class="ricon" data-p="sticker" title="Sticker — bấm để gửi ngay">${icon("star", "sm")}</button>
          <button type="button" class="ricon" data-up title="Ảnh, GIF hoặc video — bấm chọn, kéo thả vào ô trả lời hoặc Ctrl+V để dán ảnh">${icon("clip", "sm")}</button><input type="file" accept="image/*,video/*" hidden data-file>
          <button type="button" class="btn sm ai" data-ai ${S.me.ai_enabled ? "" : 'disabled title="Chưa bật AI"'}>${icon("sparkles", "sm")}Gợi ý</button>`}<span style="flex:1"></span>
        <button type="button" class="btn sm ghost" data-x>Hủy</button><button class="btn sm primary">${icon("send", "sm")}${priv ? "Gửi tin nhắn" : "Trả lời"}</button></div></form>`;
      const ta = $("textarea", rb); ta.focus();
      let upl = null; // tệp đã tải lên chờ gửi
      const pend = $(".rpend", rb);
      const drawUp = () => {
        pend.classList.toggle("hidden", !upl);
        if (!upl) { pend.innerHTML = ""; return; }
        pend.innerHTML = `<div class="rchip ${upl.status}">${upl.kind === "image" && upl.url ? `<img src="${esc(upl.url)}" alt="">` : upl.kind === "video" ? `<span class="fext">${icon("play", "sm")}</span>` : ""}<div><b>${esc(upl.name)}</b><small>${upl.status === "up" ? "Đang tải lên…" : upl.status === "err" ? esc(upl.error) : upl.kind === "video" ? "Video — Facebook không nhận video trong bình luận qua API, sẽ gửi dạng liên kết xem video" : upl.mime === "image/gif" ? "Ảnh động GIF" : "Ảnh"}</small></div><button type="button" data-rm title="Bỏ">${icon("x", "sm")}</button></div>`;
        $("[data-rm]", pend).onclick = () => { upl = null; drawUp(); };
      };
      const sendReply = async (extra, btn) => busy(btn, async () => {
        await api("POST", `/fb/comments/${c.id}/reply`, { text: ta.value.trim(), ...extra });
        toast("Đã đăng trả lời lên Facebook"); refresh(); pollUnread();
      });
      $$("[data-p]", rb).forEach((b) => (b.onclick = () => { const name = b.dataset.p; $$(".rpanel", rb).forEach((x) => x.classList.toggle("hidden", x.dataset.panel !== name || !x.classList.contains("hidden"))); }));
      $$("[data-emo]", rb).forEach((b) => (b.onclick = () => { const i = ta.selectionStart ?? ta.value.length; ta.value = ta.value.slice(0, i) + b.dataset.emo + ta.value.slice(ta.selectionEnd ?? i); ta.focus(); ta.selectionStart = ta.selectionEnd = i + b.dataset.emo.length; }));
      $$("[data-stk]", rb).forEach((b) => (b.onclick = () => sendReply({ sticker: b.dataset.stk }, b)));
      $("[data-up]", rb)?.addEventListener("click", () => $("[data-file]", rb).click());
      const takeFile = async (f) => {
        if (!f) return;
        upl = { name: f.name, kind: f.type.startsWith("video/") ? "video" : "image", mime: f.type, status: "up" }; drawUp();
        try { const fd = new FormData(); fd.append("file", f, f.name); const r = await api("POST", "/uploads?scope=facebook", fd, true); Object.assign(upl, { id: r.id, url: r.url, kind: r.kind, status: "ok" }); }
        catch (err) { upl.status = "err"; upl.error = err.message; }
        drawUp();
      };
      $("[data-file]", rb)?.addEventListener("change", (e2) => { const f = e2.target.files[0]; e2.target.value = ""; takeFile(f); });
      dropZone(rb, (fs) => takeFile(fs[0]), { label: "Thả ảnh / GIF / video để trả lời bằng tệp này", accept: (f) => /^(image|video)\//.test(f.type), enabled: () => !priv && !!$("form", rb) });
      ta.onkeydown = (ev) => { if (ev.key === "Enter" && !ev.shiftKey) { ev.preventDefault(); $("form", rb).requestSubmit(); } };
      $("[data-x]", rb).onclick = () => (rb.innerHTML = "");
      $("[data-ai]", rb)?.addEventListener("click", (ev) => busy(ev.currentTarget, async () => { ta.value = (await api("POST", `/fb/comments/${c.id}/suggest`)).text; ta.focus(); }));
      $("form", rb).onsubmit = (ev) => { ev.preventDefault(); const text = ta.value.trim();
        if (!priv && upl) { if (upl.status !== "ok") return toast(upl.status === "up" ? "Đợi tải tệp lên xong" : "Tệp lỗi — bỏ tệp rồi thử lại", true); return sendReply({ upload_id: upl.id }, ev.submitter || $("button.primary", rb)); }
        if (!text) return;
        busy(ev.submitter || $("button.primary", rb), async () => {
          const r = await api("POST", `/fb/comments/${c.id}/${priv ? "private-reply" : "reply"}`, { text });
          toast(priv ? "Đã gửi tin nhắn riêng — hội thoại nằm trong Hộp thư" : "Đã đăng trả lời lên Facebook");
          if (priv && r.conversation_id) setTimeout(() => (location.hash = `#/inbox?c=${r.conversation_id}`), 600); else refresh();
          pollUnread();
        }); };
      return;
    }
    try {
      if (act === "like") { const on = c.page_reaction !== "LIKE"; await api("POST", `/fb/comments/${c.id}/like`, { like: on }); toast(on ? "Trang đã thích bình luận" : "Đã bỏ thích"); return refresh(); }
      if (act === "lead") { const r = await api("POST", `/fb/comments/${c.id}/lead`); toast("Đã tạo khách tiềm năng"); return openDetail("lead", r.lead_id, refresh); }
      if (act === "openlead") return openDetail("lead", c.lead_id, refresh);
      if (act === "hide" || act === "unhide") { await api("POST", `/fb/comments/${c.id}/hide?hidden=${act === "hide"}`); toast(act === "hide" ? "Đã ẩn bình luận trên Facebook" : "Đã bỏ ẩn"); }
      if (act === "done" || act === "reopen") await api("PATCH", `/fb/comments/${c.id}`, { status: act === "done" ? "done" : "new" });
      refresh(); pollUnread();
    } catch (err) { fail(err); }
  }));
}

async function drawQueue() {
  const st = viewPosts.st, lead = isManager();
  const qs = (st.q2 ||= { q: "", sort: "old", group: false, sel: null });
  const scopes = lead ? { pending: "Chờ trả lời", unassigned: "Chưa giao", mine: "Giao cho tôi", all: "Tất cả" } : { pending: "Chờ trả lời", all: "Tất cả" };
  if (!scopes[st.scope]) st.scope = "pending";
  const SLA_MIN = 15;
  const body = $("#pbody");
  body.innerHTML = `<div class="qw">
    <div class="qw-l card">
      <div class="qw-bar"><div class="seg" id="qscope">${Object.entries(scopes).map(([k, l]) => `<button data-s="${k}" class="${k === st.scope ? "on" : ""}">${l}</button>`).join("")}</div><span class="muted" id="qcnt"></span></div>
      <div class="qw-tools"><div class="search">${icon("search", "sm")}<input id="qsearch" placeholder="Tìm khách, nội dung, bài viết…" value="${esc(qs.q)}"></div>
        <select id="qsort" title="Sắp xếp">${opts({ old: "Cũ nhất trước", new: "Mới nhất trước" }, qs.sort)}</select>
        <button class="btn sm ${qs.group ? "on" : ""}" id="qgroup" title="Gom các bình luận theo bài viết">${icon("post", "sm")}Theo bài</button></div>
      <div class="qw-sum" id="qsum"></div>
      ${lead ? `<div class="qw-bulk"><label class="qw-all"><input type="checkbox" id="qall">Chọn tất cả</label><span class="muted" id="qsel"></span><span style="flex:1"></span>${userSelect(null, 'id="qto"', "— Giao cho... —")}<button class="btn sm" id="qassign" disabled>Giao</button>
        <button class="btn sm primary" id="qdist" title="Chia đều các bình luận chưa giao cho nhân viên đang ít việc nhất">${icon("users", "sm")}Chia đều</button></div>` : ""}
      <div id="qlist" class="qw-list"></div></div>
    <div class="qw-r" id="qmain"><div class="qw-empty">${icon("inbox", "lg")}<b>Chọn một bình luận để xử lý</b><span>Bài viết, cả chuỗi trả lời, hồ sơ và lịch sử bình luận của khách sẽ hiện ở đây. Dùng phím ↑ ↓ để chuyển nhanh.</span></div></div></div>`;

  let items = [];
  const waitMin = (c) => (Date.now() - parseDt(c.created_time).getTime()) / 60000;
  const waitCls = (c) => (c.status !== "new" ? "" : waitMin(c) > SLA_MIN ? "bad" : waitMin(c) > 5 ? "warn" : "ok");
  const shown = () => {
    const q = qs.q.trim().toLowerCase();
    let l = items.filter((c) => !q || `${c.from_name || ""} ${c.message || ""} ${c.post?.message || ""}`.toLowerCase().includes(q));
    const t = (c) => parseDt(c.created_time).getTime();
    l.sort((a, b) => (qs.group ? (a.post?.id || 0) - (b.post?.id || 0) : 0) || (qs.sort === "old" ? t(a) - t(b) : t(b) - t(a)));
    return l;
  };
  const item = (c) => {
    const msg = c.attachment_type === "video" ? (c.message || "").replace(/\s*https?:\/\/\S+\/files\/\S+\s*$/, "") : c.message;
    return `<div class="qi ${c.id === qs.sel ? "on" : ""} ${c.status === "new" ? "pend" : ""}" data-id="${c.id}">
      ${lead ? `<input type="checkbox" class="qchk" value="${c.id}" title="Chọn để giao việc">` : ""}${avatar(c.from_name, null, "sm")}
      <div class="qi-b"><div class="qi-t"><b>${esc(c.from_name || "Khách")}</b>${c.attachment_type ? `<span title="Có đính kèm">${icon("clip", "sm")}</span>` : ""}${c.lead_id ? `<span class="qi-lead" title="Đã là khách tiềm năng">★</span>` : ""}
          <span class="qi-time ${waitCls(c)}" title="${esc(fmtTime(c.created_time))}">${c.status === "new" ? "chờ " + dur(waitMin(c) * 60) : ago(c.created_time)}</span></div>
        <div class="qi-m">${esc(msg || (c.attachment_type ? "[" + ({ photo: "Ảnh", sticker: "Sticker", animated_image: "Ảnh động", video: "Video" }[c.attachment_type] || "Đính kèm") + "]" : ""))}</div>
        <div class="qi-s">${qs.group ? "" : `<span class="qi-post" title="${esc(c.post?.message || "")}">${c.post?.picture ? `<img src="${esc(c.post.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : icon("post", "sm")}<span>${esc((c.post?.message || "Bài viết").slice(0, 38))}</span></span>`}${fbpChip(c.post?.page_id)}${fbReactions(c)}
          ${pill(CSTAT_PILL[c.status] || "low", LABELS.cstatus[c.status] || c.status)}${c.assignee_name ? `<span class="qi-as" title="Phụ trách: ${esc(c.assignee_name)}">${avatar(c.assignee_name, null, "xs")}${esc(c.assignee_name.split(" ").slice(-1)[0])}</span>` : '<span class="qi-as none">Chưa giao</span>'}</div></div></div>`;
  };
  const drawList = () => {
    const l = shown(), box = $("#qlist"), top = box.scrollTop;
    let html = "", last = null;
    for (const c of l) {
      if (qs.group && c.post?.id !== last) {
        last = c.post?.id;
        const n = l.filter((x) => x.post?.id === last).length;
        html += `<div class="qg" data-post="${last || ""}">${c.post?.picture ? `<img src="${esc(c.post.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : icon("post")}<div><b>${esc((c.post?.message || "Bài viết").slice(0, 70))}</b><small>${fbpChip(c.post?.page_id)} ${n} bình luận</small></div></div>`;
      }
      html += item(c);
    }
    box.innerHTML = html || `<div class="empty"><div class="ic">${icon("check", "lg")}</div>${items.length ? "Không có kết quả phù hợp" : st.scope === "pending" || st.scope === "unassigned" ? "Tuyệt! Không còn bình luận nào chờ xử lý." : "Chưa có bình luận"}</div>`;
    box.scrollTop = top;
    $$(".qi", box).forEach((el) => (el.onclick = (e) => { if (e.target.closest(".qchk")) return; select(+el.dataset.id, true); }));
    const upd = () => { const n = $$(".qchk:checked").length; if ($("#qsel")) $("#qsel").textContent = n ? `Đã chọn ${n}` : ""; if ($("#qassign")) $("#qassign").disabled = !n; if ($("#qall")) $("#qall").checked = n > 0 && n === $$(".qchk").length; };
    $$(".qchk").forEach((x) => (x.onchange = upd)); upd();
    const pend = items.filter((c) => c.status === "new"), over = pend.filter((c) => waitMin(c) > SLA_MIN).length, un = pend.filter((c) => !c.assignee_id).length;
    $("#qcnt").textContent = `${l.length}/${items.length}`;
    $("#qsum").innerHTML = `<span class="qsm"><b>${pend.length}</b> chờ trả lời</span><span class="qsm ${over ? "bad" : ""}"><b>${over}</b> quá ${SLA_MIN} phút</span><span class="qsm ${un ? "warn" : ""}"><b>${un}</b> chưa giao</span>`;
  };
  const load = async () => {
    items = await api("GET", "/fb/comments?scope=" + st.scope + (fbpQ() ? "&" + fbpQ() : "")).catch((e) => (fail(e), items));
    drawList();
  };

  /* ---- vùng xử lý bên phải */
  const side = (d) => {
    const p = d.post, cu = d.customer;
    const lines = (p?.message || "").split(/\n+/).map((x) => x.trim()).filter(Boolean);
    const ptitle = lines[0] ? (lines[0].length > 110 ? lines[0].slice(0, 110) + "…" : lines[0]) : "(Bài viết không có nội dung chữ)";
    const prest = lines[0] && lines[0].length > 110 ? lines[0].slice(110) + (lines.length > 1 ? "\n" + lines.slice(1).join("\n") : "") : lines.slice(1).join("\n");
    const postCard = p ? `<div class="qs-card"><div class="qs-h">${icon("post", "sm")}Bài viết ${fbpChip(p.page_id)}</div>
        ${p.picture ? `<a class="qs-pic" href="${esc(p.permalink || "#")}" target="_blank" rel="noopener"><img src="${esc(p.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.parentNode.remove()">${p.media_type === "video" ? '<span class="pvid-badge">▶</span>' : ""}</a>` : ""}
        <h3 class="qs-title">${esc(ptitle)}</h3>${prest ? `<p class="qs-ptext">${esc(prest)}</p>` : ""}
        <div class="qs-meta"><span>${icon("clock", "sm")}${fmtTime(p.created_time)}</span><span>${icon("inbox", "sm")}${p.comments} bình luận</span><span class="${p.pending ? "warn" : ""}">${p.pending} chờ trả lời</span>${p.owner_name ? `<span>${icon("users", "sm")}${esc(p.owner_name)}</span>` : ""}</div>
        <div class="qs-act">${p.permalink ? `<a class="btn sm" href="${esc(p.permalink)}" target="_blank" rel="noopener">Mở trên Facebook ↗</a>` : ""}<a class="btn sm" href="#/posts?p=${p.id}">Xem cả bài</a></div></div>` : "";
    const custCard = cu ? `<div class="qs-card"><div class="qs-h">${icon("user", "sm")}Khách hàng</div>
        <div class="qs-cu">${avatar(cu.name, null, "")}<div><b>${esc(cu.name || "Khách")}</b><small class="muted">ID Facebook ${esc(cu.from_id)}</small></div></div>
        <div class="qs-stats"><div><b>${cu.total}</b><span>bình luận</span></div><div><b>${cu.handled}</b><span>đã xử lý</span></div><div class="${cu.pending ? "warn" : ""}"><b>${cu.pending}</b><span>đang chờ</span></div></div>
        <div class="qs-meta"><span>Lần đầu: ${cu.first_seen ? fmtDate(cu.first_seen) : "—"}</span><span>Gần nhất: ${cu.last_seen ? ago(cu.last_seen) : "—"}</span></div>
        ${cu.lead_id ? `<div class="qs-act"><a class="btn sm" data-lead="${cu.lead_id}">★ Xem khách tiềm năng</a></div>` : '<p class="muted qs-note">Chưa là khách tiềm năng — bấm <b>Tạo khách tiềm năng</b> dưới bình luận để lưu vào CRM.</p>'}
      </div>` : "";
    const relCard = p ? `<div class="qs-card qs-rel"><div class="qs-h">${icon("inbox", "sm")}Bối cảnh để tư vấn</div>
        <div class="seg qs-tabs" id="qrelTabs">${[["customer", "Khách này"], ["latest", "Mới nhất"], ["top", "Nhiều tương tác"], ["post", "Cả bài"]].map(([k, l]) => `<button data-m="${k}" class="${k === (qs.relMode || "customer") ? "on" : ""}">${l}</button>`).join("")}</div>
        <div class="qs-fs" id="qrelSt">${[["", "Tất cả"], ["wait", "Chờ trả lời"], ["ok", "Đã trả lời"]].map(([k, l]) => `<button data-f="${k}" class="${k === (qs.relSt || "") ? "on" : ""}">${l}</button>`).join("")}</div>
        <div class="search qs-rq">${icon("search", "sm")}<input id="qrelq" placeholder="Lọc theo nội dung, tên…"></div>
        <div class="qs-relsum muted" id="qrelsum"></div><div id="qrel" class="qs-rel-list"></div></div>` : "";
    return postCard + custCard + relCard;
  };
  const RELDESC = { customer: "Các hội thoại trước đây của khách này (mọi bài viết), kèm trả lời của Trang và người khác", latest: "Các chuỗi bình luận có hoạt động mới nhất trong bài này", top: "Các chuỗi nhiều cảm xúc và nhiều trả lời nhất trong bài này", post: "Toàn bộ bình luận của bài viết, theo thứ tự thời gian" };
  const relState = (m) => m.status === "new" ? '<div class="qs-st wait">● Chờ trả lời</div>'
    : m.status === "replied" ? `<div class="qs-st ok">✓ Đã trả lời${m.by ? " bởi " + esc(m.by) : ""}${m.replied_at ? " sau " + dur((parseDt(m.replied_at) - parseDt(m.created_time)) / 1000) : ""}</div>`
    : m.status === "done" ? `<div class="qs-st done">✓ Đã xử lý${m.by ? " bởi " + esc(m.by) : ""}</div>` : m.status === "hidden" ? '<div class="qs-st done">Đã ẩn</div>' : "";
  const threadHtml = (r) => `<div class="qs-th" data-sel="${r.id}" title="Bấm để mở hội thoại này và trả lời">
      <div class="qs-th-p"><span class="qs-ptitle">${icon("post", "sm")}${esc(r.post || "Bài viết")}</span>${r.pending ? '<span class="qs-badge">Chờ trả lời</span>' : r.answered ? '<span class="qs-badge ok">✓ Đã trả lời</span>' : ""}</div>
      <div class="qs-th-s"><span>${fmtTime(r.first_time)}</span><span>💬 ${r.replies} trả lời</span>${r.reactions ? `<span>👍 ${r.reactions}</span>` : ""}</div>
      ${r.messages.map((m) => `<div class="qs-m ${m.is_page ? "page" : m.mine ? "mine" : "other"}"><div class="qs-mh"><b>${m.is_page ? "Trang" + (m.by ? " · " + esc(m.by) : "") : esc(m.from_name || "Người dùng") + (m.mine ? "" : " (người khác)")}</b><small>${ago(m.created_time)}${m.reaction_total ? " · 👍 " + m.reaction_total : ""}</small></div>${m.is_page ? "" : relState(m)}
        <div class="qs-mt">${esc(m.message || (m.attachment_type ? "[" + ({ photo: "Ảnh", sticker: "Sticker", animated_image: "Ảnh động", video: "Video" }[m.attachment_type] || "Đính kèm") + "]" : ""))}</div></div>`).join("")}
      ${r.more ? `<small class="muted">… còn ${r.more} bình luận trước đó trong chuỗi</small>` : ""}</div>`;
  const initRelated = (cid) => {
    const box = $("#qrel"); if (!box) return;
    const rel = { mode: qs.relMode || "customer", items: [], total: 0, more: false, busy: false, seq: 0 };
    const draw = () => {
      const q = ($("#qrelq")?.value || "").trim().toLowerCase();
      const f = qs.relSt || "";
      const l = rel.items.filter((r) => (!f || (f === "wait" ? r.pending : r.answered)) && (!q || (r.post + " " + r.messages.map((m) => (m.from_name || "") + " " + m.message).join(" ")).toLowerCase().includes(q)));
      $("#qrelsum").textContent = `${RELDESC[rel.mode]}${rel.total ? " · " + rel.total + " chuỗi" : ""}`;
      box.innerHTML = (l.length ? l.map(threadHtml).join("") : `<div class="muted qs-none">${rel.busy ? "" : rel.items.length ? "Không có kết quả phù hợp" : rel.mode === "customer" ? "Khách này chưa có hội thoại nào khác" : rel.mode === "top" ? "Chưa có bình luận nào được tương tác" : "Chưa có bình luận khác trong bài"}</div>`)
        + (rel.busy ? '<div class="qs-none"><span class="spin"></span></div>' : rel.more ? '<button class="btn sm" id="qrelmore" style="width:100%">Xem thêm</button>' : "");
      $$("[data-sel]", box).forEach((a) => (a.onclick = () => select(+a.dataset.sel, true)));
      $("#qrelmore")?.addEventListener("click", () => load(false));
    };
    const load = async (reset) => {
      if (rel.busy) return;
      const my = ++rel.seq; rel.busy = true; if (reset) { rel.items = []; rel.total = 0; rel.more = false; } draw();
      try {
        const r = await api("GET", `/fb/comments/${cid}/related?mode=${rel.mode}&skip=${rel.items.length}&take=8`);
        if (my !== rel.seq || !$("#qrel")) return;
        rel.items.push(...r.items); rel.total = r.total; rel.more = r.more;
      } catch (e) { fail(e); }
      rel.busy = false; if ($("#qrel")) draw();
    };
    $$("#qrelTabs button").forEach((b) => (b.onclick = () => { rel.mode = qs.relMode = b.dataset.m; $$("#qrelTabs button").forEach((x) => x.classList.toggle("on", x === b)); rel.busy = false; load(true); }));
    $("#qrelq")?.addEventListener("input", draw);
    $$("#qrelSt button").forEach((b) => (b.onclick = () => { qs.relSt = b.dataset.f; $$("#qrelSt button").forEach((x) => x.classList.toggle("on", x === b)); draw(); }));
    load(true);
  };
  let reqSeq = 0;
  const showDetail = async (id, auto, soft) => {
    const my = ++reqSeq, main = $("#qmain");
    if (!main.querySelector(".qd")) main.innerHTML = '<div class="qw-empty"><span class="spin"></span></div>';
    let d;
    try { d = await api("GET", `/fb/comments/${id}/context`); } catch (e) { main.innerHTML = `<div class="qw-empty">${esc(e.message)}</div>`; return; }
    if (my !== reqSeq || !$("#qmain")) return;
    const sig = id + ":" + JSON.stringify(d);
    if (soft && sig === qs.lastCtx) return;        // không có gì đổi → giữ nguyên, không làm mất vị trí cuộn / ô đang soạn
    qs.lastCtx = sig;
    const keepScroll = soft ? $("#qthread")?.scrollTop : null;
    const thread = d.thread, c = thread.find((x) => x.id === id) || thread[0];
    const wait = c.status === "new" && !c.is_page ? `<span class="qd-sla ${waitCls(c)}">${icon("clock", "sm")}Chờ ${dur(waitMin(c) * 60)}${waitMin(c) > SLA_MIN ? " — quá hạn" : ""}</span>` : "";
    main.innerHTML = `<div class="qd"><div class="qd-main card"><div class="qd-head">${avatar(c.from_name, null, "")}<div class="grow"><b>${esc(c.from_name || "Khách")}</b><small class="muted">${fmtTime(c.created_time)}${d.post?.page_id ? "" : ""}</small></div>${wait}${pill(CSTAT_PILL[c.status] || "low", LABELS.cstatus[c.status] || c.status)}</div>
        <div class="qd-thread" id="qthread">${commentHtml(thread[0], thread.slice(1), false)}</div></div>
      <aside class="qd-side">${side(d)}</aside></div>`;
    const tEl = $("#qthread");
    if (keepScroll) tEl.scrollTop = keepScroll;
    $(`.cmt[data-id="${id}"]`, tEl)?.classList.add("sel");
    bindComments(tEl, thread, async () => {   // sau mỗi thao tác: nạp lại danh sách rồi sang bình luận chờ kế tiếp nếu bình luận này đã xong
      const order = shown().map((x) => x.id), at = order.indexOf(id);
      await load();
      const l = shown();
      if (l.some((x) => x.id === id)) { qs.lastCtx = null; return showDetail(id); }
      const nx = l[Math.min(at, l.length - 1)];
      if (nx) select(nx.id, true); else { qs.sel = null; $("#qmain").innerHTML = `<div class="qw-empty">${icon("check", "lg")}<b>Đã xử lý hết</b><span>Không còn bình luận nào trong mục này.</span></div>`; }
    });
    $$("[data-lead]", main).forEach((a) => (a.onclick = () => openDetail("lead", +a.dataset.lead, () => showDetail(id))));
    initRelated(id);
    if (auto) $(`.cmt[data-id="${id}"] [data-a="reply"]`, tEl)?.click(); // chọn bình luận → mở sẵn ô trả lời công khai
  };
  const select = (id, auto) => {
    qs.sel = id;
    $$(".qi", $("#qlist")).forEach((el) => el.classList.toggle("on", +el.dataset.id === id));
    $(`.qi[data-id="${id}"]`)?.scrollIntoView({ block: "nearest" });
    qs.lastCtx = null;
    return showDetail(id, auto);
  };

  /* ---- điều khiển */
  $$("#qscope button").forEach((b) => (b.onclick = () => { st.scope = b.dataset.s; $$("#qscope button").forEach((x) => x.classList.toggle("on", x === b)); load(); }));
  $("#qsearch").oninput = (e) => { qs.q = e.target.value; drawList(); };
  $("#qsort").onchange = (e) => { qs.sort = e.target.value; drawList(); };
  $("#qgroup").onclick = (e) => { qs.group = !qs.group; e.currentTarget.classList.toggle("on", qs.group); drawList(); };
  $("#qall")?.addEventListener("change", (e) => { $$(".qchk").forEach((x) => (x.checked = e.target.checked)); $(".qchk")?.dispatchEvent(new Event("change")); });
  $("#qassign")?.addEventListener("click", (e) => busy(e.currentTarget, async () => {
    const ids = $$(".qchk:checked").map((x) => +x.value);
    const r = await api("POST", "/fb/comments/assign", { ids, assignee_id: $("#qto").value ? +$("#qto").value : null });
    toast(`Đã giao ${r.assigned} bình luận`); await load(); pollUnread();
  }));
  $("#qdist")?.addEventListener("click", (e) => busy(e.currentTarget, async () => { const r = await api("POST", "/fb/comments/distribute"); toast(r.assigned ? `Đã chia ${r.assigned} bình luận cho nhân viên` : "Không còn bình luận chưa giao"); await load(); pollUnread(); }));
  const typing = () => !!$("#qmain .rbox form") || !!$$(".qchk:checked").length || ["INPUT", "TEXTAREA", "SELECT"].includes(document.activeElement?.tagName);
  const keyNav = (e) => {
    if (!$("#qlist") || typing() || e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.key !== "ArrowDown" && e.key !== "ArrowUp") return;
    const l = shown(); if (!l.length) return;
    const i = l.findIndex((x) => x.id === qs.sel);
    const n = l[Math.max(0, Math.min(l.length - 1, i + (e.key === "ArrowDown" ? 1 : -1)))];
    e.preventDefault(); select(n.id, false);
  };
  document.removeEventListener("keydown", drawQueue._key); drawQueue._key = keyNav; document.addEventListener("keydown", keyNav);

  await load();
  if (qs.sel && items.some((x) => x.id === qs.sel)) select(qs.sel, false);
  else { const f = shown()[0]; if (f && window.innerWidth > 1000) select(f.id, false); }
  // làm mới: có thay đổi từ Facebook thì vẽ lại danh sách (không động vào ô đang soạn / đang chọn)
  const refreshQuiet = async () => {
    if (!$("#qlist") || $("#qmain .rbox form") || $$(".qchk:checked").length) return;
    await load();
    if (qs.sel && !typing()) showDetail(qs.sel, false, true);
  };
  S.onRt = (k) => { if (k.has("fb")) refreshQuiet(); };
  // mỗi 10 giây: lấy bình luận mới + cảm xúc (thích / tim) từ Facebook
  S.timers.push(setInterval(async () => {
    if (document.hidden || !$("#qlist")) return;
    await api("POST", "/fb/poll").catch(() => null);
    refreshQuiet();
  }, 10000));
  S.timers.push(setInterval(() => { if (!document.hidden && $("#qlist") && !typing()) drawList(); }, 30000)); // cập nhật đồng hồ "chờ ... phút"
}

/* ------------------------------------------------------------ assistant */
function viewAssistant() {
  const v = $("#view");
  const sugg = ["Tình hình các cơ hội bán hàng hiện tại thế nào?", "Nên ưu tiên chăm sóc nguồn khách tiềm năng nào?", "Tóm tắt kết quả kinh doanh tháng này", "Đề xuất 3 việc cần làm tuần này"];
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Trợ lý AI</h1><p>Hỏi đáp dựa trên số liệu CRM của bạn</p></div></div>
    ${S.me.ai_enabled ? "" : `<div class="notice" style="margin-bottom:16px">${icon("info", "sm")}<div>AI chưa được bật. Quản trị viên vào <b>Kênh kết nối → Trí tuệ nhân tạo</b> để nhập API key Claude.</div></div>`}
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
/* ------------------------------------------------------------ users */
async function viewUsers() {
  const v = $("#view");
  S.users = await api("GET", "/users");
  await loadTeams();
  const fields = (isNew) => [
    { k: "name", label: "Họ tên", required: true }, { k: "email", label: "Email đăng nhập", type: "email", required: true },
    { k: "role", label: "Vai trò", type: "select", options: LABELS.role, default: "sales" },
    { k: "active", label: "Trạng thái", type: "select", options: { true: "Hoạt động", false: "Khóa" }, default: "true" },
    { k: "team_id", label: "Nhóm", type: "select", options: { "": "— Không nhóm —", ...Object.fromEntries((S.teams || []).map((t) => [t.id, t.name])) } },
    { k: "max_chats", label: "Số tương tác tối đa cùng lúc", type: "number" },
    { k: "skills", label: "Kỹ năng (cách nhau dấu phẩy)", ph: "vd: bao-hanh, tieng-anh" },
    { k: "accept_chats", label: "Nhận tương tác phân bổ tự động", type: "select", options: { true: "Có", false: "Không" }, default: "true" },
    { k: "password", label: isNew ? "Mật khẩu" : "Mật khẩu mới (để trống nếu giữ nguyên)", type: "password", required: isNew, full: true },
  ];
  const save = (u) => async (d) => {
    d.active = d.active === "true"; d.accept_chats = d.accept_chats === "true"; d.team_id = d.team_id ? +d.team_id : null; d.max_chats = d.max_chats ? Math.round(d.max_chats) : null;
    await api(u ? "PUT" : "POST", u ? `/users/${u.id}` : "/users", d); toast("Đã lưu"); viewUsers();
  };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Người dùng</h1><p>Quản trị, Quản lý & Trưởng nhóm xem toàn bộ dữ liệu và phân bổ việc; Nhân viên kinh doanh chỉ xem dữ liệu mình phụ trách.</p></div>
    <button class="btn primary" id="add">${icon("userplus", "sm")}Thêm người dùng</button></div>
    <div class="card table-card"><div class="table-wrap"><table><thead><tr><th>Người dùng</th><th>Vai trò</th><th>Nhóm</th><th>Trạng thái</th><th>Ngày tạo</th></tr></thead><tbody>
    ${S.users.map((u) => `<tr class="click" data-id="${u.id}"><td>${nameCell(u, u.email)}</td><td>${pill(u.role === "admin" ? "converted" : u.role === "manager" ? "proposal" : u.role === "leader" ? "qualified" : "low", LABELS.role[u.role])}</td><td class="t2">${esc((S.teams || []).find((t) => t.id === u.team_id)?.name || "—")}</td><td>${u.active ? pill("won", "Hoạt động") : pill("lost", "Đã khóa")}</td><td class="t2">${fmtDate(u.created_at)}</td></tr>`).join("")}</tbody></table></div></div>`;
  $("#add").onclick = () => formModal("Thêm người dùng", fields(true), {}, save(null));
  $$("tr.click", v).forEach((tr) => (tr.onclick = () => {
    const u = S.users.find((x) => x.id == tr.dataset.id);
    formModal("Sửa người dùng", fields(false), { ...u, active: String(u.active), accept_chats: String(u.accept_chats ?? true), team_id: u.team_id ?? "", password: "" }, save(u));
  }));
}

/* ------------------------------------------------------------ settings */
function viewSettings() {
  const v = $("#view");
  const pref = themePref();
  const tOpt = (k, label, ic) => `<button type="button" data-theme-opt="${k}" class="${pref === k ? "on" : ""}"><span class="pv ${k}"><i></i><b></b></span><span style="display:flex;gap:6px;align-items:center">${icon(ic, "sm")}${label}</span></button>`;
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Cài đặt</h1><p>Tài khoản, giao diện và tích hợp</p></div></div>
  <div class="grid" style="grid-template-columns:repeat(auto-fit,minmax(min(380px,100%),1fr))">
    <div class="card"><div class="card-h"><h2>Giao diện</h2><span class="sub">Lưu trên trình duyệt này</span></div><div class="card-b" style="display:grid;gap:12px">
      <div class="theme-pick">${tOpt("light", "Sáng", "sun")}${tOpt("dark", "Tối", "moon")}${tOpt("auto", "Theo hệ thống", "monitor")}</div>
      <small class="muted">“Theo hệ thống” tự đổi sáng / tối theo cài đặt của máy tính hoặc điện thoại. Có thể đổi nhanh bằng nút ${icon("moon", "sm")} trên thanh trên cùng.</small></div></div>
    <form class="card" id="pw"><div class="card-h"><h2>Đổi mật khẩu</h2></div><div class="card-b" style="display:grid;gap:12px">
      <label>Mật khẩu hiện tại<input type="password" name="old" required></label>
      <label>Mật khẩu mới (tối thiểu 6 ký tự)<input type="password" name="new" required minlength="6"></label></div>
      <div class="m-foot"><button class="btn primary">Cập nhật mật khẩu</button></div></form>
    <div class="card"><div class="card-h"><h2>Trí tuệ nhân tạo</h2><span class="sub">${S.me.ai_enabled ? '<span class="status on">● Đang bật</span>' : '<span class="status off">Chưa bật</span>'}</span></div><div class="card-b t2" style="font-size:13px">
      ${S.me.ai_enabled ? "AI đang hoạt động: chấm điểm khách tiềm năng, gợi ý trả lời tin nhắn, soạn email, tóm tắt và trợ lý phân tích." : "AI chưa được bật."}
      ${S.me.role === "admin" ? `<div style="margin-top:10px"><a class="btn sm" href="#/channels">${icon("plug", "sm")}Cấu hình API key Claude ở Kênh kết nối</a></div>` : ""}</div></div>
    <div class="card" style="grid-column:1/-1"><div class="card-h"><h2>Thu khách tiềm năng tự động từ website / trang đích</h2></div><div class="card-b">
      <p class="t2" style="margin-top:0">Đặt <code>PUBLIC_LEAD_KEY</code> trong <code>.env</code>, sau đó gọi API từ <b>backend</b> của website. Khách tiềm năng được tự động chia đều cho nhân viên kinh doanh.</p>
<pre>curl -X POST ${esc(location.origin)}/api/public/leads \\
  -H "Content-Type: application/json" -H "X-API-Key: &lt;PUBLIC_LEAD_KEY&gt;" \\
  -d '{"name":"Nguyễn Văn A","phone":"0900000000","email":"a@example.com","need":"Cần tư vấn","source":"Website"}'</pre></div></div>
  </div>`;
  $$("[data-theme-opt]", v).forEach((b) => (b.onclick = () => { setTheme(b.dataset.themeOpt); $$("[data-theme-opt]", v).forEach((x) => x.classList.toggle("on", x === b)); }));
  $("#pw").onsubmit = (e) => { e.preventDefault(); busy(e.submitter, async () => { await api("POST", "/auth/password", { old_password: e.target.old.value, new_password: e.target.new.value }); toast("Đã đổi mật khẩu"); e.target.reset(); }); };
}

boot();
