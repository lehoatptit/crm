"use strict";
/* Quản lý Fanpage Facebook — nhóm menu riêng:
   Tổng quan · Bài viết & lịch đăng · Tạo bài viết · Bình luận cần xử lý (viewPosts trong app.js) · Mẫu bài viết · Cài đặt Fanpage
   Nạp sau telesale.js, trước app.js; dùng các hàm chung ($, api, icon, avatar, toast, busy, formModal...) lúc chạy. */

const FBP = { timer: null, settings: null };
const FBP_STATUS = { draft: "Nháp", pending: "Chờ duyệt", scheduled: "Đã lên lịch", publishing: "Đang đăng", published: "Đã đăng", failed: "Lỗi", rejected: "Bị từ chối" };
const FBP_PILL = { draft: "low", pending: "qualified", scheduled: "contacted", publishing: "new", published: "won", failed: "lost", rejected: "lost" };
const FBP_ICON = { draft: "📝", pending: "✋", scheduled: "🕒", publishing: "⏳", published: "✓", failed: "⚠", rejected: "✕" };
const FBP_EMOJI = ["😊", "😍", "🥰", "😂", "👍", "❤️", "🙏", "🎉", "🔥", "💯", "👏", "😘", "🤗", "😉", "😎", "🌹", "🎁", "✅", "📞", "💪", "⏰", "📣", "🛒", "⭐", "🎯", "💡", "🚀", "📍", "👇", "✨"];
const FBP_MAX = 63206;
const vnDay = (iso) => (iso ? new Date(parseDt(iso).getTime() + 7 * 3600e3).toISOString().slice(0, 10) : "");
const vnHm = (iso) => (iso ? new Date(parseDt(iso).getTime() + 7 * 3600e3).toISOString().slice(11, 16) : "");
const hashtagHtml = (t) => esc(t).replace(/(^|\s)(#[\p{L}\p{N}_]+)/gu, '$1<span class="ht">$2</span>');
const fbpNum = (v) => (v == null ? "—" : Number(v).toLocaleString("vi-VN"));

/* ---- nhiều Page Facebook: bộ chọn Page dùng chung cho các màn Fanpage */
FBP.page = localStorage.getItem("fbp_page") || "";
const fbpPagesAll = () => FBP.settings?.pages || [];
const fbpPagesOn = () => fbpPagesAll().filter((p) => p.active);
const fbpMulti = () => fbpPagesOn().length > 1;
const fbpPageOf = (id) => fbpPagesAll().find((p) => p.page_id === id);
const fbpDefPage = () => (fbpPagesOn().find((p) => p.is_default) || fbpPagesOn()[0])?.page_id || "";
/** Page đang chọn ở thanh Page ("" = tất cả Page; allowAll=false thì trả Page mặc định khi đang chọn tất cả). */
const fbpSel = (allowAll = true) => { if (!fbpMulti()) return ""; const id = FBP.page; if (id && id !== "all" && fbpPageOf(id)?.active) return id; return allowAll ? "" : fbpDefPage(); };
const fbpQ = (allowAll = true) => { const s = fbpSel(allowAll); return s ? `page=${encodeURIComponent(s)}` : ""; };
const fbpAv = (p, cls = "") => (p.picture ? `<img class="fbpg-av ${cls}" src="${esc(p.picture)}" alt="">` : `<span class="fbpg-av ${cls}">${esc((p.name || "P").slice(0, 1).toUpperCase())}</span>`);
const fbpChip = (id) => { const p = fbpPageOf(id); return p && fbpMulti() ? `<span class="fbpg-chip" title="Page ${esc(p.name)}">${fbpAv(p, "xs")}${esc(p.name)}</span>` : ""; };
const fbpSelHtml = (id, allLabel = "Tất cả Page") => (fbpMulti()
  ? `<select id="${id}" class="fbpg-sel" title="Lọc theo Page Facebook"><option value="">${allLabel}</option>${fbpPagesAll().filter((p) => p.active || p.page_id === fbpSel()).map((p) => `<option value="${esc(p.page_id)}" ${fbpSel() === p.page_id ? "selected" : ""}>${esc(p.name)}</option>`).join("")}</select>` : "");
const fbpBindSel = (id, onChange) => $("#" + id)?.addEventListener("change", (e) => { FBP.page = e.target.value || "all"; localStorage.setItem("fbp_page", FBP.page); onChange?.(); });
async function fbpMountBar(onChange, allowAll = true) {
  await fbpSettings();
  const head = $("#view .page-head");
  if (!fbpMulti() || !head || $("#fbpBar")) return;
  head.insertAdjacentHTML("afterend", '<div class="fbpg-bar" id="fbpBar"></div>');
  const draw = () => {
    const bar = $("#fbpBar"); if (!bar) return;
    const cur = fbpSel(allowAll);
    bar.innerHTML = (allowAll ? `<button class="fbpg ${!cur ? "on" : ""}" data-pg="all"><span class="fbpg-all">🌐</span><span>Tất cả Page</span><em>${fbpPagesOn().length}</em></button>` : "")
      + fbpPagesOn().map((p) => `<button class="fbpg ${cur === p.page_id ? "on" : ""}" data-pg="${esc(p.page_id)}" title="${p.check_error ? "Mã truy cập lỗi: " + esc(p.check_error) : ""}">${fbpAv(p)}<span>${esc(p.name)}</span>${p.check_error ? '<i class="bad">!</i>' : ""}</button>`).join("");
    $$("[data-pg]", bar).forEach((b) => (b.onclick = () => { FBP.page = b.dataset.pg; localStorage.setItem("fbp_page", FBP.page); draw(); onChange?.(); }));
  };
  draw();
}


/* ---- bộ chọn dùng chung (trình soạn bài + soạn bài trong chiến dịch): biểu tượng · cảm xúc · hoạt động · hashtag */
const FBP_EMO_GROUPS = [
  ["Phổ biến", FBP_EMOJI],
  ["Mặt cười", ["😀", "😃", "😄", "😁", "😆", "🥹", "😅", "🤣", "😇", "🙂", "😌", "😋", "🤩", "🥳", "😏", "🤔", "😴", "😢", "😭", "😱"]],
  ["Cử chỉ", ["👍", "👏", "🙌", "🤝", "🙏", "💪", "👌", "✌️", "🤞", "👇", "👉", "👈", "☝️", "🫶", "🤙"]],
  ["Trái tim", ["❤️", "🧡", "💛", "💚", "💙", "💜", "🖤", "🤍", "💖", "💝", "💘", "💕", "💞", "💓", "🌹"]],
  ["Bán hàng", ["🛒", "🛍️", "🎁", "💰", "💳", "🏷️", "🔖", "📦", "🚚", "🆕", "🔥", "💥", "⚡", "🎯", "🏆", "🥇", "💎", "📣", "📢", "🔔"]],
  ["Biểu tượng", ["✅", "❌", "⭐", "🌟", "✨", "💯", "⏰", "📅", "📍", "📞", "☎️", "💬", "✉️", "🌐", "➡️", "▶️", "⚠️", "ℹ️", "🆓", "🔝"]],
];
const FBP_FEEL = [["🥰", "hạnh phúc"], ["😊", "vui vẻ"], ["😍", "yêu thích"], ["🤩", "hào hứng"], ["🥳", "phấn khích"], ["🙏", "biết ơn"], ["💪", "tự hào"], ["😎", "tuyệt vời"], ["🤗", "được yêu thương"], ["😌", "thư thái"], ["🤔", "băn khoăn"], ["😴", "mệt mỏi"]];
const FBP_ACT = [["🎉", "đang ăn mừng"], ["🛍️", "đang mua sắm"], ["🎁", "đang tặng quà"], ["📣", "đang thông báo"], ["🍽️", "đang thưởng thức"], ["✈️", "đang du lịch"], ["🎬", "đang xem phim"], ["🎶", "đang nghe nhạc"], ["📚", "đang học tập"], ["💼", "đang làm việc"], ["⚽", "đang chơi thể thao"], ["🎂", "đang tổ chức sinh nhật"]];
const FBP_TAGS = ["#KhuyenMai", "#UuDai", "#GiamGia", "#SanPhamMoi", "#CamOnKhachHang", "#MuaSam", "#ChamSocKhachHang", "#Sale"];

document.addEventListener("focusin", (e) => { if (e.target.tagName === "TEXTAREA") e.target._touched = true; });
function fbpInsert(ta, text) {
  const end = ta.value.length, i = ta._touched ? (ta.selectionStart ?? end) : end, j = ta._touched ? (ta.selectionEnd ?? i) : end;
  ta.value = ta.value.slice(0, i) + text + ta.value.slice(j);
  ta.focus(); ta.selectionStart = ta.selectionEnd = i + text.length;
  ta.dispatchEvent(new Event("input", { bubbles: true }));
}
const fbpNormTag = (t) => { const s = String(t || "").replace(/[^\p{L}\p{N}_]/gu, ""); return s ? "#" + s : ""; };
const fbpTagsIn = (s) => new Set((s.match(/#[\p{L}\p{N}_]+/gu) || []).map((x) => x.toLowerCase()));
function fbpAddTags(ta, list) {
  const have = fbpTagsIn(ta.value), add = list.map(fbpNormTag).filter((t) => t && !have.has(t.toLowerCase()));
  if (!add.length) return 0;
  const lines = ta.value.replace(/\s+$/, "").split("\n"), last = lines[lines.length - 1] || "";
  ta.value = (/^\s*#/.test(last) ? ta.value.replace(/\s+$/, "") + " " + add.join(" ") : (ta.value.replace(/\s+$/, "") + "\n\n" + add.join(" ")).replace(/^\n+/, ""));
  ta.dispatchEvent(new Event("input", { bubbles: true }));
  try { const rec = JSON.parse(localStorage.getItem("fbp_tags") || "[]"); localStorage.setItem("fbp_tags", JSON.stringify([...add, ...rec.filter((x) => !add.includes(x))].slice(0, 12))); } catch { /* bỏ qua */ }
  return add.length;
}
/** Bảng nổi gắn vào nút bấm. kind: "emo" (biểu tượng/cảm xúc/hoạt động) | "tag" (hashtag). */
function fbpPop(btn, kind, ta, opt = {}) {
  const old = document.querySelector(".fbpop");
  if (old) { const same = old._btn === btn; old.remove(); if (same) return; }
  const pop = document.createElement("div"); pop.className = "fbpop"; pop._btn = btn;
  const close = () => { pop.remove(); document.removeEventListener("mousedown", away, true); document.removeEventListener("keydown", esc2, true); };
  const away = (e) => { if (!pop.contains(e.target) && !btn.contains(e.target)) close(); };
  const esc2 = (e) => { if (e.key === "Escape") close(); };
  if (kind === "emo") {
    let tab = "emo";
    const draw = () => {
      pop.innerHTML = `<div class="fbpop-tabs">${[["emo", "😊 Biểu tượng"], ["feel", "🥰 Cảm xúc"], ["act", "🎉 Hoạt động"]].map(([k, l]) => `<button type="button" data-tab="${k}" class="${tab === k ? "on" : ""}">${l}</button>`).join("")}</div>
        <div class="fbpop-body">${tab === "emo" ? FBP_EMO_GROUPS.map(([g, a]) => `<div class="fbpop-g">${g}</div><div class="fbpop-grid">${a.map((e) => `<button type="button" class="remo" data-e="${e}">${e}</button>`).join("")}</div>`).join("")
          : tab === "feel" ? `<div class="fbpop-g">Bạn đang cảm thấy thế nào?</div><div class="fbpop-list">${FBP_FEEL.map(([e, l]) => `<button type="button" data-f="— đang cảm thấy ${e} ${l}">${e}<span>đang cảm thấy <b>${l}</b></span></button>`).join("")}</div>`
          : `<div class="fbpop-g">Bạn đang làm gì?</div><div class="fbpop-list">${FBP_ACT.map(([e, l]) => `<button type="button" data-f="— ${l} ${e}">${e}<span><b>${l}</b></span></button>`).join("")}</div>`}</div>
        ${tab === "emo" ? "" : `<div class="fbpop-note">Facebook không cho phép gắn nhãn cảm xúc / hoạt động cho bài đăng của Trang qua hệ thống ngoài, nên CRM chèn thành dòng chữ vào nội dung bài.</div>`}`;
      $$("[data-tab]", pop).forEach((b) => (b.onclick = () => { tab = b.dataset.tab; draw(); }));
      $$("[data-e]", pop).forEach((b) => (b.onclick = () => fbpInsert(ta, b.dataset.e)));
      $$("[data-f]", pop).forEach((b) => (b.onclick = () => { fbpInsert(ta, (ta.value && !/\s$/.test(ta.value.slice(0, ta.selectionStart ?? 0)) ? " " : "") + b.dataset.f + " "); close(); }));
    };
    draw();
  } else {
    const draw = () => {
      const have = fbpTagsIn(ta.value);
      let rec = []; try { rec = JSON.parse(localStorage.getItem("fbp_tags") || "[]"); } catch { /* bỏ qua */ }
      const chip = (t, cls = "") => `<button type="button" class="cp-chip ${have.has(t.toLowerCase()) ? "on" : ""} ${cls}" data-t="${esc(t)}">${esc(t)}</button>`;
      pop.innerHTML = `<div class="fbpop-body"><div class="fbpop-g">Thêm hashtag</div>
        <div class="fbpop-in"><input id="fbpopTag" placeholder="Gõ hashtag rồi nhấn Enter (vd: khuyenmai omini)"><button type="button" class="btn sm primary" id="fbpopAdd">Thêm</button></div>
        ${opt.campTag ? `<div class="fbpop-g">Hashtag chiến dịch</div><div class="fbpop-chips">${chip(opt.campTag)}</div>` : ""}
        ${rec.length ? `<div class="fbpop-g">Dùng gần đây</div><div class="fbpop-chips">${rec.map((t) => chip(t)).join("")}</div>` : ""}
        <div class="fbpop-g">Gợi ý</div><div class="fbpop-chips">${FBP_TAGS.map((t) => chip(t)).join("")}</div></div>`;
      const add = () => { const inp = $("#fbpopTag", pop); const n = fbpAddTags(ta, inp.value.split(/[\s,]+/).filter(Boolean)); inp.value = ""; if (n) draw(); $("#fbpopTag", pop)?.focus(); };
      $("#fbpopAdd", pop).onclick = add;
      $("#fbpopTag", pop).onkeydown = (e) => { if (e.key === "Enter") { e.preventDefault(); add(); } };
      $$("[data-t]", pop).forEach((b) => (b.onclick = () => { if (fbpAddTags(ta, [b.dataset.t])) draw(); }));
    };
    draw();
  }
  document.body.appendChild(pop);
  const r = btn.getBoundingClientRect(), h = pop.offsetHeight, w = pop.offsetWidth;
  pop.style.left = Math.max(8, Math.min(r.left, innerWidth - w - 12)) + "px";
  pop.style.top = (r.bottom + 6 + h > innerHeight && r.top - h - 6 > 8 ? r.top - h - 6 : r.bottom + 6) + "px";
  setTimeout(() => { document.addEventListener("mousedown", away, true); document.addEventListener("keydown", esc2, true); $("#fbpopTag", pop)?.focus(); }, 0);
}
/** Tải ảnh/video lên kho bài Facebook; trả về danh sách media mới. */
async function fbpUploadMany(files, kind, have, info) {
  const out = [];
  for (const f of [...files]) {
    if (kind === "photo" && have + out.length >= 10) { toast("Tối đa 10 ảnh mỗi bài", true); break; }
    if (kind === "video" && have + out.length >= 1) break;
    if (kind === "photo" && !f.type.startsWith("image/")) { toast(`${f.name}: chỉ chọn ảnh`, true); continue; }
    if (kind === "video" && !f.type.startsWith("video/")) { toast(`${f.name}: chỉ chọn video`, true); continue; }
    info?.(`Đang tải ${f.name}…`);
    try { const fd = new FormData(); fd.append("file", f, f.name); const r = await api("POST", "/uploads?scope=facebook-post", fd, true); out.push({ id: r.id, name: r.name, kind: r.kind, mime: r.mime, size: r.size, url: r.url }); }
    catch (e) { fail(e); }
  }
  info?.("");
  return out;
}

async function fbpSettings(force) {
  if (!FBP.settings || force) FBP.settings = await api("GET", "/fanpage/settings").catch(() => ({}));
  return FBP.settings;
}

/* ------------------------------------------------------------ số trên menu */
async function fbpBadge() {
  try {
    const r = await api("GET", "/fanpage/badge");
    const el = $("#navFbPend"); if (el) { el.textContent = r.pending + r.failed; el.classList.toggle("hidden", !(r.pending + r.failed)); el.classList.toggle("warn", true); }
  } catch { /* bỏ qua */ }
}
function fbpInit() { clearInterval(FBP.timer); fbpBadge(); FBP.timer = setInterval(fbpBadge, 60000); }

/* ================================================================== TỔNG QUAN */
const fbxDelta = (cur, prev, inverse) => {
  if (prev == null || prev === 0 || cur == null) return "";
  const p = ((cur - prev) / Math.abs(prev)) * 100;
  if (Math.abs(p) < 0.5) return '<span class="fbx-dl flat">= kỳ trước</span>';
  const good = inverse ? p < 0 : p > 0;
  return `<span class="fbx-dl ${good ? "up" : "down"}">${p > 0 ? "▲" : "▼"} ${Math.abs(p).toLocaleString("vi-VN", { maximumFractionDigits: 1 })}%</span>`;
};
const fbxSpark = (vals, color) => {
  const v = vals.map((x) => x || 0), n = v.length;
  if (n < 2 || Math.max(...v) === 0) return "";
  const max = Math.max(...v), W = 110, H = 34;
  const pts = v.map((x, i) => [(i * W) / (n - 1), H - 3 - ((x / max) * (H - 8))]);
  return `<svg class="fbx-spark" viewBox="0 0 ${W} ${H}" preserveAspectRatio="none"><path d="M${pts.map((q) => q.map((c) => c.toFixed(1)).join(",")).join(" L")}" fill="none" stroke="${color}" stroke-width="2" stroke-linejoin="round" stroke-linecap="round"/></svg>`;
};
const fbxSmooth = (pts) => pts.reduce((d, q, i) => (i === 0 ? `M${q[0]},${q[1]}` : d + ` C${(pts[i - 1][0] + q[0]) / 2},${pts[i - 1][1]} ${(pts[i - 1][0] + q[0]) / 2},${q[1]} ${q[0]},${q[1]}`), "");
const fbxNice = (m) => { if (m <= 0) return 1; const e = 10 ** Math.floor(Math.log10(m)), f = m / e; return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * e; };

function fbxChart(series, key, color, label) {
  const W = 760, H = 250, L = 46, R = 14, T = 14, B = 28;
  const vals = series.map((x) => x[key] || 0), n = series.length;
  const top = fbxNice(Math.max(1, ...vals));
  const px = (i) => L + (n === 1 ? (W - L - R) / 2 : (i * (W - L - R)) / (n - 1));
  const py = (v) => T + (H - T - B) * (1 - v / top);
  const pts = vals.map((v, i) => [px(i), py(v)]);
  const line = fbxSmooth(pts);
  const area = `${line} L${px(n - 1)},${H - B} L${px(0)},${H - B} Z`;
  const ticks = [0, 0.25, 0.5, 0.75, 1].map((f) => Math.round(top * f));
  const step = Math.max(1, Math.ceil(n / 8));
  return `<div class="fbx-chart" data-key="${key}"><svg viewBox="0 0 ${W} ${H}" class="fbx-svg" role="img" aria-label="${esc(label)}">
    <defs><linearGradient id="fbxg-${key}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${color}" stop-opacity=".32"/><stop offset="1" stop-color="${color}" stop-opacity=".02"/></linearGradient></defs>
    ${ticks.map((t) => `<line x1="${L}" x2="${W - R}" y1="${py(t)}" y2="${py(t)}" class="fbx-grid"/><text x="${L - 8}" y="${py(t) + 4}" text-anchor="end" class="fbx-ax">${t >= 1000 ? (t / 1000).toLocaleString("vi-VN", { maximumFractionDigits: 1 }) + "k" : t}</text>`).join("")}
    <path d="${area}" fill="url(#fbxg-${key})"/><path d="${line}" fill="none" stroke="${color}" stroke-width="2.6" stroke-linejoin="round" stroke-linecap="round"/>
    ${series.map((x, i) => (i % step === 0 || i === n - 1 ? `<text x="${px(i)}" y="${H - 8}" text-anchor="middle" class="fbx-ax">${x.day.slice(8)}/${x.day.slice(5, 7)}</text>` : "")).join("")}
    <line class="fbx-cross" x1="0" x2="0" y1="${T}" y2="${H - B}"/><circle class="fbx-dot" r="5" cx="0" cy="0" fill="${color}"/>
  </svg><div class="fbx-tip hidden"></div></div>`;
}
function fbxHover(box, series, key, label) {
  const svg = $("svg", box), tip = $(".fbx-tip", box), cross = $(".fbx-cross", box), dot = $(".fbx-dot", box);
  const vb = svg.viewBox.baseVal, L = 46, R = 14, n = series.length;
  const top = fbxNice(Math.max(1, ...series.map((x) => x[key] || 0)));
  svg.onmousemove = (e) => {
    const r = svg.getBoundingClientRect(), x = ((e.clientX - r.left) / r.width) * vb.width;
    const i = Math.max(0, Math.min(n - 1, Math.round(n === 1 ? 0 : ((x - L) / (vb.width - L - R)) * (n - 1))));
    const px = L + (n === 1 ? (vb.width - L - R) / 2 : (i * (vb.width - L - R)) / (n - 1)), v = series[i][key] || 0;
    const py = 14 + (vb.height - 14 - 28) * (1 - v / top);
    cross.setAttribute("x1", px); cross.setAttribute("x2", px); cross.style.opacity = 1; dot.setAttribute("cx", px); dot.setAttribute("cy", py); dot.style.opacity = 1;
    tip.innerHTML = `<b>${fbpNum(v)}</b> ${esc(label)}<small>${series[i].day.split("-").reverse().join("/")}</small>`;
    tip.classList.remove("hidden");
    tip.style.left = Math.min(r.width - 150, Math.max(0, (px / vb.width) * r.width - 60)) + "px"; tip.style.top = Math.max(0, (py / vb.height) * r.height - 62) + "px";
  };
  svg.onmouseleave = () => { tip.classList.add("hidden"); cross.style.opacity = 0; dot.style.opacity = 0; };
}

async function viewFbHome() {
  const v = $("#view");
  const st = { days: +(tsSt().fbdays || 14), key: "" };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Tổng quan Fanpage</h1><p id="fbhSub">Đang tải số liệu từ Facebook…</p></div>
    <div class="row" style="gap:8px"><div class="seg" id="fbhDays">${[7, 14, 30].map((d) => `<button data-d="${d}" class="${st.days === d ? "on" : ""}">${d} ngày</button>`).join("")}</div><button class="btn" id="fbhRef" title="Lấy lại số liệu từ Facebook">${icon("refresh", "sm")}</button></div></div>
    <div id="fbhBody"><div class="fbx-skel"><i></i><i></i><i></i><i></i></div></div>`;
  fbpMountBar(() => load(), false);
  const load = async (fresh) => {
    let o;
    try { o = await api("GET", `/fanpage/overview?days=${st.days}${fresh ? "&refresh=1" : ""}&${fbpQ(false)}`); }
    catch (e) { $("#fbhSub").textContent = "Chưa lấy được số liệu"; $("#fbhBody").innerHTML = `<div class="card"><div class="empty">${esc(e.message)}<p class="muted"><a href="#/fbcfg">Kiểm tra kết nối &amp; quyền trong Cài đặt Fanpage</a></p></div></div>`; return; }
    if (!$("#fbhBody")) return;
    const pg = o.page || {}, series = o.series || [], pv = o.prev || {};
    const hasReach = !!o.insights;
    if (!st.key || (st.key === "reach" && !hasReach)) st.key = hasReach ? "reach" : "engagement";
    $("#fbhSub").innerHTML = `${fmtDate(o.from)} – ${fmtDate(o.to)} · so với ${st.days} ngày trước đó · cập nhật ${ago(o.fetched_at)}`;
    const waitTxt = o.oldest_waiting ? `cũ nhất chờ ${ago(o.oldest_waiting).replace(" trước", "")}` : "đã xử lý hết";
    const kpi = (cls, ic, label, val, delta, sub, spark) => `<div class="card fbx-k ${cls}"><div class="fbx-kh"><span class="fbx-ic">${icon(ic)}</span><span>${label}</span></div><div class="fbx-kv">${val}</div><div class="fbx-kf">${delta}<small>${sub}</small></div>${spark || ""}</div>`;
    const reachArr = series.map((x) => x.reach), engArr = series.map((x) => x.engagement);
    const rx = o.breakdown || { reactions: 0, comments: 0, shares: 0 }, rxT = Math.max(1, rx.reactions + rx.comments + rx.shares);
    const hours = o.hours || [], maxH = Math.max(1, ...hours), dow = o.weekdays || [], maxD = Math.max(1, ...dow);
    const best = o.best_hours || [], DOWN = ["T2", "T3", "T4", "T5", "T6", "T7", "CN"];
    const bestDow = dow.indexOf(Math.max(...dow));
    const todo = [];
    todo.push(`<a class="fbx-todo ${o.pending_comments ? "warn" : "ok"}" href="#/posts?tab=queue"><span class="ic">${o.pending_comments ? icon("inbox") : icon("check")}</span><div><b>${o.pending_comments ? `${fbpNum(o.pending_comments)} bình luận chờ trả lời` : "Không còn bình luận chờ"}</b><small>${waitTxt}${o.avg_reply_sec != null ? ` · trả lời TB ${tsDur(o.avg_reply_sec)}` : ""}</small></div>${icon("right", "sm")}</a>`);
    if (o.pending_approval) todo.push(`<a class="fbx-todo warn" href="#/fbposts?s=pending"><span class="ic">${icon("clock")}</span><div><b>${o.pending_approval} bài chờ duyệt</b><small>Quản lý duyệt để bài được đăng</small></div>${icon("right", "sm")}</a>`);
    if (o.failed) todo.push(`<a class="fbx-todo bad" href="#/fbposts?s=failed"><span class="ic">${icon("info")}</span><div><b>${o.failed} bài đăng lỗi</b><small>Bấm để xem lý do và thử lại</small></div>${icon("right", "sm")}</a>`);
    if (!o.pending_approval && !o.failed) todo.push(`<div class="fbx-todo ok static"><span class="ic">${icon("check")}</span><div><b>Không có bài lỗi hay chờ duyệt</b><small>Mọi thứ đang ổn</small></div></div>`);
    const upcoming = (o.upcoming || []).length ? o.upcoming.map((u) => `<a class="fbx-up" href="#/fbnew?id=${u.id}"><span class="t">${vnHm(u.scheduled_at)}<small>${fmtDate(vnDay(u.scheduled_at))}</small></span><span class="m">${esc(u.message || "(Bài viết)")}</span></a>`).join("") : `<div class="fbx-empty-sm">Chưa có bài nào hẹn giờ. <a href="#/fbnew">Soạn bài mới</a></div>`;

    $("#fbhBody").innerHTML = `
      <div class="card fbx-hero" ${pg.cover ? `style="--cover:url('${esc(pg.cover)}')"` : ""}>
        <div class="fbx-hero-bg"></div>
        <div class="fbx-hero-in">
          <div class="fbx-av">${pg.picture ? `<img src="${esc(pg.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.replaceWith(document.createTextNode('${esc((pg.name || "F")[0])}'))">` : esc((pg.name || "F")[0])}</div>
          <div class="fbx-who"><h2>${esc(pg.name || "Fanpage")}</h2><div class="fbx-sub">${pg.category ? esc(pg.category) : "Trang Facebook"}${pg.link ? ` · <a href="${esc(pg.link)}" target="_blank" rel="noopener">Xem trên Facebook ↗</a>` : ""}</div>${pg.about ? `<p>${esc(pg.about)}</p>` : ""}</div>
          <div class="fbx-fol"><b>${fbpNum(pg.followers)}</b><span>người theo dõi</span></div>
          <div class="fbx-acts"><a class="btn primary" href="#/fbnew">${icon("plus", "sm")}Tạo bài viết</a><a class="btn" href="#/posts?tab=queue">${icon("inbox", "sm")}Xử lý bình luận${o.pending_comments ? ` <span class="fbx-n">${o.pending_comments}</span>` : ""}</a><a class="btn" href="#/fbposts">${icon("clock", "sm")}Lịch đăng</a></div>
        </div></div>
      ${o.insights ? "" : `<div class="ts-alert bad" style="margin-top:12px">${icon("info", "sm")}<span>Chưa đọc được lượt tiếp cận từ Facebook: <b>${esc(o.insights_error || "không có dữ liệu")}</b>. Đang hiển thị tương tác từ các bài đăng.${o.insights_missing_permission ? ' Hãy thêm quyền <b>read_insights</b> cho mã Trang (<a href="#/fbcfg">xem hướng dẫn</a>).' : ' <a href="#/fbcfg">Xem chi tiết</a>.'}${(o.insights_detail || []).length ? `<details style="margin-top:4px"><summary>Chi tiết lỗi</summary>${o.insights_detail.map((x) => `<div class="muted" style="font-size:12px">${esc(x)}</div>`).join("")}</details>` : ""}</span></div>`}
      <div class="fbx-kpis">
        ${kpi("k1", "users", "Lượt tiếp cận", hasReach ? fbpNum(o.reach) : "—", hasReach ? fbxDelta(o.reach, pv.reach) : "", hasReach ? "người xem nội dung Trang" : "cần quyền read_insights", hasReach ? fbxSpark(reachArr, "var(--primary)") : "")}
        ${kpi("k2", "star", "Tương tác", fbpNum(o.engagement), fbxDelta(o.engagement, pv.engagement), `trên ${o.post_count} bài đăng`, fbxSpark(engArr, "var(--ok)"))}
        ${kpi("k3", "post", "Bài đã đăng", fbpNum(o.post_count), fbxDelta(o.post_count, pv.posts), o.post_count ? `TB ${fbpNum(Math.round(o.engagement / Math.max(1, o.post_count)))} tương tác/bài` : "chưa có bài trong kỳ", "")}
        ${kpi("k4", "clock", "Phản hồi bình luận", o.avg_reply_sec != null ? tsDur(o.avg_reply_sec) : "—", "", o.replied_count ? `${fbpNum(o.replied_count)} bình luận đã trả lời` : "chưa có dữ liệu", "")}
      </div>
      <div class="fbx-grid">
        <div class="fbx-main">
          <div class="card fbx-card"><div class="fbx-ch"><h3>Hiệu quả theo ngày</h3><div class="seg" id="fbxKey"><button data-k="reach" class="${st.key === "reach" ? "on" : ""}" ${hasReach ? "" : 'disabled title="Cần quyền read_insights"'}>Lượt tiếp cận</button><button data-k="engagement" class="${st.key === "engagement" ? "on" : ""}">Tương tác</button></div></div>
            <div id="fbxChartBox"></div></div>
          <div class="fbx-two">
            <div class="card fbx-card"><div class="fbx-ch"><h3>Cơ cấu tương tác</h3><span class="muted">${fbpNum(rxT === 1 && !o.engagement ? 0 : rx.reactions + rx.comments + rx.shares)} tổng</span></div>
              <div class="fbx-stack">${[["Cảm xúc", rx.reactions, "#6366f1", "👍"], ["Bình luận", rx.comments, "#10b981", "💬"], ["Chia sẻ", rx.shares, "#f59e0b", "↗"]].map(([l, n, c]) => `<i style="width:${(100 * n) / rxT}%;background:${c}" title="${l}: ${fbpNum(n)}"></i>`).join("")}</div>
              <div class="fbx-legend">${[["Cảm xúc", rx.reactions, "#6366f1", "👍"], ["Bình luận", rx.comments, "#10b981", "💬"], ["Chia sẻ", rx.shares, "#f59e0b", "↗"]].map(([l, n, c, e]) => `<div><i style="background:${c}"></i><span>${e} ${l}</span><b>${fbpNum(n)}</b><small>${o.engagement ? Math.round((100 * n) / rxT) : 0}%</small></div>`).join("")}</div></div>
            <div class="card fbx-card"><div class="fbx-ch"><h3>Giờ vàng đăng bài</h3><span class="muted">tương tác TB theo giờ đăng</span></div>
              <div class="fbx-hours">${hours.map((x, h) => `<div class="c ${best.includes(h) ? "best" : ""}" title="${h}h: ${x} tương tác TB"><i style="height:${Math.max(x ? 6 : 2, (100 * x) / maxH)}%"></i>${h % 3 === 0 ? `<span>${h}h</span>` : ""}</div>`).join("")}</div>
              <div class="fbx-best">${best.length ? `<span>Nên đăng lúc</span>${best.map((h, i) => `<b class="cp-chip ${i ? "" : "on"}">${String(h).padStart(2, "0")}:00–${String(h).padStart(2, "0")}:59</b>`).join("")}${dow[bestDow] ? `<span>· ngày hiệu quả nhất <b>${DOWN[bestDow]}</b></span>` : ""}` : '<span class="muted">Cần thêm bài đăng để phân tích giờ vàng.</span>'}</div></div>
          </div>
        </div>
        <div class="fbx-side">
          <div class="card fbx-card"><div class="fbx-ch"><h3>Cần xử lý</h3></div>${todo.join("")}</div>
          <div class="card fbx-card"><div class="fbx-ch"><h3>Sắp đăng</h3><a href="#/fbposts" class="muted">Xem lịch ›</a></div>${upcoming}</div>
          <div class="card fbx-card"><div class="fbx-ch"><h3>Bài nổi bật</h3></div>
            ${(o.top_posts || []).length ? o.top_posts.map((p, i) => `<a class="fbx-top" ${p.id ? `href="#/posts?p=${p.id}"` : `href="${esc(p.permalink || "#")}" target="_blank" rel="noopener"`}><span class="rk r${i + 1}">${i + 1}</span>${p.picture ? `<img src="${esc(p.picture)}" alt="" referrerpolicy="no-referrer" onerror="this.remove()">` : `<span class="pthumb">${icon("post")}</span>`}<div><b>${esc(p.message || "(Bài không có chữ)")}</b><small><span>👍 ${fbpNum(p.reactions)}</span><span>💬 ${fbpNum(p.comments)}</span><span>↗ ${fbpNum(p.shares)}</span></small></div></a>`).join("") : '<div class="fbx-empty-sm">Chưa có bài trong kỳ.</div>'}</div>
        </div>
      </div>`;
    const drawChart = () => {
      const key = st.key, color = key === "reach" ? "#6366f1" : "#10b981", label = key === "reach" ? "người tiếp cận" : "tương tác";
      if (!series.length) { $("#fbxChartBox").innerHTML = '<div class="empty">Chưa có dữ liệu theo ngày</div>'; return; }
      $("#fbxChartBox").innerHTML = fbxChart(series, key, color, label);
      fbxHover($(".fbx-chart", $("#fbxChartBox")), series, key, label);
    };
    drawChart();
    $$("#fbxKey button").forEach((b) => (b.onclick = () => { if (b.disabled) return; st.key = b.dataset.k; $$("#fbxKey button").forEach((x) => x.classList.toggle("on", x === b)); drawChart(); }));
  };
  $$("#fbhDays button").forEach((b) => (b.onclick = () => { st.days = +b.dataset.d; tsSave({ fbdays: st.days }); $$("#fbhDays button").forEach((x) => x.classList.toggle("on", x === b)); load(); }));
  $("#fbhRef").onclick = (e) => busy(e.currentTarget, () => load(true));
  S.onRt = (k) => { if (k.has("fb")) load(); };
  await load();
}

/* ================================================================== BÀI VIẾT & LỊCH ĐĂNG */
async function viewFbPosts(params) {
  const v = $("#view");
  const now = new Date(Date.now() + 7 * 3600e3);
  const st = { status: params.get("s") || "", month: now.toISOString().slice(0, 7), d: null };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Bài viết &amp; lịch đăng</h1><p>Mọi bài của Trang: đã đăng, đã lên lịch, chờ duyệt, nháp — bấm một bài đã đăng để xem bình luận</p></div>
    <div class="row" style="gap:8px"><button class="btn" id="fbSync">${icon("refresh", "sm")}Đồng bộ</button><a class="btn primary" href="#/fbnew">${icon("plus", "sm")}Tạo bài viết</a></div></div>
    <div class="fbl-wrap"><div class="card table-card"><div class="card-h"><div class="seg ts-rtabs" id="fblTabs" style="margin:0"></div></div><div id="fblList"></div></div>
      <div class="card ts-pad" id="fblCal"></div></div>`;
  fbpMountBar(() => load());
  const load = async () => {
    const [r, calr] = await Promise.all([api("GET", "/fanpage/posts?" + [st.status ? `status=${st.status}` : "", fbpQ()].filter(Boolean).join("&")).catch((e) => (fail(e), null)), api("GET", `/fanpage/posts?month=${st.month}&${fbpQ()}`).catch(() => null)]);
    if (!r || !$("#fblList")) return;
    const total = Object.values(r.counts).reduce((a, b) => a + b, 0);
    $("#fblTabs").innerHTML = [["", "Tất cả", total], ["published", "Đã đăng"], ["scheduled", "Đã lên lịch"], ["pending", "Chờ duyệt"], ["draft", "Nháp"], ["failed", "Lỗi"], ["rejected", "Bị từ chối"]]
      .filter(([k]) => !["rejected"].includes(k) || r.counts[k]).map(([k, l, n]) => `<button data-s="${k}" class="${st.status === k ? "on" : ""}">${l} <span class="n ${k === "failed" && (n ?? r.counts[k]) ? "bad" : ""}">${n ?? r.counts[k] ?? 0}</span></button>`).join("");
    $$("#fblTabs button").forEach((b) => (b.onclick = () => { st.status = b.dataset.s; load(); }));
    const lead = isManager();
    const thumb = (p) => { const m = (p.media || [])[0]; return m && m.kind === "image" ? `<img src="${esc(m.url)}" alt="">` : m && m.kind === "video" ? `<span class="pthumb">${icon("play")}</span>` : `<span class="pthumb">${icon("post")}</span>`; };
    const when = (p) => p.status === "scheduled" || (p.status === "pending" && p.scheduled_at) ? `${vnHm(p.scheduled_at)} ${fmtDate(vnDay(p.scheduled_at))}` : p.status === "published" ? `${vnHm(p.published_at)} ${fmtDate(vnDay(p.published_at))}` : p.status === "pending" ? `gửi ${ago(p.updated_at)}` : `sửa ${ago(p.updated_at)}`;
    const acts = (p) => {
      const a = [];
      if (p.status === "published") a.push(p.post_id ? `<a class="btn sm" href="#/posts?p=${p.post_id}">Bình luận${p.pending_comments ? ` (${p.pending_comments} chờ)` : ""}</a>` : "", p.permalink ? `<a class="btn sm ghost" href="${esc(p.permalink)}" target="_blank" rel="noopener">Xem</a>` : "");
      if (p.status === "scheduled") a.push(`<a class="btn sm" href="#/fbnew?id=${p.id}">Sửa</a>`, `<button class="btn sm" data-act="now" data-id="${p.id}">Đăng ngay</button>`, `<button class="btn sm ghost" data-act="unsched" data-id="${p.id}">Hủy hẹn</button>`);
      if (p.status === "pending") a.push(lead ? `<button class="btn sm primary" data-act="approve" data-id="${p.id}">Duyệt</button><button class="btn sm" data-act="reject" data-id="${p.id}">Từ chối</button>` : "", `<a class="btn sm ghost" href="#/fbnew?id=${p.id}">Xem</a>`);
      if (p.status === "draft" || p.status === "rejected") a.push(`<a class="btn sm" href="#/fbnew?id=${p.id}">${p.status === "draft" ? "Tiếp tục soạn" : "Sửa lại"}</a>`, `<button class="btn sm ghost" data-act="del" data-id="${p.id}" title="Xóa">${icon("trash", "sm")}</button>`);
      if (p.status === "failed") a.push(`<button class="btn sm primary" data-act="now" data-id="${p.id}">Thử lại</button>`, `<a class="btn sm" href="#/fbnew?id=${p.id}">Sửa</a>`, `<button class="btn sm ghost" data-act="del" data-id="${p.id}" title="Xóa">${icon("trash", "sm")}</button>`);
      return a.join("");
    };
    $("#fblList").innerHTML = r.items.length ? r.items.map((p) => `<div class="ls"><div class="ls-th">${thumb(p)}</div><div class="tx"><b>${esc((p.message || p.link || "(Chưa có nội dung)").slice(0, 110))}</b><small>${{ photo: `${(p.media || []).length} ảnh`, video: "1 video", link: "Chia sẻ liên kết", text: "Chỉ chữ" }[p.kind] || ""} · ${esc(p.created_by_name || "—")}${p.assignee_name ? ` · phụ trách: ${esc(p.assignee_name)}` : ""}${p.campaign_name ? ` · 🎯 <a href="#/fbcamps?id=${p.campaign_id}">${esc(p.campaign_name)}</a>` : ""}</small>${p.error ? `<small style="color:var(--bad)">⚠ ${esc(p.error)}</small>` : ""}${p.reject_reason && p.status === "rejected" ? `<small style="color:var(--bad)">Lý do: ${esc(p.reject_reason)}</small>` : ""}</div>
      <div class="st">${pill(FBP_PILL[p.status], `${FBP_ICON[p.status]} ${FBP_STATUS[p.status]}`)}${fbpChip(p.page_id)}<small>${when(p)}</small></div><div class="act">${acts(p)}</div></div>`).join("")
      : `<div class="empty">${st.status ? "Không có bài nào ở trạng thái này." : 'Chưa có bài nào soạn trong CRM — bấm <b>Tạo bài viết</b>. Bài đã đăng trên Facebook xem ở <a href="#/posts">Bình luận</a>.'}</div>`;
    $$("[data-act]", $("#fblList")).forEach((b) => (b.onclick = () => rowAct(b)));
    drawCal(calr ? calr.items : []);
  };
  const rowAct = (b) => {
    const id = +b.dataset.id, act = b.dataset.act;
    busy(b, async () => {
      if (act === "now") { await api("POST", `/fanpage/posts/${id}/submit`, { mode: "now" }); toast("Đã gửi đăng lên Facebook"); }
      else if (act === "unsched") { await api("POST", `/fanpage/posts/${id}/unschedule`); toast("Đã hủy hẹn giờ — bài về Nháp"); }
      else if (act === "approve") { const r = await api("POST", `/fanpage/posts/${id}/approve`, {}); toast(r.status === "scheduled" ? "Đã duyệt — bài sẽ đăng đúng giờ hẹn" : r.status === "failed" ? "Đã duyệt nhưng đăng lỗi: " + r.error : "Đã duyệt và đăng"); }
      else if (act === "reject") { const reason = prompt("Lý do từ chối (người soạn sẽ thấy):", ""); if (reason === null) return; await api("POST", `/fanpage/posts/${id}/reject`, { reason }); toast("Đã từ chối bài"); }
      else if (act === "del") { if (!confirm("Xóa bài soạn này?")) return; await api("DELETE", `/fanpage/posts/${id}`); toast("Đã xóa"); }
      await load(); fbpBadge();
    }).catch(fail);
  };

  const drawCal = (items) => {
    const el = $("#fblCal"); if (!el) return;
    const [y, m] = st.month.split("-").map(Number);
    const first = new Date(Date.UTC(y, m - 1, 1)), days = new Date(Date.UTC(y, m, 0)).getUTCDate();
    const lead = (first.getUTCDay() + 6) % 7; // thứ Hai đầu tuần
    const today = new Date(Date.now() + 7 * 3600e3).toISOString().slice(0, 10);
    const by = {};
    items.filter((p) => !["rejected"].includes(p.status)).forEach((p) => { const d = vnDay(p.scheduled_at || p.published_at || p.updated_at); (by[d] ||= []).push(p); });
    const cells = [];
    for (let i = 0; i < lead; i++) cells.push('<div class="calx off"></div>');
    for (let d = 1; d <= days; d++) {
      const key = `${st.month}-${String(d).padStart(2, "0")}`;
      const ev = (by[key] || []).slice(0, 3).map((p) => `<a class="ev ${p.status}" draggable="${["scheduled", "pending", "draft"].includes(p.status)}" data-id="${p.id}" data-t="${vnHm(p.scheduled_at) || "09:00"}" href="#/fbnew?id=${p.id}" title="${esc((p.message || "").slice(0, 80))}">${FBP_ICON[p.status]} ${vnHm(p.scheduled_at || p.published_at)} ${esc((p.message || "Bài viết").slice(0, 18))}</a>`).join("");
      const more = (by[key] || []).length > 3 ? `<small class="muted">+${by[key].length - 3} bài</small>` : "";
      cells.push(`<div class="calx ${key === today ? "today" : ""} ${key < today ? "past" : ""}" data-day="${key}"><b>${d}</b>${ev}${more}</div>`);
    }
    el.innerHTML = `<div class="ts-ch"><h3>Lịch đăng bài — tháng ${m}/${y}</h3><div class="row" style="gap:4px"><button class="btn sm" id="calP">${icon("left", "sm")}</button><button class="btn sm" id="calT">Hôm nay</button><button class="btn sm" id="calN">${icon("right", "sm")}</button></div></div>
      <p class="muted ts-note" style="margin:0 0 8px">Kéo bài hẹn giờ sang ngày khác để đổi lịch · bấm ngày trống để soạn bài cho ngày đó</p>
      <div class="calx-g">${["T2", "T3", "T4", "T5", "T6", "T7", "CN"].map((d) => `<span class="calx-h">${d}</span>`).join("")}${cells.join("")}</div>`;
    const go = (n) => { const d = new Date(Date.UTC(y, m - 1 + n, 1)); st.month = d.toISOString().slice(0, 7); load(); };
    $("#calP").onclick = () => go(-1); $("#calN").onclick = () => go(1); $("#calT").onclick = () => { st.month = today.slice(0, 7); load(); };
    $$(".calx[data-day]", el).forEach((c) => {
      c.onclick = (e) => { if (e.target.closest(".ev")) return; if (c.dataset.day < today) return toast("Không hẹn đăng vào ngày đã qua", true); location.hash = `#/fbnew?d=${c.dataset.day}`; };
      c.ondragover = (e) => { if (c.dataset.day >= today) { e.preventDefault(); c.classList.add("drop"); } };
      c.ondragleave = () => c.classList.remove("drop");
      c.ondrop = async (e) => {
        e.preventDefault(); c.classList.remove("drop");
        if (!st.d) return;
        const when = `${c.dataset.day}T${st.d.t}`;
        try { await api("POST", `/fanpage/posts/${st.d.id}/reschedule`, { scheduled_at: when }); toast(`Đã đổi lịch sang ${fmtDate(c.dataset.day)} ${st.d.t}`); load(); } catch (err) { fail(err); }
      };
    });
    $$(".ev[draggable=true]", el).forEach((a) => (a.ondragstart = (e) => { st.d = { id: +a.dataset.id, t: a.dataset.t }; e.dataTransfer.effectAllowed = "move"; }));
  };
  $("#fbSync").onclick = (e) => busy(e.currentTarget, async () => { const r = await api("POST", "/fb/sync" + (fbpQ() ? "?" + fbpQ() : "")); toast(`Đã đồng bộ ${r.posts} bài, ${r.comments} bình luận`); load(); });
  S.onRt = (k) => { if (k.has("fb")) load(); };
  S.timers.push(setInterval(load, 30000));
  await load();
}

/* ================================================================== TẠO BÀI VIẾT */
async function viewFbNew(params) {
  const v = $("#view");
  const cfg = await fbpSettings(true);
  if (!S.users) S.users = await api("GET", "/users").catch(() => []);
  const lead = isManager();
  const tomorrow = vnLocal(new Date(Date.now() + 86400e3)).slice(0, 10);
  const st = { id: +params.get("id") || null, kind: "photo", message: "", link: "", media: [], when: "now", date: params.get("d") || tomorrow, time: "19:30", first: cfg.default_first_comment || "", assignee: cfg.default_assignee_id || "", device: "pc", panel: "", saved: "", camp: +params.get("camp") || null, campName: "", page: "", pages: [], dirty: false, busy: false, readonly: false };
  let tpls = [];
  if (st.id) {
    try {
      const p = await api("GET", `/fanpage/posts/${st.id}`);
      st.page = p.page_id || "";
      Object.assign(st, { kind: p.kind, message: p.message || "", link: p.link || "", media: p.media || [], first: p.first_comment || "", assignee: p.assignee_id || "", status: p.status, camp: p.campaign_id || st.camp, theme: p.theme || "", campName: p.campaign_name || "" });
      if (p.scheduled_at) { st.when = "schedule"; st.date = vnDay(p.scheduled_at); st.time = vnHm(p.scheduled_at); }
      if (["published", "publishing"].includes(p.status)) st.readonly = true;
    } catch (e) { fail(e); location.hash = "#/fbposts"; return; }
  } else if (params.get("tpl")) {
    tpls = await api("GET", "/fanpage/templates").catch(() => []);
    st.message = tpls.find((t) => t.id === +params.get("tpl"))?.message || "";
  }
  if (st.camp && !st.campName) { try { const cc = await api("GET", `/fanpage/campaigns/${st.camp}`); st.campName = cc.name; st.campTag = cc.hashtag; st.page = cc.page_id || st.page; if (!st.id) { st.first = cc.first_comment || st.first; st.assignee = cc.assignee_id || st.assignee; } } catch { st.camp = null; } }
  if (!st.page) st.page = fbpSel(false) || fbpDefPage() || cfg.page_id || "";
  st.pages = [st.page];
  /* nhiều Page: chỉ với bài mới hoặc bản nháp, không thuộc chiến dịch */
  const canMulti = () => fbpMulti() && !st.camp && !st.readonly && (!st.id || st.status === "draft");
  const pgName = () => fbpPageOf(st.page)?.name || cfg.page_name || "Fanpage";
  const golden = (cfg.golden_hours || "11:30,19:30,20:30").split(",").map((x) => x.trim()).filter((x) => /^\d{1,2}:\d{2}$/.test(x));

  v.innerHTML = `<div class="page-head"><div class="titles"><a href="${st.camp ? `#/fbcamps?id=${st.camp}` : "#/fbposts"}" class="muted ts-back">${icon("left", "sm")}${st.camp ? "Chiến dịch đăng bài" : "Bài viết &amp; lịch đăng"}</a><h1>${st.id ? "Sửa bài viết" : "Tạo bài viết"}</h1><p>Soạn, xem trước và đăng bài lên Fanpage — đăng ngay, hẹn giờ hoặc gửi quản lý duyệt</p></div><div class="row" style="gap:8px"><span class="muted" id="cpSaved" style="font-size:12px"></span></div></div>
    ${st.readonly ? `<div class="ts-alert bad" style="margin-bottom:12px">${icon("info", "sm")}Bài này đã đăng lên Facebook nên không sửa được.</div>` : ""}
    ${cfg.connected === false ? `<div class="ts-alert bad" style="margin-bottom:12px">${icon("info", "sm")}<span>Chưa kết nối Fanpage — vào <a href="#/channels">Kênh kết nối</a> nhập mã truy cập Trang.</span></div>` : ""}
    ${cfg.connected && cfg.permissions && !cfg.permissions.find((x) => x.scope === "pages_manage_posts")?.ok && cfg.permissions.length ? `<div class="ts-alert bad" style="margin-bottom:12px">${icon("info", "sm")}<span>Mã Trang thiếu quyền <b>pages_manage_posts</b> nên chưa đăng được. <a href="#/fbcfg">Xem hướng dẫn</a></span></div>` : ""}
    ${st.camp ? `<div class="ts-alert ok" style="margin-bottom:12px">${icon("target", "sm")}<span>Bài thuộc chiến dịch <b>${esc(st.campName)}</b>${st.campTag ? ` — hashtag <b>${esc(st.campTag)}</b> sẽ tự gắn khi đăng` : ""}.</span></div>` : ""}
    <div class="cp"><div class="card" id="cpForm"></div><div class="card" id="cpPrev" style="position:sticky;top:76px"></div></div>`;

  const msgLen = () => [...st.message].length;
  const slots = () => {
    const out = [], base = new Date(Date.now() + 7 * 3600e3);
    const today = base.toISOString().slice(0, 10), hm = base.toISOString().slice(11, 16);
    golden.forEach((g) => { const t = g.padStart(5, "0"); const day = t > hm ? today : vnLocal(new Date(Date.now() + 86400e3)).slice(0, 10); out.push({ date: day, time: t, label: `${t} ${day === today ? (+t.slice(0, 2) >= 18 ? "tối nay" : "hôm nay") : "mai"}` }); });
    return out;
  };

  /* kéo thả ảnh / video từ máy tính vào cả khung soạn bài; tự chuyển loại bài cho phù hợp */
  const dropMedia = async (files) => {
    if (st.readonly) return;
    const imgs = files.filter((f) => f.type.startsWith("image/")), vids = files.filter((f) => f.type.startsWith("video/"));
    if (vids.length && !imgs.length) {
      if (st.kind !== "video") { if (st.media.length && !confirm("Chuyển sang bài video sẽ bỏ ảnh đã chọn. Tiếp tục?")) return; st.kind = "video"; st.media = []; }
    } else if (imgs.length) {
      if (st.kind !== "photo") { if (st.media.length && !confirm("Chuyển sang bài ảnh sẽ bỏ video đã chọn. Tiếp tục?")) return; st.kind = "photo"; st.media = []; }
    }
    st.dirty = true; drawForm(); drawPrev();
    await uploadFiles(files);
  };
  dropZone($("#cpForm"), dropMedia, { label: "Thả ảnh hoặc video vào đây để thêm vào bài viết (hoặc Ctrl+V để dán ảnh)", accept: (f) => /^(image|video)\//.test(f.type), enabled: () => !st.readonly });

  /* ---------------- form */
  const drawForm = () => {
    const el = $("#cpForm");
    const dis = st.readonly ? "disabled" : "";
    const kinds = [["photo", "🖼️", "Ảnh / Album"], ["video", "🎬", "Video"], ["link", "🔗", "Chia sẻ liên kết"], ["text", "📝", "Chỉ chữ"]];
    const needReview = cfg.require_approval && !lead;
    const accept = st.kind === "video" ? "video/*" : "image/*";
    el.innerHTML = `<h3>Đăng lên Trang</h3>
      <div class="cp-pages">${canMulti() ? `<div class="cp-pgs">${fbpPagesOn().map((p) => `<label class="cp-pgck ${st.pages.includes(p.page_id) ? "on" : ""}"><input type="checkbox" data-pgck="${esc(p.page_id)}" ${st.pages.includes(p.page_id) ? "checked" : ""}>${fbpAv(p, "sm")}<span>${esc(p.name)}</span></label>`).join("")}</div>
        <small class="muted">${st.pages.length > 1 ? `Sẽ đăng lên <b>${st.pages.length} Page</b> — mỗi Page một bài riêng, theo dõi và trả lời bình luận riêng` : "Chọn thêm Page để đăng cùng một nội dung lên nhiều Page"}</small>`
        : fbpMulti() ? `<label class="cp-pgsel">${fbpPageOf(st.page) ? fbpAv(fbpPageOf(st.page), "sm") : ""}<select id="cpPage" ${dis} ${st.camp ? 'disabled title="Bài thuộc chiến dịch nên đăng lên Page của chiến dịch"' : ""}>${fbpPagesOn().map((p) => `<option value="${esc(p.page_id)}" ${p.page_id === st.page ? "selected" : ""}>${esc(p.name)}</option>`).join("")}</select></label>`
        : `<span class="cp-page">${avatar(cfg.page_name || "Fanpage", null, "sm")}${esc(cfg.page_name || "Fanpage")} ✓</span>`}</div>
      <h3>Loại bài</h3><div class="cp-types">${kinds.map(([k, i, l]) => `<button type="button" class="cp-type ${st.kind === k ? "on" : ""}" data-kind="${k}" ${dis}><i>${i}</i>${l}</button>`).join("")}</div>
      <div class="cp-ed"><textarea id="cpTa" class="cp-ta" ${dis} placeholder="Bạn muốn chia sẻ điều gì?" maxlength="${FBP_MAX}">${esc(st.message)}</textarea>
        <div class="cp-tool"><button type="button" class="t" data-p="emoji">😊 Cảm xúc / Biểu tượng</button><button type="button" class="t" data-p="hash"># Hashtag</button><button type="button" class="t" data-p="tpl">📋 Mẫu bài viết</button>
          <button type="button" class="t ai" id="aiW" ${S.me.ai_enabled ? "" : 'disabled title="Chưa bật AI — Kênh kết nối → Trí tuệ nhân tạo"'}>✨ Viết bằng AI</button><button type="button" class="t ai" id="aiR" ${S.me.ai_enabled ? "" : "disabled"}>✨ Viết lại hấp dẫn hơn</button>
          <span class="cnt ${msgLen() > FBP_MAX * 0.95 ? "bad" : ""}" id="cpCnt">${msgLen().toLocaleString("vi-VN")} / ${FBP_MAX.toLocaleString("vi-VN")} ký tự</span></div>
        <div class="rpanel hidden col" data-panel="tpl" id="cpTplList">Đang tải mẫu…</div></div>
      ${st.kind === "link" ? `<label class="ts-fld" style="margin-top:12px">Liên kết cần chia sẻ<input id="cpLink" ${dis} value="${esc(st.link)}" placeholder="https://..."></label>` : ""}
      ${st.kind === "photo" || st.kind === "video" ? `<div class="cp-media" id="cpMedia">${st.media.map((m, i) => `<div class="cp-m" draggable="true" data-i="${i}">${m.kind === "video" ? `<span class="cp-vid">${icon("play")}</span>` : `<img src="${esc(m.url)}" alt="">`}<span class="n">${i + 1}</span>${st.readonly ? "" : `<button type="button" class="x" data-rm="${i}" title="Bỏ">✕</button>`}</div>`).join("")}
        ${Array.from({ length: st.pending || 0 }, () => `<div class="cp-m up"><span class="spin"></span><small>Đang tải…</small></div>`).join("")}${!st.readonly && (st.kind === "photo" ? st.media.length < 10 : st.media.length < 1) ? `<label class="cp-add" id="cpDrop"><span>＋</span><small>${st.kind === "photo" ? "Bấm chọn, kéo thả<br>hoặc Ctrl+V dán ảnh" : "Bấm chọn hoặc<br>kéo thả video (MP4, MOV)"}</small><input type="file" id="cpFile" accept="${accept}" ${st.kind === "photo" ? "multiple" : ""} hidden></label>` : ""}</div>
        <p class="muted ts-note" id="cpUp"></p>` : ""}
      <div class="cp-sec"><h3>Thời điểm đăng</h3><div class="cp-when">
        <button type="button" class="cp-w ${st.when === "now" ? "on" : ""}" data-w="now" ${dis}><b>⚡ Đăng ngay</b>Bài hiện trên Trang ngay khi bấm Đăng</button>
        <button type="button" class="cp-w ${st.when === "schedule" ? "on" : ""}" data-w="schedule" ${dis}><b>🕒 Hẹn giờ đăng</b>CRM tự đăng đúng giờ (từ 2 phút đến 75 ngày tới)</button>
        <button type="button" class="cp-w ${st.when === "review" ? "on" : ""}" data-w="review" ${dis}><b>✋ Gửi quản lý duyệt</b>Quản lý duyệt rồi mới đăng / lên lịch</button></div>
        ${st.when === "schedule" ? `<div class="cp-row"><input type="date" id="cpDate" class="cp-in" value="${esc(st.date)}" min="${vnLocal(new Date()).slice(0, 10)}"><input type="time" id="cpTime" class="cp-in" value="${esc(st.time)}"><span class="muted" style="font-size:12px">Gợi ý giờ vàng:</span>${slots().map((s) => `<button type="button" class="cp-chip ${s.date === st.date && s.time === st.time ? "on" : ""}" data-slot="${s.date}|${s.time}">${s.label}</button>`).join("")}</div>`
          : needReview && st.when === "now" ? `<p class="muted ts-note">Tài khoản của bạn cần quản lý duyệt — bài sẽ được gửi duyệt thay vì đăng ngay.</p>` : ""}
        ${st.when === "review" ? `<div class="cp-row"><span class="muted" style="font-size:12px">Muốn quản lý duyệt xong tự đăng đúng giờ? Chọn ngày giờ:</span><input type="date" id="cpDate" class="cp-in" value="${esc(st.date)}"><input type="time" id="cpTime" class="cp-in" value="${esc(st.time)}"><label class="ts-chk2"><input type="checkbox" id="cpRevT" ${st.revTime ? "checked" : ""}> Hẹn giờ sau khi duyệt</label></div>` : ""}</div>
      <div class="cp-sec"><h3>Sau khi đăng</h3>
        <div class="form"><label>Nhân viên phụ trách bình luận của bài<select id="cpAsg" ${dis}><option value="">— Chưa phân bổ —</option>${(S.users || []).filter((u) => u.active).map((u) => `<option value="${u.id}" ${u.id == st.assignee ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select></label>
          <label class="full">Bình luận đầu tiên của Trang <span class="muted">(tuỳ chọn — vd số hotline, liên kết đặt hàng)</span><input id="cpFirst" ${dis} maxlength="2000" value="${esc(st.first)}" placeholder="Inbox ngay hoặc gọi 099 666 8888 để nhận ưu đãi 👇"></label></div></div>
      <div class="cp-foot"><span class="muted" id="cpSaved2"></span><a class="btn" href="#/fbposts">Hủy</a><button class="btn" id="cpDraft" ${dis}>Lưu nháp</button>
        <button class="btn primary" id="cpGo" ${dis}>${st.when === "schedule" ? "🕒 Hẹn đăng" : st.when === "review" ? "✋ Gửi duyệt" : needReview ? "✋ Gửi duyệt" : "⚡ Đăng ngay"}${canMulti() && st.pages.length > 1 ? ` · ${st.pages.length} Page` : ""}</button></div>`;
    bind();
  };

  const upd = () => { $("#cpCnt").textContent = `${msgLen().toLocaleString("vi-VN")} / ${FBP_MAX.toLocaleString("vi-VN")} ký tự`; drawPrev(); st.dirty = true; };
  const uploadFiles = async (files) => {
    const info = $("#cpUp");
    const okType = (f) => (st.kind === "photo" ? f.type.startsWith("image/") : st.kind === "video" ? f.type.startsWith("video/") : false);
    st.pending = Math.min([...files].filter(okType).length, st.kind === "photo" ? 10 - st.media.length : 1 - st.media.length);
    if (st.pending > 0) drawForm();
    for (const f of [...files]) {
      if (st.kind === "photo" && st.media.length >= 10) break;
      if (st.kind === "video" && st.media.length >= 1) break;
      if (st.kind === "photo" && !f.type.startsWith("image/")) { toast(`${f.name}: chỉ chọn ảnh`, true); continue; }
      if (st.kind === "video" && !f.type.startsWith("video/")) { toast(`${f.name}: chỉ chọn video`, true); continue; }
      info.textContent = `Đang tải lên ${f.name}…`;
      try { const fd = new FormData(); fd.append("file", f, f.name); const r = await api("POST", "/uploads?scope=facebook-post", fd, true); st.media.push({ id: r.id, name: r.name, kind: r.kind, mime: r.mime, size: r.size, url: r.url }); }
      catch (e) { fail(e); }
    }
    st.pending = 0; st.dirty = true; drawForm(); drawPrev();
  };
  const bind = () => {
    const ta = $("#cpTa");
    ta.oninput = () => { st.message = ta.value; upd(); };
    $$("[data-kind]").forEach((b) => (b.onclick = () => { if (st.kind === b.dataset.kind) return; if (st.media.length && !confirm("Đổi loại bài sẽ bỏ ảnh / video đã chọn. Tiếp tục?")) return; st.kind = b.dataset.kind; st.media = []; st.dirty = true; drawForm(); drawPrev(); }));
    $$("[data-p]").forEach((b) => (b.onclick = async () => {
      const name = b.dataset.p;
      if (name === "emoji" || name === "hash") return fbpPop(b, name === "emoji" ? "emo" : "tag", ta, { campTag: st.campTag });
      $$(".rpanel").forEach((x) => x.classList.toggle("hidden", x.dataset.panel !== name || !x.classList.contains("hidden")));
      if (name === "tpl" && !tpls.length) { tpls = await api("GET", "/fanpage/templates").catch(() => []); }
      if (name === "tpl") $("#cpTplList").innerHTML = tpls.length ? tpls.map((t) => `<button type="button" class="tplrow" data-t="${t.id}"><b>${esc(t.name)}</b><small>${esc((t.category || "") + " · " + t.message.slice(0, 80))}</small></button>`).join("") : '<span class="muted">Chưa có mẫu — tạo ở mục <a href="#/fbtpl">Mẫu bài viết</a>.</span>';
      $$("[data-t]", $("#cpTplList")).forEach((r) => (r.onclick = () => { const t = tpls.find((x) => x.id === +r.dataset.t); if (st.message && !confirm("Thay nội dung hiện tại bằng mẫu này?")) return; st.message = t.message; ta.value = t.message; upd(); $(".rpanel[data-panel=tpl]").classList.add("hidden"); }));
    }));
    $("#aiW")?.addEventListener("click", (e) => aiRun(e.currentTarget, "write"));
    $("#aiR")?.addEventListener("click", (e) => aiRun(e.currentTarget, "rewrite"));
    $("#cpLink")?.addEventListener("input", (e) => { st.link = e.target.value; upd(); });
    $("#cpFile")?.addEventListener("change", (e) => { uploadFiles(e.target.files); e.target.value = ""; });
    const drop = $("#cpDrop");
    if (drop) { drop.ondragover = (e) => { e.preventDefault(); drop.classList.add("over"); }; drop.ondragleave = () => drop.classList.remove("over"); drop.ondrop = (e) => { e.preventDefault(); drop.classList.remove("over"); uploadFiles(e.dataTransfer.files); }; }
    $$("[data-rm]").forEach((b) => (b.onclick = () => { st.media.splice(+b.dataset.rm, 1); st.dirty = true; drawForm(); drawPrev(); }));
    let dragI = null;
    $$(".cp-m[draggable]").forEach((m) => { m.ondragstart = () => (dragI = +m.dataset.i); m.ondragover = (e) => e.preventDefault(); m.ondrop = (e) => { e.preventDefault(); const j = +m.dataset.i; if (dragI == null || dragI === j) return; const [x] = st.media.splice(dragI, 1); st.media.splice(j, 0, x); st.dirty = true; drawForm(); drawPrev(); }; });
    $$("[data-w]").forEach((b) => (b.onclick = () => { st.when = b.dataset.w; st.dirty = true; drawForm(); drawPrev(); }));
    $("#cpDate")?.addEventListener("change", (e) => { st.date = e.target.value; drawPrev(); drawForm(); });
    $("#cpTime")?.addEventListener("change", (e) => { st.time = e.target.value; drawPrev(); drawForm(); });
    $("#cpRevT")?.addEventListener("change", (e) => (st.revTime = e.target.checked));
    $$("[data-slot]").forEach((b) => (b.onclick = () => { [st.date, st.time] = b.dataset.slot.split("|"); drawForm(); drawPrev(); }));
    $("#cpAsg")?.addEventListener("change", (e) => { st.assignee = e.target.value; st.dirty = true; });
    $("#cpPage")?.addEventListener("change", (e) => { st.page = e.target.value; st.pages = [st.page]; st.dirty = true; drawForm(); drawPrev(); });
    $$("[data-pgck]").forEach((c) => (c.onchange = () => {
      const id = c.dataset.pgck, on = st.pages.includes(id);
      if (on && st.pages.length === 1) { c.checked = true; return toast("Cần chọn ít nhất một Page", true); }
      st.pages = on ? st.pages.filter((x) => x !== id) : fbpPagesOn().map((p) => p.page_id).filter((x) => x === id || st.pages.includes(x));
      st.page = st.pages[0]; st.dirty = true; drawForm(); drawPrev();
    }));
    $("#cpFirst")?.addEventListener("input", (e) => { st.first = e.target.value; st.dirty = true; });
    $("#cpDraft")?.addEventListener("click", (e) => busy(e.currentTarget, async () => { await save(); toast("Đã lưu nháp"); }));
    $("#cpGo")?.addEventListener("click", (e) => busy(e.currentTarget, go));
  };

  const aiRun = (btn, mode) => busy(btn, async () => {
    let brief = "";
    if (mode === "write" && !st.message.trim()) { brief = prompt("Nhập ý chính cho AI viết bài (vd: khuyến mãi giảm 30% gói Pro đến hết 31/12):", ""); if (!brief) return; }
    else if (mode === "write") brief = prompt("Yêu cầu thêm cho AI (để trống = viết lại từ nội dung hiện có):", "") || "";
    const r = await api("POST", "/fanpage/ai", { mode: st.message.trim() ? "rewrite" : mode, brief, message: st.message });
    st.message = r.text; $("#cpTa").value = r.text; upd(); toast("Đã viết xong — kiểm tra lại trước khi đăng");
  });

  const body = () => ({
    kind: st.kind, message: st.message, link: st.kind === "link" ? st.link : null, media: st.media.map((m) => m.id), first_comment: st.first || null,
    assignee_id: st.assignee ? +st.assignee : null, page_id: st.page || null, campaign_id: st.camp || null, theme: st.theme || null, scheduled_at: st.when === "schedule" || (st.when === "review" && st.revTime) ? `${st.date}T${st.time}` : null,
  });
  const save = async (quiet) => {
    if (st.readonly) return;
    const r = st.id ? await api("PUT", `/fanpage/posts/${st.id}`, body()) : await api("POST", "/fanpage/posts", body());
    if (!st.id) { st.id = r.id; history.replaceState(null, "", `#/fbnew?id=${r.id}`); }
    st.dirty = false; st.saved = new Date().toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" });
    $$("#cpSaved,#cpSaved2").forEach((x) => (x.textContent = `Đã lưu nháp tự động lúc ${st.saved}`));
    return r;
  };
  const go = async () => {
    if (!st.message.trim() && !st.media.length && !st.link) return toast("Bài viết chưa có nội dung", true);
    if (st.kind === "video" && !st.media.length) return toast("Chưa chọn video", true);
    if (st.when === "schedule") {
      if (!st.date || !st.time) return toast("Chọn ngày giờ hẹn đăng", true);
      if (new Date(`${st.date}T${st.time}:00+07:00`) < new Date(Date.now() + 60e3)) return toast("Thời gian hẹn đã qua — chọn giờ trong tương lai", true);
    }
    const r0 = await save();
    const mode = st.when === "schedule" ? "schedule" : st.when === "review" ? "review" : "now";
    const multi = canMulti() && st.pages.length > 1;
    if (mode === "now" && !confirm(multi ? `Đăng bài này lên ${st.pages.length} Page ngay bây giờ?` : "Đăng bài này lên Fanpage ngay bây giờ?")) return;
    if (multi) {
      const m = await api("POST", "/fanpage/posts/multi", { ...body(), id: st.id, page_ids: st.pages, mode });
      st.dirty = false;
      const ok = m.results.filter((x) => x.status !== "failed" && !x.error), bad = m.results.filter((x) => x.status === "failed" || x.error);
      const what = mode === "schedule" ? "đã hẹn giờ" : mode === "review" ? "đã gửi duyệt" : "đã đăng";
      if (bad.length) toast(`${ok.length}/${m.results.length} Page ${what}. Lỗi: ` + bad.map((x) => `${x.page_name} — ${x.error || "lỗi không rõ"}`).join("; "), true);
      else toast(`Đã xử lý ${m.results.length} Page: ${what} cho ${m.results.map((x) => x.page_name).join(", ")}`);
      fbpBadge(); location.hash = bad.length ? "#/fbposts?s=failed" : "#/fbposts";
      return;
    }
    const r = await api("POST", `/fanpage/posts/${st.id}/submit`, { ...body(), mode });
    st.dirty = false;
    if (r.status === "failed") { toast("Facebook từ chối: " + (r.error || "lỗi không rõ"), true); location.hash = "#/fbposts?s=failed"; return; }
    toast(r.status === "published" ? "Đã đăng lên Fanpage" : r.status === "scheduled" ? `Đã hẹn đăng lúc ${vnHm(r.scheduled_at)} ${fmtDate(vnDay(r.scheduled_at))}` : "Đã gửi quản lý duyệt");
    fbpBadge(); location.hash = st.camp ? `#/fbcamps?id=${st.camp}` : "#/fbposts";
  };

  /* ---------------- xem trước kiểu Facebook */
  const drawPrev = () => {
    const el = $("#cpPrev"); if (!el) return;
    const m = st.media.filter((x) => x.kind === "image");
    const grid = m.length === 0 ? "" : m.length === 1 ? `<img class="fbp-one" src="${esc(m[0].url)}" alt="">`
      : `<div class="fbp-g n${Math.min(m.length, 5)}">${m.slice(0, 5).map((x, i) => `<div class="c"><img src="${esc(x.url)}" alt="">${i === 4 && m.length > 5 ? `<span class="more">+${m.length - 5}</span>` : ""}</div>`).join("")}</div>`;
    const vid = st.kind === "video" && st.media[0] ? `<video class="fbp-one" src="${esc(st.media[0].url)}" controls preload="metadata"></video>` : "";
    const link = st.kind === "link" && st.link ? `<div class="fbp-link"><small>${esc((() => { try { return new URL(st.link).host; } catch { return st.link; } })())}</small><b>${esc(st.link)}</b></div>` : "";
    const sub = st.when === "schedule" ? `Lên lịch ${st.date.split("-").reverse().join("/")} lúc ${st.time}` : st.when === "review" ? "Chờ duyệt" : "Vừa xong";
    el.innerHTML = `<div class="pv-head"><h3 style="margin:0">Xem trước</h3><div class="seg" id="pvDev"><button data-d="pc" class="${st.device === "pc" ? "on" : ""}">💻 Máy tính</button><button data-d="mobile" class="${st.device === "mobile" ? "on" : ""}">📱 Điện thoại</button></div></div>
      <div class="fbp ${st.device}"><div class="fbp-h"><span class="av">${esc((pgName() || "FP").split(/\s+/).map((w) => w[0]).join("").slice(0, 2).toUpperCase())}</span><div><b>${esc(pgName())}</b><small>${sub} · 🌏</small></div></div>
      <div class="fbp-t">${st.message.trim() ? hashtagHtml(st.message) : '<span style="color:#8a8d91">Nội dung bài viết sẽ hiện ở đây…</span>'}</div>${grid}${vid}${link}
      <div class="fbp-r"><span>👍❤️ Bạn và 0 người khác</span><span>0 bình luận</span></div><div class="fbp-a"><span>👍 Thích</span><span>💬 Bình luận</span><span>↗ Chia sẻ</span></div>
      ${st.first ? `<div class="fbp-c"><span class="av sm">${esc((pgName() || "FP")[0])}</span><div><b>${esc(pgName())}</b> ${esc(st.first)}</div></div>` : ""}</div>
      <p class="muted pv-note">Xem trước gần đúng giao diện Facebook; bài hẹn giờ nằm ở <b>Bài viết &amp; lịch đăng → Đã lên lịch</b>, sửa / hủy được trước giờ đăng.</p>`;
    $$("#pvDev button").forEach((b) => (b.onclick = () => { st.device = b.dataset.d; drawPrev(); }));
  };

  // tự lưu nháp mỗi 20 giây khi có thay đổi
  S.timers.push(setInterval(async () => { if (st.dirty && !st.readonly && !st.busy && (st.message.trim() || st.media.length || st.link)) { try { await save(true); } catch { /* bỏ qua */ } } }, 20000));
  window.onbeforeunload = null;
  drawForm(); drawPrev();
}

/* ================================================================== MẪU BÀI VIẾT */
async function viewFbTpl() {
  const v = $("#view");
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Mẫu bài viết</h1><p>Lưu sẵn các bài hay dùng (khuyến mãi, chúc lễ, tuyển dụng…) để soạn nhanh</p></div><button class="btn primary" id="tNew">${icon("plus", "sm")}Tạo mẫu</button></div><div id="tBody"></div>`;
  const form = (t, done) => formModal(t ? "Sửa mẫu" : "Tạo mẫu bài viết", [
    { k: "name", label: "Tên mẫu", required: true, full: true }, { k: "category", label: "Nhóm", type: "datalist", options: ["Khuyến mãi", "Chúc lễ / Tết", "Tuyển dụng", "Giới thiệu sản phẩm", "Sự kiện", "Khác"], full: true },
    { k: "message", label: "Nội dung (dùng được emoji, hashtag)", type: "textarea", required: true, full: true },
  ], t || {}, async (d) => { t ? await api("PUT", `/fanpage/templates/${t.id}`, d) : await api("POST", "/fanpage/templates", d); toast("Đã lưu mẫu"); done(); });
  const load = async () => {
    const items = await api("GET", "/fanpage/templates").catch((e) => (fail(e), []));
    if (!$("#tBody")) return;
    const groups = {}; items.forEach((t) => (groups[t.category || "Khác"] ||= []).push(t));
    $("#tBody").innerHTML = items.length ? Object.entries(groups).map(([g, list]) => `<h3 class="ts-gh">${esc(g)} <span class="muted">${list.length}</span></h3><div class="fbt-grid">${list.map((t) => `<div class="card fbt"><b>${esc(t.name)}</b><p>${esc(t.message.slice(0, 220))}${t.message.length > 220 ? "…" : ""}</p><div class="row" style="gap:6px"><a class="btn sm primary" href="#/fbnew?tpl=${t.id}">Dùng mẫu</a><button class="btn sm" data-e="${t.id}">${icon("edit", "sm")}Sửa</button><button class="btn sm ghost" data-d="${t.id}" title="Xóa">${icon("trash", "sm")}</button></div></div>`).join("")}</div>`).join("")
      : `<div class="card"><div class="empty">Chưa có mẫu nào — bấm <b>Tạo mẫu</b>, hoặc <a href="javascript:void 0" id="tSeed">thêm 4 mẫu có sẵn</a> để dùng thử.</div></div>`;
    $$("[data-e]").forEach((b) => (b.onclick = () => form(items.find((x) => x.id === +b.dataset.e), load)));
    $$("[data-d]").forEach((b) => (b.onclick = () => { if (confirm("Xóa mẫu này?")) busy(b, async () => { await api("DELETE", `/fanpage/templates/${b.dataset.d}`); load(); }); }));
    $("#tSeed")?.addEventListener("click", async () => {
      const seed = [
        ["Khuyến mãi cuối năm", "Khuyến mãi", "🎉 KHUYẾN MÃI CUỐI NĂM — GIẢM [..]% 🎉\n\n✅ Ưu đãi 1\n✅ Ưu đãi 2\n✅ Quà tặng kèm\n\n⏰ Áp dụng đến hết [ngày]. Inbox ngay để nhận tư vấn!\n#khuyenmai #cuoinam"],
        ["Chúc mừng năm mới", "Chúc lễ / Tết", "🎊 CHÚC MỪNG NĂM MỚI 🎊\n\n[Tên công ty] kính chúc Quý khách hàng và đối tác một năm mới an khang, thịnh vượng, vạn sự như ý!\n\n🧧 Lịch nghỉ Tết: [..]\n#chucmungnammoi #tet"],
        ["Tuyển dụng", "Tuyển dụng", "📣 TUYỂN DỤNG [VỊ TRÍ]\n\n📍 Địa điểm: [..]\n💰 Thu nhập: [..]\n✅ Yêu cầu: [..]\n\n👉 Gửi CV về email [..] hoặc inbox Fanpage.\n#tuyendung"],
        ["Giới thiệu sản phẩm mới", "Giới thiệu sản phẩm", "✨ RA MẮT [TÊN SẢN PHẨM] ✨\n\n🔹 Điểm nổi bật 1\n🔹 Điểm nổi bật 2\n🔹 Điểm nổi bật 3\n\n🛒 Đặt hàng ngay: [liên kết / số điện thoại]\n#sanphammoi"],
      ];
      for (const [name, category, message] of seed) await api("POST", "/fanpage/templates", { name, category, message });
      toast("Đã thêm 4 mẫu"); load();
    });
  };
  $("#tNew").onclick = () => form(null, load);
  await load();
}

/* ================================================================== CÀI ĐẶT FANPAGE */
async function viewFbCfg() {
  const v = $("#view");
  const lead = isManager();
  if (!S.users) S.users = await api("GET", "/users").catch(() => []);
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Cài đặt Fanpage</h1><p>Kết nối Trang, quyền truy cập, nhân viên phụ trách, bình luận mặc định và tự trả lời</p></div></div><div id="cBody"><div class="card"><div class="empty">Đang kiểm tra kết nối…</div></div></div>`;
  let c = await fbpSettings(true);
  if (!$("#cBody")) return;
  let cfgPage = c.page_id || "";
  const reload = async (pg) => { c = pg ? await api("GET", `/fanpage/settings?page=${encodeURIComponent(pg)}`).catch((e) => (fail(e), c)) : await fbpSettings(true); draw(); };
  const addPage = () => {
    const m = openModal(`<form id="pgf"><div class="m-head"><h2>Thêm Page Facebook</h2><button type="button" class="icon-btn" data-close>${icon("x")}</button></div>
      <div class="m-body"><div id="pgStep"><label class="ts-fld">Mã truy cập <span class="muted">(mã người dùng dài hạn — thêm nhiều Page một lúc — hoặc mã Trang)</span><textarea id="pgTok" rows="3" placeholder="EAAB..." autocomplete="off" spellcheck="false"></textarea></label>
        <p class="muted ts-note">Lấy trong <b>Meta Graph API Explorer</b>: chọn ứng dụng → <i>Generate Access Token</i> với các quyền pages_show_list, pages_manage_posts, pages_read_engagement, pages_manage_engagement, pages_messaging, read_insights → dùng <i>Access Token Debugger → Extend</i> để được mã dài hạn. Mã chỉ lưu trên máy chủ của bạn, không hiện lại trên giao diện.</p></div></div>
      <div class="m-foot"><button type="button" class="btn" data-close>Hủy</button><button class="btn primary" id="pgNext">Tìm Page</button></div></form>`, true);
    let ticket = null;
    $("#pgTok", m).focus();
    $("#pgf", m).onsubmit = (e) => { e.preventDefault(); $("#pgNext", m).click(); };
    $("#pgNext", m).onclick = (e) => busy(e.currentTarget, async () => {
      if (!ticket) {
        const r = await api("POST", "/fanpage/pages/discover", { token: $("#pgTok", m).value.trim() });
        ticket = r.ticket;
        $("#pgStep", m).innerHTML = `<p style="margin:0 0 10px">Tìm thấy <b>${r.pages.length}</b> Page — chọn Page cần quản lý:</p><div class="fbpg-pick">${r.pages.map((p) => `<label class="fbpg-opt ${p.added ? "added" : ""}"><input type="checkbox" value="${esc(p.page_id)}" ${p.added ? "" : "checked"}>${fbpAv(p, "lg")}<div class="grow"><b>${esc(p.name)}</b><small class="muted">${esc(p.category || "Page")} · ID ${esc(p.page_id)}</small></div>${p.added ? '<span class="fbpg-tag">Đã kết nối — cập nhật mã</span>' : ""}</label>`).join("")}</div>`;
        return;
      }
      const ids = $$("#pgStep input:checked", m).map((x) => x.value);
      if (!ids.length) return toast("Chọn ít nhất một Page", true);
      const r = await api("POST", "/fanpage/pages/add", { ticket, page_ids: ids });
      closeModal(); toast(`Đã kết nối ${r.added} Page`); fbpCheckSoon(); await reload();
    }).then(() => { const n = $("#pgNext", m); if (ticket && n) n.textContent = "Thêm các Page đã chọn"; }).catch(fail);
  };
  const fbpCheckSoon = () => api("POST", "/fanpage/pages/check").then(() => reload()).catch(() => {});
  const pagesCard = () => { const pages = c.pages || []; return `<div class="card ts-pad span2"><div class="ts-ch"><h3>Các Page Facebook đã kết nối <span class="muted">(${pages.length})</span></h3>
      ${lead ? `<div class="row" style="gap:8px"><button class="btn sm" id="pgChk">${icon("refresh", "sm")}Kiểm tra mã</button><button class="btn sm primary" id="pgAdd">${icon("plus", "sm")}Thêm Page</button></div>` : ""}</div>
      ${pages.length ? `<div class="fbpg-list">${pages.map((p) => `<div class="fbpg-card ${p.active ? "" : "off"}">${fbpAv(p, "lg")}<div class="grow"><div class="fbpg-n"><b>${esc(p.name)}</b>${p.is_default ? '<span class="fbpg-tag ok">Mặc định</span>' : ""}${p.active ? "" : '<span class="fbpg-tag">Đang tắt</span>'}${p.check_error ? '<span class="fbpg-tag bad">Lỗi mã</span>' : ""}</div>
          <small class="muted">ID ${esc(p.page_id)}${p.category ? " · " + esc(p.category) : ""}</small>${p.check_error ? `<small class="fbpg-err">${esc(p.check_error)} — dán lại mã mới bằng nút Thêm Page</small>` : ""}</div>
          ${lead ? `<div class="fbpg-act">${!p.is_default && p.active ? `<button class="btn sm" data-pdef="${p.id}">Đặt mặc định</button>` : ""}<button class="btn sm" data-ptog="${p.id}" data-on="${p.active ? 1 : 0}">${p.active ? "Tắt" : "Bật"}</button><button class="btn sm ghost" data-pdel="${p.id}" title="Gỡ Page">${icon("trash", "sm")}</button></div>` : ""}</div>`).join("")}</div>`
        : `<div class="empty"><p><b>Chưa kết nối Page nào.</b></p><p class="muted">Bấm <b>Thêm Page</b> và dán mã truy cập từ Meta.</p></div>`}
      <p class="muted ts-note" style="margin:10px 0 0">Mỗi Page có bài viết, bình luận, chiến dịch và tin nhắn riêng; bài đăng và tin trả lời luôn dùng đúng mã của Page đó. Tắt một Page để ngừng đồng bộ / đăng bài mà vẫn giữ dữ liệu.</p></div>`; };
  let rules = (c.autoreply_rules || []).map((r) => ({ ...r }));
  const dis = lead ? "" : "disabled";
  const draw = () => {
    $("#cBody").innerHTML = `<div class="fbc-grid">
      ${pagesCard()}
      <div class="card ts-pad"><div class="ts-ch"><h3>Quyền của Page</h3>${(c.pages || []).length > 1 ? `<select id="cfgPg" style="max-width:220px">${(c.pages || []).filter((p) => p.active).map((p) => `<option value="${esc(p.page_id)}" ${p.page_id === (c.page_id || cfgPage) ? "selected" : ""}>${esc(p.name)}</option>`).join("")}</select>` : ""}</div>
        ${c.connected ? `<div class="fbc-page">${avatar(c.page_name || "Fanpage", null, "")}<div><b>${esc(c.page_name || "Fanpage")}</b><small class="muted">ID ${esc(c.page_id || "—")}</small></div>${c.error ? pill("lost", "Mã lỗi") : pill("won", "Đã kết nối")}</div>${c.error ? `<div class="ts-alert bad" style="margin-top:10px">${icon("info", "sm")}${esc(c.error)}</div>` : ""}` : `<div class="ts-alert bad">${icon("info", "sm")}Chưa kết nối — nhập mã truy cập Trang trong <a href="#/channels">Kênh kết nối → Facebook Messenger</a>.</div>`}
        <h3 style="margin:16px 0 8px;font-size:13.5px">Quyền của mã Trang</h3>
        ${(c.permissions || []).map((p) => `<div class="fbc-perm ${p.ok ? "ok" : "no"}"><span>${p.ok ? "✓" : "✕"}</span><div><b>${esc(p.label)}</b><small>${esc(p.scope)}</small></div></div>`).join("") || '<p class="muted">Chưa đọc được quyền.</p>'}
        <p class="muted ts-note">Quyền thiếu thì bật trong Meta for Developers (App Review), rồi lấy lại mã Trang. <b>pages_manage_posts</b> để đăng bài, <b>read_insights</b> để xem Tổng quan đầy đủ.</p>
        ${c.public_url ? "" : `<div class="ts-alert bad">${icon("info", "sm")}Chưa đặt <code>PUBLIC_URL</code> (https://tên-miền) trong .env — Facebook sẽ không tải được ảnh / video để đăng.</div>`}</div>
      <div class="card ts-pad"><div class="ts-ch"><h3>Đăng bài</h3></div>
        <label class="ts-fld">Nhân viên phụ trách bình luận mặc định<select id="cDef" ${dis}><option value="">— Chưa phân bổ —</option>${(S.users || []).filter((u) => u.active).map((u) => `<option value="${u.id}" ${u.id == c.default_assignee_id ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select></label>
        <label class="ts-fld">Bình luận đầu tiên mặc định của Trang<input id="cFirst" ${dis} value="${esc(c.default_first_comment || "")}" placeholder="Inbox ngay hoặc gọi ... để nhận ưu đãi 👇"></label>
        <label class="ts-fld">Giờ vàng gợi ý khi hẹn giờ <span class="muted">(giờ:phút, cách nhau dấu phẩy)</span><input id="cGold" ${dis} value="${esc(c.golden_hours)}"></label>
        <label class="ts-chk2" style="margin-top:6px"><input type="checkbox" id="cApr" ${c.require_approval ? "checked" : ""} ${dis}> Nhân viên đăng bài phải được quản lý duyệt</label></div>
      <div class="card ts-pad span2"><div class="ts-ch"><h3>Tự trả lời bình luận theo từ khóa</h3><label class="ts-chk2"><input type="checkbox" id="cAuto" ${c.autoreply_on ? "checked" : ""} ${dis}> Bật</label></div>
        <p class="muted ts-note" style="margin:0 0 10px">Khi bình luận mới của khách (trong 15 phút) chứa một từ khóa, Trang tự trả lời công khai bằng nội dung mẫu và đánh dấu bình luận là đã trả lời. Dùng <code>{ten}</code> để chèn tên khách. Quy tắc đứng trước được ưu tiên.</p>
        <div id="cRules">${rules.map((r, i) => `<div class="fbc-rule"><input data-k="${i}" ${dis} value="${esc(r.keywords)}" placeholder="Từ khóa, cách nhau dấu phẩy: giá, bao nhiêu, price"><input data-r="${i}" ${dis} value="${esc(r.reply)}" placeholder="Nội dung trả lời: Dạ {ten} ơi, em đã nhắn giá cho mình qua tin nhắn ạ 💌"><button class="btn sm ghost" data-x="${i}" ${dis}>${icon("x", "sm")}</button></div>`).join("") || '<p class="muted">Chưa có quy tắc.</p>'}</div>
        ${lead ? `<div class="row" style="gap:8px;margin-top:10px"><button class="btn sm" id="cAdd">${icon("plus", "sm")}Thêm quy tắc</button></div>` : ""}</div>
      </div>
      ${lead ? `<div class="row" style="justify-content:flex-end;margin-top:14px"><button class="btn primary" id="cSave">Lưu cài đặt</button></div>` : '<p class="muted ts-note">Chỉ quản lý hoặc trưởng nhóm được đổi cài đặt.</p>'}`;
    $("#pgAdd")?.addEventListener("click", addPage);
    $("#pgChk")?.addEventListener("click", (e) => busy(e.currentTarget, async () => { await api("POST", "/fanpage/pages/check"); toast("Đã kiểm tra mã truy cập các Page"); await reload(); }));
    $("#cfgPg")?.addEventListener("change", (e) => { cfgPage = e.target.value; reload(cfgPage); });
    $$("[data-pdef]").forEach((b) => (b.onclick = () => busy(b, async () => { await api("PUT", `/fanpage/pages/${b.dataset.pdef}`, { is_default: true }); toast("Đã đặt Page mặc định"); await reload(); })));
    $$("[data-ptog]").forEach((b) => (b.onclick = () => busy(b, async () => { await api("PUT", `/fanpage/pages/${b.dataset.ptog}`, { active: b.dataset.on !== "1" }); await reload(); })));
    $$("[data-pdel]").forEach((b) => (b.onclick = async () => {
      const p = (c.pages || []).find((x) => x.id == b.dataset.pdel);
      if (!confirm(`Gỡ Page "${p?.name}"?\nBài viết, bình luận, hội thoại đã có vẫn được giữ, nhưng CRM sẽ không đồng bộ / đăng / trả lời cho Page này nữa.`)) return;
      try { await api("DELETE", `/fanpage/pages/${b.dataset.pdel}`); } catch (e) { if (/hẹn giờ|chờ duyệt/.test(e.message) && confirm(e.message + "\n\nVẫn gỡ?")) await api("DELETE", `/fanpage/pages/${b.dataset.pdel}?force=1`).catch(fail); else if (!/hẹn giờ|chờ duyệt/.test(e.message)) fail(e); else return; }
      toast("Đã gỡ Page"); await reload();
    }));
    $$("[data-k]").forEach((i) => (i.oninput = () => (rules[+i.dataset.k].keywords = i.value)));
    $$("[data-r]").forEach((i) => (i.oninput = () => (rules[+i.dataset.r].reply = i.value)));
    $$("[data-x]").forEach((b) => (b.onclick = () => { rules.splice(+b.dataset.x, 1); draw(); }));
    $("#cAdd")?.addEventListener("click", () => { rules.push({ keywords: "", reply: "" }); draw(); });
    $("#cSave")?.addEventListener("click", (e) => busy(e.currentTarget, async () => {
      await api("PUT", "/fanpage/settings", {
        default_assignee_id: $("#cDef").value ? +$("#cDef").value : null, default_first_comment: $("#cFirst").value, golden_hours: $("#cGold").value,
        require_approval: $("#cApr").checked, autoreply_on: $("#cAuto").checked, autoreply_rules: rules,
      });
      toast("Đã lưu cài đặt Fanpage"); await fbpSettings(true);
    }));
  };
  draw();
}

/* ================================================================== CHIẾN DỊCH ĐĂNG BÀI */
const FBC_GOAL = { awareness: ["📣", "Tăng nhận diện"], sales: ["🛒", "Bán hàng"], engage: ["💬", "Tăng tương tác"], recruit: ["🧑‍💼", "Tuyển dụng"], event: ["🎉", "Sự kiện"] };
const FBC_STATUS = { draft: ["Nháp", "low"], running: ["Đang chạy", "won"], ended: ["Đã kết thúc", "lost"] };
const FBC_DOW = [["1", "T2"], ["2", "T3"], ["3", "T4"], ["4", "T5"], ["5", "T6"], ["6", "T7"], ["0", "CN"]];
const fbcDate = (d) => (d ? fmtDate(d) : "…");

async function viewFbCamps(params) {
  if (params.get("new")) return fbcWizard();
  if (params.get("id")) return fbcDetail(+params.get("id"));
  const v = $("#view");
  const lead = isManager();
  const st = { f: "" };
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Chiến dịch đăng bài</h1><p>Lập kế hoạch cả chuỗi bài cho một mục tiêu: chọn ngày giờ đăng, để AI soạn nội dung, theo dõi hiệu quả cả chiến dịch</p></div>
    <div class="row" style="gap:8px"><a class="btn primary" href="#/fbcamps?new=1">${icon("plus", "sm")}Tạo chiến dịch</a></div></div><div id="fcBody"><div class="fbx-skel"><i></i><i></i><i></i><i></i></div></div>`;
  fbpMountBar(() => load());
  const load = async () => {
    const list = await api("GET", "/fanpage/campaigns?" + fbpQ()).catch((e) => (fail(e), null));
    if (!list || !$("#fcBody")) return;
    const cnt = (s) => list.filter((c) => !s || c.status === s).length;
    const shown = list.filter((c) => !st.f || c.status === st.f);
    $("#fcBody").innerHTML = `<div class="seg ts-rtabs" id="fcTabs">${[["", "Tất cả"], ["running", "Đang chạy"], ["draft", "Nháp"], ["ended", "Đã kết thúc"]].map(([k, l]) => `<button data-f="${k}" class="${st.f === k ? "on" : ""}">${l} <span class="n">${cnt(k)}</span></button>`).join("")}</div>
      ${shown.length ? `<div class="fbc-cards">${shown.map((c) => {
        const k = c.counts, pct = k.total ? Math.round((100 * k.published) / k.total) : 0, g = FBC_GOAL[c.goal] || FBC_GOAL.engage, s = FBC_STATUS[c.status] || FBC_STATUS.draft;
        return `<a class="card fbc-card" href="#/fbcamps?id=${c.id}"><div class="fbc-top"><span class="fbc-goal">${g[0]} ${g[1]}</span>${fbpChip(c.page_id)}${pill(s[1], s[0])}</div>
          <h3>${esc(c.name)}</h3><div class="fbc-meta">${fbcDate(c.start_date)} – ${fbcDate(c.end_date)}${c.hashtag ? ` · <b>${esc(c.hashtag)}</b>` : ""}</div>
          <div class="fbc-prog"><div class="ts-pb ok"><i style="width:${pct}%"></i></div><small>${k.published}/${k.total} bài đã đăng</small></div>
          <div class="fbc-nums"><span><b>${k.scheduled}</b>đã hẹn</span><span class="${k.need_content ? "warn" : ""}"><b>${k.need_content}</b>cần soạn</span><span class="${k.failed ? "bad" : ""}"><b>${k.failed}</b>lỗi</span></div>
          <div class="fbc-next">${c.next_at ? `🕒 Bài kế tiếp: <b>${vnHm(c.next_at)} ${fmtDate(vnDay(c.next_at))}</b>` : k.total ? (k.published === k.total ? "✓ Đã đăng hết các bài" : "Chưa có bài nào được hẹn giờ") : "Chưa có bài trong chiến dịch"}</div></a>`;
      }).join("")}</div>` : `<div class="card"><div class="empty">${icon("target", "lg")}<p><b>${list.length ? "Không có chiến dịch ở trạng thái này." : "Chưa có chiến dịch đăng bài nào."}</b></p><p class="muted">Ví dụ: <i>Khuyến mãi cuối năm</i> — đăng 3 bài/tuần trong 4 tuần, mỗi bài một chủ đề, AI soạn sẵn nội dung.</p><a class="btn primary" href="#/fbcamps?new=1">${icon("plus", "sm")}Tạo chiến dịch đầu tiên</a></div></div>`}`;
    $$("#fcTabs button").forEach((b) => (b.onclick = () => { st.f = b.dataset.f; load(); }));
  };
  S.onRt = (k) => { if (k.has("fb")) load(); };
  S.timers.push(setInterval(load, 30000));
  await load();
}

/* ---------------- trình tạo chiến dịch: thông tin → lịch đăng → soạn & xem lại */
async function fbcWizard() {
  const v = $("#view");
  const cfg = await fbpSettings(true);
  if (!S.users) S.users = await api("GET", "/users").catch(() => []);
  const today = vnLocal(new Date()).slice(0, 10);
  const plus = (d, n) => { const x = new Date(d + "T00:00:00Z"); x.setUTCDate(x.getUTCDate() + n); return x.toISOString().slice(0, 10); };
  const st = {
    step: 0, name: "", goal: "engage", brief: "", hashtag: "", assignee: cfg.default_assignee_id || "", first: cfg.default_first_comment || "",
    start: plus(today, 1), end: plus(today, 28), days: ["1", "3", "5"], times: ["19:30"], kind: "photo", themes: "Giới thiệu sản phẩm\nKhách hàng nói gì\nMẹo hay cho bạn\nKhuyến mãi & ưu đãi",
    slots: [], gen: false, startNow: false, page: fbpSel(false) || fbpDefPage(),
  };
  const STEPS = ["Thông tin chiến dịch", "Lịch đăng bài", "Soạn nội dung & xem lại"];
  v.innerHTML = `<div class="page-head"><div class="titles"><a href="#/fbcamps" class="muted ts-back">${icon("left", "sm")}Chiến dịch đăng bài</a><h1>Tạo chiến dịch đăng bài</h1><p>Đặt mục tiêu, chọn lịch đăng, soạn cả chuỗi bài rồi xếp lịch một lần</p></div></div>
    <div class="ts-wiz"><ol class="ts-steps" id="fwSteps"></ol><div class="card ts-wbody"><div id="fwBody"></div><div class="ts-wfoot" id="fwFoot"></div></div></div>`;

  const themeList = () => st.themes.split("\n").map((x) => x.trim()).filter(Boolean);
  const gen = () => {
    const out = [], th = themeList();
    const a = new Date(st.start + "T00:00:00Z"), b = new Date(st.end + "T00:00:00Z");
    let n = 0;
    for (let d = new Date(a); d <= b && out.length < 100; d.setUTCDate(d.getUTCDate() + 1)) {
      if (!st.days.includes(String(d.getUTCDay()))) continue;
      const day = d.toISOString().slice(0, 10);
      for (const t of st.times.filter(Boolean).sort()) {
        if (new Date(`${day}T${t}:00+07:00`) < new Date(Date.now() + 120e3)) continue;
        out.push({ date: day, time: t, theme: th.length ? th[n % th.length] : "", message: "", kind: st.kind, media: [], link: "" }); n++;
        if (out.length >= 100) break;
      }
    }
    return out;
  };
  const keep = () => {
    const g = (id) => $(id)?.value;
    if ($("#fwName")) { st.name = g("#fwName"); st.brief = g("#fwBrief"); st.hashtag = g("#fwTag"); st.page = g("#fwPage") || st.page; st.assignee = g("#fwAsg"); st.first = g("#fwFirst"); st.start = g("#fwStart") || st.start; st.end = g("#fwEnd") || st.end; }
    if ($("#fwThemes")) { st.themes = g("#fwThemes"); st.kind = g("#fwKind"); st.times = $$(".fwTime").map((i) => i.value).filter(Boolean); st.days = $$(".fwDay.on").map((b) => b.dataset.d); }
    if ($("#fwSlots")) { $$("[data-sm]").forEach((t) => (st.slots[+t.dataset.sm].message = t.value)); $$("[data-sl]").forEach((t) => (st.slots[+t.dataset.sl].link = t.value)); }
  };
  const redraw = () => { keep(); const sc = $("#fwSlots")?.scrollTop || 0; draw(); if ($("#fwSlots")) $("#fwSlots").scrollTop = sc; };
  const slotUpload = async (i, fs, autoKind) => {
    const sl = st.slots[i];
    keep();
    if (autoKind) {
      const imgs = fs.filter((f) => f.type.startsWith("image/")), vids = fs.filter((f) => f.type.startsWith("video/"));
      const want = vids.length && !imgs.length ? "video" : "photo";
      if (sl.kind !== want) { if (sl.media.length && !confirm("Đổi loại bài sẽ bỏ ảnh / video đã chọn. Tiếp tục?")) return; sl.kind = want; sl.media = []; }
    }
    const ok = fs.filter((f) => (sl.kind === "photo" ? f.type.startsWith("image/") : f.type.startsWith("video/")));
    sl.up = Math.min(ok.length, sl.kind === "photo" ? 10 - sl.media.length : 1 - sl.media.length);
    if (sl.up <= 0) { sl.up = 0; return toast(sl.kind === "photo" ? "Bài ảnh chỉ nhận ảnh (tối đa 10)" : "Bài video chỉ nhận 1 video", true); }
    redraw();
    const add = await fbpUploadMany(ok, sl.kind, sl.media.length, null);
    keep(); sl.up = 0; sl.media.push(...add); redraw();
  };
  const SK = [["photo", "🖼️", "Ảnh"], ["video", "🎬", "Video"], ["text", "📝", "Chữ"], ["link", "🔗", "Liên kết"]];
  const ready = (x) => x.kind === "link" ? /^https?:\/\//i.test(x.link || "") : x.kind === "video" ? x.media.length > 0 : !!(x.message.trim() || x.media.length);
  const slotHtml = (x, i) => `<div class="fbs ${ready(x) ? "ok" : ""}" data-i="${i}">
      <div class="fbs-h"><span class="fbs-n">${i + 1}</span>${x.theme ? `<span class="cp-chip">${esc(x.theme)}</span>` : ""}
        <span class="fbs-when"><input type="date" data-sd="${i}" value="${esc(x.date)}" min="${today}"><input type="time" data-st="${i}" value="${esc(x.time)}"></span>
        <span class="fbs-state ${ready(x) ? "ok" : "need"}">${ready(x) ? "✓ Sẵn sàng" : "Cần nội dung"}</span>
        <button type="button" class="btn sm ghost" data-del="${i}" title="Bỏ bài này">${icon("trash", "sm")}</button></div>
      <div class="fbs-kinds">${SK.map(([k, e, l]) => `<button type="button" class="${x.kind === k ? "on" : ""}" data-sk="${i}|${k}">${e} ${l}</button>`).join("")}</div>
      <textarea data-sm="${i}" rows="${x.kind === "text" ? 4 : 3}" placeholder="Nội dung bài viết… (để trống để soạn sau)">${esc(x.message)}</textarea>
      ${x.kind === "link" ? `<input class="fbs-link" data-sl="${i}" value="${esc(x.link)}" placeholder="Liên kết cần chia sẻ — https://...">` : ""}
      ${x.kind === "photo" || x.kind === "video" ? `<div class="fbs-media">${x.media.map((m, k) => `<div class="cp-m">${m.kind === "video" ? `<span class="cp-vid">${icon("play")}</span>` : `<img src="${esc(m.url)}" alt="">`}<span class="n">${k + 1}</span><button type="button" class="x" data-rm="${i}|${k}" title="Bỏ">✕</button></div>`).join("")}
        ${x.up ? Array.from({ length: x.up }, () => '<div class="cp-m up"><span class="spin"></span><small>Đang tải…</small></div>').join("") : ""}${(x.kind === "photo" ? x.media.length < 10 : x.media.length < 1) ? `<label class="cp-add"><span>＋</span><small>${x.kind === "photo" ? "Thêm ảnh<br>kéo thả / Ctrl+V" : "Chọn / kéo thả<br>video"}</small><input type="file" data-up="${i}" accept="${x.kind === "video" ? "video/*" : "image/*"}" ${x.kind === "photo" ? "multiple" : ""} hidden></label>` : ""}</div>` : ""}
      <div class="fbs-tool"><button type="button" class="t" data-em="${i}">😊 Cảm xúc</button><button type="button" class="t" data-hs="${i}"># Hashtag</button><span class="cnt">${[...x.message].length.toLocaleString("vi-VN")} ký tự</span></div>
    </div>`;
  const canNext = () => (st.step === 0 ? st.name.trim().length > 0 && st.start && st.end && st.end >= st.start : st.step === 1 ? !!gen().length : st.slots.length > 0);
  const drawSteps = () => {
    $("#fwSteps").innerHTML = STEPS.map((l, i) => `<li class="${i === st.step ? "on" : i < st.step ? "done" : ""}" data-go="${i}"><b>${i < st.step ? "✓" : i + 1}</b><span>${l}</span></li>`).join("");
    $$("#fwSteps li").forEach((li) => (li.onclick = () => { const i = +li.dataset.go; if (i < st.step) { keep(); st.step = i; draw(); } }));
  };
  const drawFoot = () => {
    const last = st.step === 2;
    $("#fwFoot").innerHTML = `${st.step ? `<button class="btn" id="fwBack">${icon("left", "sm")}Quay lại</button>` : `<a class="btn" href="#/fbcamps">Hủy</a>`}<span class="grow"></span>
      ${last ? `<label class="ts-chk2"><input type="checkbox" id="fwNow" ${st.startNow ? "checked" : ""}> Lên lịch ngay các bài đã có nội dung</label><button class="btn primary" id="fwGo">${icon("check", "sm")}Tạo chiến dịch (${st.slots.length} bài)</button>`
        : `<button class="btn primary" id="fwNext" ${canNext() ? "" : "disabled"}>Tiếp tục${icon("right", "sm")}</button>`}`;
    $("#fwBack")?.addEventListener("click", () => { keep(); st.step--; draw(); });
    $("#fwNext")?.addEventListener("click", () => {
      keep(); if (!canNext()) return;
      if (st.step === 1 && (!st.gen || st.dirtyPlan)) { st.slots = gen(); st.gen = true; st.dirtyPlan = false; }
      st.step++; draw();
    });
    $("#fwNow")?.addEventListener("change", (e) => (st.startNow = e.target.checked));
    $("#fwGo")?.addEventListener("click", (e) => busy(e.currentTarget, create));
  };
  const create = async () => {
    keep();
    if (st.slots.some((s) => !s.date || !s.time)) return toast("Có bài chưa chọn ngày giờ", true);
    const body = {
      name: st.name, goal: st.goal, description: st.brief, page_id: st.page || null, start_date: st.start, end_date: st.end, hashtag: st.hashtag, assignee_id: st.assignee ? +st.assignee : null, first_comment: st.first || null,
      kind: st.kind, plan: { days: st.days, times: st.times, themes: themeList() },
      slots: st.slots.map((s) => ({ scheduled_at: `${s.date}T${s.time}`, message: s.message || null, theme: s.theme || null, kind: s.kind || st.kind, media: s.media.map((m) => m.id), link: s.kind === "link" ? s.link || null : null })),
    };
    const c = await api("POST", "/fanpage/campaigns", body);
    let msg = `Đã tạo chiến dịch với ${st.slots.length} bài`;
    if (st.startNow) { const r = await api("POST", `/fanpage/campaigns/${c.id}/start`); msg += ` — đã ${r.review ? "gửi duyệt" : "lên lịch"} ${r.scheduled} bài${r.need_content ? `, ${r.need_content} bài còn cần soạn` : ""}`; }
    toast(msg); fbpBadge();
    location.hash = `#/fbcamps?id=${c.id}`;
  };
  const aiFill = async (btn, onlyEmpty = true) => {
    keep();
    const idx = st.slots.map((s, i) => i).filter((i) => !onlyEmpty || !st.slots[i].message.trim());
    if (!idx.length) return toast("Tất cả bài đã có nội dung", true);
    if (!st.brief.trim()) { const b = prompt("Mô tả ngắn sản phẩm / ưu đãi để AI viết đúng nội dung (vd: Gói CRM Pro giảm 30%, tặng cài đặt miễn phí):", ""); if (!b) return; st.brief = b; }
    let done = 0;
    for (let i = 0; i < idx.length; i += 15) {
      const part = idx.slice(i, i + 15);
      btn.textContent = `AI đang viết… ${done}/${idx.length}`;
      const r = await api("POST", "/fanpage/campaigns/ai-plan", { name: st.name, goal: st.goal, brief: st.brief, themes: part.map((k) => st.slots[k].theme) });
      part.forEach((k, j) => (st.slots[k].message = r.posts[j] || ""));
      done += part.length;
    }
    toast(`AI đã soạn ${done} bài — hãy đọc lại và chỉnh trước khi lên lịch`); draw();
  };

  const draw = () => {
    drawSteps();
    const b = $("#fwBody");
    if (st.step === 0) {
      b.innerHTML = `<div class="ts-wh"><h2>Thông tin chiến dịch</h2><p class="muted">Tên, mục tiêu và khoảng thời gian chạy.</p></div>
        <div class="form"><label class="full">Tên chiến dịch <b style="color:var(--bad)">*</b><input id="fwName" maxlength="200" value="${esc(st.name)}" placeholder="VD: Khuyến mãi cuối năm 2026" autofocus></label>
          <div class="full"><div class="ts-lbl">Mục tiêu</div><div class="fbc-goals">${Object.entries(FBC_GOAL).map(([k, [i, l]]) => `<button type="button" class="cp-type ${st.goal === k ? "on" : ""}" data-goal="${k}"><i>${i}</i>${l}</button>`).join("")}</div></div>
          <label class="full">Mô tả / thông tin để AI soạn bài <span class="muted">(sản phẩm, ưu đãi, đối tượng khách)</span><textarea id="fwBrief" rows="3" placeholder="VD: Gói CRM Pro giảm 30% đến hết 31/12, tặng cài đặt & đào tạo miễn phí. Khách hàng là chủ cửa hàng, spa, phòng khám.">${esc(st.brief)}</textarea></label>
          <label>Ngày bắt đầu<input type="date" id="fwStart" value="${esc(st.start)}" min="${today}"></label><label>Ngày kết thúc<input type="date" id="fwEnd" value="${esc(st.end)}" min="${esc(st.start)}"></label>
          ${fbpMulti() ? `<label class="full">Đăng lên Page<select id="fwPage">${fbpPagesOn().map((p) => `<option value="${esc(p.page_id)}" ${p.page_id === st.page ? "selected" : ""}>${esc(p.name)}</option>`).join("")}</select></label>` : ""}
          <label>Hashtag chiến dịch <span class="muted">(tự gắn cuối mỗi bài)</span><input id="fwTag" value="${esc(st.hashtag)}" placeholder="#KhuyenMaiCuoiNam"></label>
          <label>Nhân viên phụ trách bình luận<select id="fwAsg"><option value="">— Chưa phân bổ —</option>${(S.users || []).filter((u) => u.active).map((u) => `<option value="${u.id}" ${u.id == st.assignee ? "selected" : ""}>${esc(u.name)}</option>`).join("")}</select></label>
          <label class="full">Bình luận đầu tiên của Trang (áp dụng mọi bài, tuỳ chọn)<input id="fwFirst" maxlength="2000" value="${esc(st.first)}" placeholder="Inbox ngay hoặc gọi 099 666 8888 để nhận ưu đãi 👇"></label></div>`;
      $("#fwName").oninput = (e) => { st.name = e.target.value; drawFoot(); };
      $$("[data-goal]").forEach((x) => (x.onclick = () => { keep(); st.goal = x.dataset.goal; draw(); }));
      ["#fwStart", "#fwEnd"].forEach((i) => ($(i).onchange = () => { keep(); st.dirtyPlan = true; drawFoot(); }));
    } else if (st.step === 1) {
      const n = gen().length;
      b.innerHTML = `<div class="ts-wh"><h2>Lịch đăng bài</h2><p class="muted">Chọn thứ trong tuần và giờ đăng — hệ thống xếp sẵn các bài từ ${fbcDate(st.start)} đến ${fbcDate(st.end)}.</p></div>
        <div class="form"><div class="full"><div class="ts-lbl">Đăng vào các ngày</div><div class="fbc-dows">${FBC_DOW.map(([d, l]) => `<button type="button" class="fwDay cp-chip ${st.days.includes(d) ? "on" : ""}" data-d="${d}">${l}</button>`).join("")}</div></div>
          <div class="full"><div class="ts-lbl">Giờ đăng <span class="muted">(tối đa 3 khung giờ mỗi ngày — gợi ý giờ vàng: ${esc(cfg.golden_hours || "11:30,19:30,20:30")})</span></div>
            <div class="fbc-times">${st.times.map((t, i) => `<span class="fbc-time"><input type="time" class="fwTime" value="${esc(t)}">${st.times.length > 1 ? `<button type="button" data-rt="${i}" title="Bỏ">✕</button>` : ""}</span>`).join("")}${st.times.length < 3 ? `<button type="button" class="btn sm" id="fwAddT">${icon("plus", "sm")}Thêm giờ</button>` : ""}</div></div>
          <label>Loại bài mặc định<select id="fwKind">${opts({ photo: "Ảnh / Album", video: "Video", link: "Chia sẻ liên kết", text: "Chỉ chữ" }, st.kind)}</select></label>
          <label class="full">Chủ đề các bài <span class="muted">(mỗi dòng một chủ đề, xoay vòng theo thứ tự)</span><textarea id="fwThemes" rows="5">${esc(st.themes)}</textarea></label></div>
        <div class="ts-alert ${n ? "ok" : "bad"}" style="margin-top:12px">${icon(n ? "check" : "info", "sm")}<span id="fwCount">${n ? `Sẽ xếp <b>${n} bài</b> trong chiến dịch` + (n >= 100 ? " (tối đa 100 bài)" : "") : "Chưa xếp được bài nào — chọn ít nhất 1 ngày, 1 giờ và khoảng thời gian trong tương lai."}</span></div>`;
      const upd = () => { keep(); st.dirtyPlan = true; const m = gen().length; $("#fwCount").innerHTML = m ? `Sẽ xếp <b>${m} bài</b> trong chiến dịch` : "Chưa xếp được bài nào — chọn ít nhất 1 ngày, 1 giờ và khoảng thời gian trong tương lai."; $("#fwCount").parentElement.className = "ts-alert " + (m ? "ok" : "bad"); drawFoot(); };
      $$(".fwDay").forEach((x) => (x.onclick = () => { x.classList.toggle("on"); upd(); }));
      $$(".fwTime").forEach((x) => (x.onchange = upd)); $("#fwThemes").oninput = upd; $("#fwKind").onchange = upd;
      $("#fwAddT")?.addEventListener("click", () => { keep(); st.times.push("11:30"); st.dirtyPlan = true; draw(); });
      $$("[data-rt]").forEach((x) => (x.onclick = () => { keep(); st.times.splice(+x.dataset.rt, 1); st.dirtyPlan = true; draw(); }));
    } else {
      const empty = st.slots.filter((s) => !s.message.trim()).length;
      b.innerHTML = `<div class="ts-wh"><h2>Soạn nội dung &amp; xem lại</h2><p class="muted">${st.slots.length} bài sẽ được tạo. Với mỗi bài: chọn loại bài, soạn nội dung, đính kèm ảnh / video, chèn cảm xúc và hashtag. Bài để trống có thể soạn sau trong chiến dịch.</p></div>
        <div class="fbc-aibar"><button class="btn ai-btn" id="fwAi" ${S.me.ai_enabled ? "" : 'disabled title="Chưa bật AI — Kênh kết nối → Trí tuệ nhân tạo"'}>✨ AI soạn nội dung ${empty === st.slots.length ? "tất cả bài" : `${empty} bài còn trống`}</button><span class="muted">${st.hashtag ? `Hashtag <b>${esc(st.hashtag)}</b> tự gắn khi đăng.` : "Chưa đặt hashtag chiến dịch."}</span></div>
        <div id="fwSlots" class="fbc-slots">${st.slots.map(slotHtml).join("")}</div>`;
      $("#fwAi")?.addEventListener("click", (e) => busy(e.currentTarget, () => aiFill(e.currentTarget)).catch(fail));
      $$("[data-sd]").forEach((x) => (x.onchange = () => (st.slots[+x.dataset.sd].date = x.value)));
      $$("[data-st]").forEach((x) => (x.onchange = () => (st.slots[+x.dataset.st].time = x.value)));
      $$("[data-del]").forEach((x) => (x.onclick = () => { st.slots.splice(+x.dataset.del, 1); redraw(); }));
      $$("[data-sk]").forEach((x) => (x.onclick = () => { const [i, k] = x.dataset.sk.split("|"); const sl = st.slots[+i]; if (sl.kind === k) return; keep(); if (sl.media.length && !confirm("Đổi loại bài sẽ bỏ ảnh / video đã chọn. Tiếp tục?")) return; sl.kind = k; sl.media = []; redraw(); }));
      $$("[data-rm]").forEach((x) => (x.onclick = () => { const [i, k] = x.dataset.rm.split("|"); keep(); st.slots[+i].media.splice(+k, 1); redraw(); }));
      $$("[data-up]").forEach((x) => (x.onchange = () => { const fs = [...x.files]; x.value = ""; slotUpload(+x.dataset.up, fs, false); }));
      $$(".fbs").forEach((card) => dropZone(card, (fs) => slotUpload(+card.dataset.i, fs, true), { label: "Thả ảnh / video vào bài này (hoặc Ctrl+V để dán ảnh)", accept: (f) => /^(image|video)\//.test(f.type) }));
      $$("[data-em]").forEach((x) => (x.onclick = () => fbpPop(x, "emo", $(`[data-sm="${x.dataset.em}"]`))));
      $$("[data-hs]").forEach((x) => (x.onclick = () => fbpPop(x, "tag", $(`[data-sm="${x.dataset.hs}"]`), { campTag: fbpNormTag(st.hashtag) })));
      $$("[data-sm]").forEach((t) => (t.oninput = () => { const i = +t.dataset.sm; st.slots[i].message = t.value; const card = t.closest(".fbs"), ok = ready(st.slots[i]); card.classList.toggle("ok", ok); const stt = $(".fbs-state", card); stt.className = "fbs-state " + (ok ? "ok" : "need"); stt.textContent = ok ? "✓ Sẵn sàng" : "Cần nội dung"; $(".cnt", card).textContent = [...t.value].length.toLocaleString("vi-VN") + " ký tự"; }));
      $$("[data-sl]").forEach((t) => (t.oninput = () => { const i = +t.dataset.sl; st.slots[i].link = t.value; const card = t.closest(".fbs"), ok = ready(st.slots[i]); card.classList.toggle("ok", ok); const stt = $(".fbs-state", card); stt.className = "fbs-state " + (ok ? "ok" : "need"); stt.textContent = ok ? "✓ Sẵn sàng" : "Cần nội dung"; }));
    }
    drawFoot();
  };
  draw();
}

/* ---------------- trang chi tiết chiến dịch */
async function fbcDetail(id) {
  const v = $("#view");
  const lead = isManager();
  v.innerHTML = `<div class="fbx-skel"><i></i><i></i><i></i><i></i></div>`;
  let stats = null;
  const load = async () => {
    let c;
    try { c = await api("GET", `/fanpage/campaigns/${id}`); } catch (e) { fail(e); location.hash = "#/fbcamps"; return; }
    if (!$("#view")) return;
    const k = c.counts, g = FBC_GOAL[c.goal] || FBC_GOAL.engage, s = FBC_STATUS[c.status] || FBC_STATUS.draft;
    const pct = k.total ? Math.round((100 * k.published) / k.total) : 0;
    const sm = {}; (stats?.posts || []).forEach((p) => (sm[p.id] = p));
    const readyToStart = c.posts.filter((p) => ["draft", "rejected"].includes(p.status) && (p.message || (p.media || []).length || p.link)).length;
    v.innerHTML = `<div class="page-head"><div class="titles"><a href="#/fbcamps" class="muted ts-back">${icon("left", "sm")}Chiến dịch đăng bài</a>
        <h1>${esc(c.name)} ${pill(s[1], s[0])}</h1><p>${g[0]} ${g[1]} · ${fbcDate(c.start_date)} – ${fbcDate(c.end_date)}${c.hashtag ? ` · <b>${esc(c.hashtag)}</b>` : ""}${c.assignee_name ? ` · phụ trách bình luận: ${esc(c.assignee_name)}` : ""}</p>${c.description ? `<p class="muted" style="margin-top:4px">${esc(c.description)}</p>` : ""}</div>
        <div class="row" style="gap:8px;flex-wrap:wrap">${readyToStart && c.status !== "ended" ? `<button class="btn primary" id="fcStart">${icon("play", "sm")}Lên lịch ${readyToStart} bài đã soạn</button>` : ""}<a class="btn" href="#/fbnew?camp=${c.id}">${icon("plus", "sm")}Thêm bài</a>${lead ? `<button class="btn" id="fcEdit">${icon("edit", "sm")}Sửa</button>${c.status !== "ended" ? '<button class="btn" id="fcEnd">Kết thúc</button>' : ""}<button class="btn ghost" id="fcDel" title="Xóa chiến dịch">${icon("trash", "sm")}</button>` : ""}</div></div>
      <div class="fbx-kpis">
        <div class="card fbx-k k1"><div class="fbx-kh"><span class="fbx-ic">${icon("post")}</span><span>Tiến độ đăng bài</span></div><div class="fbx-kv">${k.published}<small style="font-size:16px;color:var(--muted)"> / ${k.total}</small></div><div class="ts-pb ok" style="margin-top:6px"><i style="width:${pct}%"></i></div><div class="fbx-kf"><small>${pct}% hoàn thành · ${k.scheduled} đã hẹn · ${k.pending} chờ duyệt</small></div></div>
        <div class="card fbx-k k2"><div class="fbx-kh"><span class="fbx-ic">${icon("star")}</span><span>Tổng tương tác</span></div><div class="fbx-kv">${stats ? fbpNum(stats.engagement) : "…"}</div><div class="fbx-kf"><small>${stats ? (stats.error ? esc(stats.error) : "thích + bình luận + chia sẻ") : "đang lấy từ Facebook"}</small></div></div>
        <div class="card fbx-k k3"><div class="fbx-kh"><span class="fbx-ic">${icon("inbox")}</span><span>Cảm xúc · Bình luận · Chia sẻ</span></div><div class="fbx-kv" style="font-size:22px">${stats ? `👍 ${fbpNum(stats.reactions)} · 💬 ${fbpNum(stats.comments)} · ↗ ${fbpNum(stats.shares)}` : "…"}</div><div class="fbx-kf"><small>${k.published ? `TB ${stats ? fbpNum(Math.round(stats.engagement / k.published)) : "…"} tương tác/bài` : "chưa có bài đăng"}</small></div></div>
        <div class="card fbx-k k4"><div class="fbx-kh"><span class="fbx-ic">${icon("clock")}</span><span>Cần chú ý</span></div><div class="fbx-kv">${k.need_content + k.failed}</div><div class="fbx-kf"><small>${k.need_content} bài cần soạn nội dung · <span ${k.failed ? 'style="color:var(--bad)"' : ""}>${k.failed} lỗi</span></small></div></div>
      </div>
      <div class="card ts-pad"><div class="ts-ch"><h3>Lịch các bài trong chiến dịch</h3><span class="muted">${k.total} bài</span></div>
      ${c.posts.length ? `<div class="fbc-tl">${c.posts.map((p) => {
        const at = p.scheduled_at || p.published_at, m = sm[p.id];
        const need = ["draft", "rejected"].includes(p.status) && !p.message && !(p.media || []).length && !p.link;
        const thumb = (p.media || [])[0];
        return `<div class="fbc-tr ${p.status}"><div class="d"><b>${at ? vnHm(at) : "—"}</b><small>${at ? fmtDate(vnDay(at)) : "chưa hẹn"}</small></div><div class="dot"></div>
          <div class="c">${thumb && thumb.kind === "image" ? `<img src="${esc(thumb.url)}" alt="">` : ""}<div class="t"><div class="h">${pill(FBP_PILL[p.status], `${FBP_ICON[p.status]} ${FBP_STATUS[p.status]}`)}${p.theme ? `<span class="cp-chip">${esc(p.theme)}</span>` : ""}${need ? '<span class="fbc-need">Cần soạn nội dung</span>' : ""}</div>
            <p>${esc((p.message || "").slice(0, 160)) || '<span class="muted">(chưa có nội dung)</span>'}</p>${p.error ? `<small style="color:var(--bad)">⚠ ${esc(p.error)}</small>` : ""}
            ${m ? `<small class="fbc-m"><span>👍 ${fbpNum(m.reactions)}</span><span>💬 ${fbpNum(m.comments)}</span><span>↗ ${fbpNum(m.shares)}</span></small>` : ""}</div>
            <div class="a">${p.status === "published" ? `${p.post_id ? `<a class="btn sm" href="#/posts?p=${p.post_id}">Bình luận${p.pending_comments ? ` (${p.pending_comments})` : ""}</a>` : ""}${p.permalink ? `<a class="btn sm ghost" href="${esc(p.permalink)}" target="_blank" rel="noopener">Xem</a>` : ""}` : `<a class="btn sm ${need ? "primary" : ""}" href="#/fbnew?id=${p.id}">${need ? "Soạn" : "Sửa"}</a>`}</div></div></div>`;
      }).join("")}</div>` : '<div class="empty">Chiến dịch chưa có bài nào — bấm <b>Thêm bài</b>.</div>'}</div>`;
    $("#fcStart")?.addEventListener("click", (e) => busy(e.currentTarget, async () => {
      const r = await api("POST", `/fanpage/campaigns/${id}/start`);
      toast(`Đã ${r.review ? "gửi duyệt" : "lên lịch"} ${r.scheduled} bài${r.need_content ? ` · ${r.need_content} bài còn thiếu nội dung` : ""}${r.past ? ` · ${r.past} bài có giờ hẹn đã qua` : ""}`); fbpBadge(); load();
    }));
    $("#fcEnd")?.addEventListener("click", (e) => { const cancel = confirm("Kết thúc chiến dịch.\n\nBấm OK để đồng thời HỦY HẸN các bài chưa đăng (về Nháp).\nBấm Hủy để chỉ đánh dấu kết thúc và vẫn giữ lịch các bài đã hẹn."); busy(e.currentTarget, async () => { await api("POST", `/fanpage/campaigns/${id}/end`, { cancel_scheduled: cancel }); toast("Đã kết thúc chiến dịch"); load(); }); });
    $("#fcDel")?.addEventListener("click", () => { if (confirm(`Xóa chiến dịch «${c.name}» cùng ${k.total} bài chưa đăng? Không thể hoàn tác.`)) api("DELETE", `/fanpage/campaigns/${id}`).then(() => { toast("Đã xóa chiến dịch"); location.hash = "#/fbcamps"; }).catch(fail); });
    $("#fcEdit")?.addEventListener("click", () => formModal("Sửa chiến dịch", [
      { k: "name", label: "Tên chiến dịch", required: true, full: true }, { k: "goal", label: "Mục tiêu", type: "select", options: Object.fromEntries(Object.entries(FBC_GOAL).map(([a, [i, l]]) => [a, `${i} ${l}`])) },
      { k: "hashtag", label: "Hashtag chiến dịch" }, { k: "start_date", label: "Ngày bắt đầu", type: "date" }, { k: "end_date", label: "Ngày kết thúc", type: "date" },
      { k: "description", label: "Mô tả", type: "textarea", full: true }, { k: "first_comment", label: "Bình luận đầu tiên mặc định", full: true },
    ], { ...c, start_date: c.start_date || "", end_date: c.end_date || "" }, async (d) => { await api("PUT", `/fanpage/campaigns/${id}`, d); toast("Đã lưu chiến dịch"); load(); }));
  };
  S.onRt = (k) => { if (k.has("fb")) load(); };
  S.timers.push(setInterval(() => { if (!$(".modal:not(.hidden)")) load(); }, 30000));
  await load();
  try { stats = await api("GET", `/fanpage/campaigns/${id}/stats`); } catch { stats = { posts: [], engagement: 0, reactions: 0, comments: 0, shares: 0, error: "chưa lấy được số liệu" }; }
  if ($("#view")) load();
}

/* ---------------- Báo cáo CSKH → tab "Bình luận Facebook" (cùng số liệu với Tổng quan và Giám sát) */
function rpTabs(active) {
  return `<div class="seg" style="margin-bottom:14px"><button onclick="location.hash='#/reports'" class="${active === "cases" ? "on" : ""}">${icon("inbox", "sm")}Case hỗ trợ</button><button onclick="location.hash='#/reports?tab=comments'" class="${active === "comments" ? "on" : ""}">${icon("post", "sm")}Bình luận Facebook</button></div>`;
}
async function viewReportComments(params) {
  await fbpSettings();
  const today = ymd(new Date());
  const st = (viewReportComments.st ||= { preset: "7d", mode: "day", day: today, dt_from: today, dt_to: today, monthv: today.slice(0, 7), agent_id: "", status: "", q: "", page: 1 });
  if (params?.get("agent")) st.agent_id = params.get("agent");
  const PRESETS = { today: "Hôm nay", yesterday: "Hôm qua", "7d": "7 ngày", "30d": "30 ngày", month: "Tháng này", lastmonth: "Tháng trước", custom: "Tùy chọn" };
  const v = $("#view");
  v.innerHTML = `<div class="page-head"><div class="titles"><h1>Báo cáo CSKH</h1><p>Xử lý bình luận Fanpage Facebook · hiệu suất từng nhân viên, thời gian phản hồi, bình luận còn tồn</p></div>
      <div class="actions"><button class="btn" id="rcCsv">${icon("download", "sm")}Xuất Excel (CSV)</button></div></div>
    ${rpTabs("comments")}
    <form class="card rp-filter" id="rcf"><div class="card-b">
      <div class="rp-row"><span class="lbl">Thời gian</span><div class="seg" id="rcPreset">${Object.entries(PRESETS).map(([k, l]) => `<button type="button" data-p="${k}" class="${st.preset === k ? "on" : ""}">${l}</button>`).join("")}</div>
        <span class="${st.preset === "custom" ? "" : "hidden"}" id="rcCustom">Từ <input type="date" name="dt_from" value="${st.dt_from}"> đến <input type="date" name="dt_to" value="${st.dt_to}"></span></div>
      <div class="rp-grid">${fbpMulti() ? `<label>Page Facebook${fbpSelHtml("rcPg")}</label>` : ""}<label>Nhân viên<select name="agent_id" id="rcAgent"><option value="">Tất cả nhân viên</option></select></label>
        <label>Trạng thái<select name="status">${opts({ "": "Tất cả", pending: "Chờ xử lý", replied: "Đã trả lời", done: "Đã xử lý (không trả lời)", auto: "Tự động / trực tiếp trên Facebook" }, st.status)}</select></label>
        <label>Tìm<input name="q" value="${esc(st.q)}" placeholder="Nội dung bình luận, tên khách…"></label></div>
      <div class="rp-row" style="justify-content:flex-end;margin:0"><button class="btn primary">${icon("search", "sm")}Xem báo cáo</button></div></div></form>
    <div id="rcOut"><div class="empty"><span class="spin"></span></div></div>`;
  const f = $("#rcf");
  const query = () => { const [a, b] = rangeOf(st); const q = { date_from: a, date_to: b }; for (const k of ["agent_id", "status", "q"]) if (st[k]) q[k] = st[k]; if (fbpSel()) q.pg = fbpSel(); return q; };
  const read = () => { for (const k of ["agent_id", "status", "q"]) st[k] = f[k].value; if (st.preset === "custom") { st.mode = "range"; st.dt_from = f.dt_from.value; st.dt_to = f.dt_to.value; } };
  $$("#rcPreset button").forEach((b) => (b.onclick = () => { st.preset = b.dataset.p; $$("#rcPreset button").forEach((x) => x.classList.toggle("on", x === b)); $("#rcCustom").classList.toggle("hidden", st.preset !== "custom"); if (st.preset !== "custom") { read(); st.page = 1; load(); } }));
  f.onsubmit = (e) => { e.preventDefault(); read(); st.page = 1; load(); };
  fbpBindSel("rcPg", () => { read(); st.page = 1; load(); });
  $("#rcCsv").onclick = (e) => busy(e.currentTarget, async () => {
    read();
    const r = await fetch("/api/reports/comments.csv?" + new URLSearchParams(query()), { headers: { Authorization: "Bearer " + S.token } });
    if (!r.ok) throw new Error("Không xuất được báo cáo");
    const a = document.createElement("a"); a.href = URL.createObjectURL(await r.blob()); a.download = (r.headers.get("content-disposition") || "").match(/filename="([^"]+)"/)?.[1] || "bao-cao-binh-luan.csv"; a.click();
  });
  let filled = false;
  async function load() {
    const d = await api("GET", "/reports/comments?" + new URLSearchParams({ ...query(), page: st.page })).catch(fail);
    if (!d) return;
    if (!filled) { filled = true; $("#rcAgent").innerHTML = (d.all_agents ? '<option value="">Tất cả nhân viên</option>' : "") + d.agents.map((a) => `<option value="${a.id}" ${String(a.id) === String(st.agent_id) ? "selected" : ""}>${esc(a.name)}</option>`).join(""); }
    const k = d.kpi, sla = k.sla_sec;
    const tiles = `<div class="hm-tiles">
      ${hmTile({ icon: "inbox", label: "Bình luận của khách", value: hmNum(k.received), foot: "Trong kỳ báo cáo", tone: "t-indigo" })}
      ${hmTile({ icon: "check", label: "Nhân viên đã xử lý", value: hmNum(k.handled), unit: ` · ${k.replies} lượt trả lời`, foot: k.done ? `${k.done} đánh dấu xong, không trả lời` : "Tính theo lúc xử lý", tone: "t-green" })}
      ${hmTile({ icon: "clock", label: "Đang chờ xử lý", value: hmNum(k.pending), unit: k.overdue ? ` · ${k.overdue} quá hạn` : "", foot: k.pending ? `Lâu nhất ${hmSec(k.oldest_wait_sec)}${k.unassigned ? ` · ${k.unassigned} chưa giao` : ""}` : "Không còn tồn", tone: k.overdue ? "t-bad" : "" })}
      ${hmTile({ icon: "shield", label: "Phản hồi đầu", value: hmSec(k.avg_first_response_sec), foot: k.sla_met_rate != null ? `Đạt hạn ${hmPct(k.sla_met_rate)} (hạn ${hmSec(sla)})` : "Chưa có dữ liệu", tone: k.avg_first_response_sec != null && sla && k.avg_first_response_sec > sla ? "t-bad" : "t-ok" })}
      ${hmTile({ icon: "sparkles", label: "Tự động / trực tiếp", value: hmNum(k.auto), foot: "Trang trả lời tự động hoặc trực tiếp trên Facebook, không qua nhân viên" })}
    </div>`;
    const agents = d.by_agent.length ? `<div class="tbl-wrap"><table class="hm-tbl"><thead><tr><th>Nhân viên</th><th class="r">Đã xử lý</th><th class="r">Lượt trả lời</th><th class="r">Đánh dấu xong</th><th class="r">Phản hồi đầu</th><th class="r">Đang chờ</th><th class="r">Quá hạn</th></tr></thead><tbody>
      ${d.by_agent.map((a) => `<tr><td><div class="hm-ag">${avatar(a.agent_name, null, "sm")}<b>${esc(a.agent_name)}</b></div></td><td class="r"><b>${a.handled}</b></td><td class="r">${a.replies}</td><td class="r">${a.done}</td>
        <td class="r ${sla && a.avg_first_response_sec > sla ? "t-bad" : ""}">${hmSec(a.avg_first_response_sec)}</td><td class="r">${a.pending}</td><td class="r ${a.overdue ? "t-bad" : ""}">${a.overdue}</td></tr>`).join("")}</tbody></table></div>`
      : `<div class="hm-empty">${icon("users", "lg")}<div>Chưa có nhân viên nào xử lý bình luận trong kỳ</div></div>`;
    const posts = d.by_post.length ? `<div class="tbl-wrap"><table class="hm-tbl"><thead><tr><th>Bài viết</th><th class="r">Bình luận</th><th class="r">Đã xử lý</th><th class="r">Chờ</th></tr></thead><tbody>
      ${d.by_post.map((p) => `<tr><td>${p.permalink ? `<a href="${esc(p.permalink)}" target="_blank" rel="noopener">${esc(p.text || "(bài không có chữ)")}</a>` : esc(p.text || "(bài không có chữ)")}</td><td class="r"><b>${p.comments}</b></td><td class="r">${p.handled}</td><td class="r ${p.pending ? "t-bad" : ""}">${p.pending}</td></tr>`).join("")}</tbody></table></div>`
      : `<div class="hm-empty">${icon("inbox", "lg")}<div>Không có bình luận trong kỳ</div></div>`;
    const dayData = d.by_day.length > 31 ? d.by_day.slice(-31) : d.by_day;
    const pages = Math.max(1, Math.ceil(d.total / d.size));
    const stl = { new: ["qualified", "Chờ xử lý"], replied: ["won", "Đã trả lời"], done: ["contacted", "Đã xử lý"], hidden: ["low", "Đã ẩn"] };
    const items = d.items.length ? `<div class="tbl-wrap"><table class="hm-tbl"><thead><tr><th>Lúc bình luận</th><th>Khách</th><th>Nội dung</th><th>Bài viết</th><th>Trạng thái</th><th>Phụ trách / xử lý</th><th class="r">Phản hồi</th></tr></thead><tbody>
      ${d.items.map((c) => `<tr><td style="white-space:nowrap">${fmtTime(c.created_time)}</td><td>${esc(c.from_name || "Khách")}</td>
        <td style="max-width:360px"><div class="ell2">${esc(c.message || (c.attachment_type ? "[" + c.attachment_type + "]" : ""))}</div>${c.reply_text ? `<div class="muted ell2" style="font-size:12px">↳ ${esc(c.reply_text)}</div>` : ""}</td>
        <td style="max-width:200px"><span class="muted ell2" style="font-size:12px">${esc(c.post_text || "")}</span></td>
        <td>${pill(stl[c.status]?.[0] || "low", c.status === "replied" && !c.handled_by ? "Tự động / trên FB" : stl[c.status]?.[1] || c.status)}${c.overdue ? ' <span class="t-bad" style="font-size:12px">quá hạn</span>' : ""}</td>
        <td>${esc(c.handled_by || c.assignee_name || "—")}</td><td class="r">${c.response_sec != null ? hmSec(c.response_sec) : c.wait_sec != null ? `<span class="t-bad">chờ ${hmSec(c.wait_sec)}</span>` : "—"}</td></tr>`).join("")}</tbody></table></div>
      <div class="rp-pager"><button class="btn sm" id="rcPrev" ${st.page <= 1 ? "disabled" : ""}>‹ Trước</button><span class="muted">Trang ${d.page}/${pages} · ${hmNum(d.total)} bình luận</span><button class="btn sm" id="rcNext" ${st.page >= pages ? "disabled" : ""}>Sau ›</button></div>`
      : `<div class="hm-empty">${icon("inbox", "lg")}<div>Không có bình luận phù hợp bộ lọc</div></div>`;
    $("#rcOut").innerHTML = `${HM_DEFS}${tiles}
      <div class="hm-row b" style="margin-top:16px">${hmCard("Hiệu suất nhân viên", "Theo lúc xử lý bình luận", agents, "hm-span2")}${hmCard("Bình luận theo ngày", "Mới và đã xử lý", `<div class="hm-legend"><span><i class="lg-a"></i>Bình luận mới</span><span><i class="lg-g"></i>Đã xử lý</span></div>${hmCmtTrend(dayData)}`, "hm-span1")}</div>
      <div class="hm-row b" style="margin-top:16px">${hmCard("Bài viết nhiều bình luận", "Top 15", posts, "hm-span2")}${hmCard("Theo giờ trong ngày", "Giờ khách bình luận", hmHourChart(d.by_hour, d.by_hour.map(() => 0)), "hm-span1")}</div>
      ${hmCard("Chi tiết bình luận", `${hmNum(d.total)} bình luận`, items, "", "")}`;
    $("#rcPrev")?.addEventListener("click", () => { st.page--; load(); });
    $("#rcNext")?.addEventListener("click", () => { st.page++; load(); });
  }
  load();
}
