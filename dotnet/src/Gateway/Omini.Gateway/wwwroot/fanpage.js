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
  const load = async (fresh) => {
    let o;
    try { o = await api("GET", `/fanpage/overview?days=${st.days}${fresh ? "&refresh=1" : ""}`); }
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
  const load = async () => {
    const [r, calr] = await Promise.all([api("GET", "/fanpage/posts" + (st.status ? `?status=${st.status}` : "")).catch((e) => (fail(e), null)), api("GET", `/fanpage/posts?month=${st.month}`).catch(() => null)]);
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
    $("#fblList").innerHTML = r.items.length ? r.items.map((p) => `<div class="ls"><div class="ls-th">${thumb(p)}</div><div class="tx"><b>${esc((p.message || p.link || "(Chưa có nội dung)").slice(0, 110))}</b><small>${{ photo: `${(p.media || []).length} ảnh`, video: "1 video", link: "Chia sẻ liên kết", text: "Chỉ chữ" }[p.kind] || ""} · ${esc(p.created_by_name || "—")}${p.assignee_name ? ` · phụ trách: ${esc(p.assignee_name)}` : ""}</small>${p.error ? `<small style="color:var(--bad)">⚠ ${esc(p.error)}</small>` : ""}${p.reject_reason && p.status === "rejected" ? `<small style="color:var(--bad)">Lý do: ${esc(p.reject_reason)}</small>` : ""}</div>
      <div class="st">${pill(FBP_PILL[p.status], `${FBP_ICON[p.status]} ${FBP_STATUS[p.status]}`)}<small>${when(p)}</small></div><div class="act">${acts(p)}</div></div>`).join("")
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
  $("#fbSync").onclick = (e) => busy(e.currentTarget, async () => { const r = await api("POST", "/fb/sync"); toast(`Đã đồng bộ ${r.posts} bài, ${r.comments} bình luận`); load(); });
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
  const st = { id: +params.get("id") || null, kind: "photo", message: "", link: "", media: [], when: "now", date: params.get("d") || tomorrow, time: "19:30", first: cfg.default_first_comment || "", assignee: cfg.default_assignee_id || "", device: "pc", panel: "", saved: "", dirty: false, busy: false, readonly: false };
  let tpls = [];
  if (st.id) {
    try {
      const p = await api("GET", `/fanpage/posts/${st.id}`);
      Object.assign(st, { kind: p.kind, message: p.message || "", link: p.link || "", media: p.media || [], first: p.first_comment || "", assignee: p.assignee_id || "", status: p.status });
      if (p.scheduled_at) { st.when = "schedule"; st.date = vnDay(p.scheduled_at); st.time = vnHm(p.scheduled_at); }
      if (["published", "publishing"].includes(p.status)) st.readonly = true;
    } catch (e) { fail(e); location.hash = "#/fbposts"; return; }
  } else if (params.get("tpl")) {
    tpls = await api("GET", "/fanpage/templates").catch(() => []);
    st.message = tpls.find((t) => t.id === +params.get("tpl"))?.message || "";
  }
  const golden = (cfg.golden_hours || "11:30,19:30,20:30").split(",").map((x) => x.trim()).filter((x) => /^\d{1,2}:\d{2}$/.test(x));

  v.innerHTML = `<div class="page-head"><div class="titles"><a href="#/fbposts" class="muted ts-back">${icon("left", "sm")}Bài viết &amp; lịch đăng</a><h1>${st.id ? "Sửa bài viết" : "Tạo bài viết"}</h1><p>Soạn, xem trước và đăng bài lên Fanpage — đăng ngay, hẹn giờ hoặc gửi quản lý duyệt</p></div><div class="row" style="gap:8px"><span class="muted" id="cpSaved" style="font-size:12px"></span></div></div>
    ${st.readonly ? `<div class="ts-alert bad" style="margin-bottom:12px">${icon("info", "sm")}Bài này đã đăng lên Facebook nên không sửa được.</div>` : ""}
    ${cfg.connected === false ? `<div class="ts-alert bad" style="margin-bottom:12px">${icon("info", "sm")}<span>Chưa kết nối Fanpage — vào <a href="#/channels">Kênh kết nối</a> nhập mã truy cập Trang.</span></div>` : ""}
    ${cfg.connected && cfg.permissions && !cfg.permissions.find((x) => x.scope === "pages_manage_posts")?.ok && cfg.permissions.length ? `<div class="ts-alert bad" style="margin-bottom:12px">${icon("info", "sm")}<span>Mã Trang thiếu quyền <b>pages_manage_posts</b> nên chưa đăng được. <a href="#/fbcfg">Xem hướng dẫn</a></span></div>` : ""}
    <div class="cp"><div class="card" id="cpForm"></div><div class="card" id="cpPrev" style="position:sticky;top:76px"></div></div>`;

  const msgLen = () => [...st.message].length;
  const slots = () => {
    const out = [], base = new Date(Date.now() + 7 * 3600e3);
    const today = base.toISOString().slice(0, 10), hm = base.toISOString().slice(11, 16);
    golden.forEach((g) => { const t = g.padStart(5, "0"); const day = t > hm ? today : vnLocal(new Date(Date.now() + 86400e3)).slice(0, 10); out.push({ date: day, time: t, label: `${t} ${day === today ? (+t.slice(0, 2) >= 18 ? "tối nay" : "hôm nay") : "mai"}` }); });
    return out;
  };

  /* ---------------- form */
  const drawForm = () => {
    const el = $("#cpForm");
    const dis = st.readonly ? "disabled" : "";
    const kinds = [["photo", "🖼️", "Ảnh / Album"], ["video", "🎬", "Video"], ["link", "🔗", "Chia sẻ liên kết"], ["text", "📝", "Chỉ chữ"]];
    const needReview = cfg.require_approval && !lead;
    const accept = st.kind === "video" ? "video/*" : "image/*";
    el.innerHTML = `<h3>Đăng lên Trang</h3>
      <div class="cp-pages"><span class="cp-page">${avatar(cfg.page_name || "Fanpage", null, "sm")}${esc(cfg.page_name || "Fanpage")} ✓</span></div>
      <h3>Loại bài</h3><div class="cp-types">${kinds.map(([k, i, l]) => `<button type="button" class="cp-type ${st.kind === k ? "on" : ""}" data-kind="${k}" ${dis}><i>${i}</i>${l}</button>`).join("")}</div>
      <div class="cp-ed"><textarea id="cpTa" class="cp-ta" ${dis} placeholder="Bạn muốn chia sẻ điều gì?" maxlength="${FBP_MAX}">${esc(st.message)}</textarea>
        <div class="cp-tool"><button type="button" class="t" data-p="emoji">😊 Cảm xúc</button><button type="button" class="t" data-p="hash"># Hashtag</button><button type="button" class="t" data-p="tpl">📋 Mẫu bài viết</button>
          <button type="button" class="t ai" id="aiW" ${S.me.ai_enabled ? "" : 'disabled title="Chưa bật AI — Kênh kết nối → Trí tuệ nhân tạo"'}>✨ Viết bằng AI</button><button type="button" class="t ai" id="aiR" ${S.me.ai_enabled ? "" : "disabled"}>✨ Viết lại hấp dẫn hơn</button>
          <span class="cnt ${msgLen() > FBP_MAX * 0.95 ? "bad" : ""}" id="cpCnt">${msgLen().toLocaleString("vi-VN")} / ${FBP_MAX.toLocaleString("vi-VN")} ký tự</span></div>
        <div class="rpanel hidden" data-panel="emoji">${FBP_EMOJI.map((e) => `<button type="button" class="remo" data-emo="${e}">${e}</button>`).join("")}</div>
        <div class="rpanel hidden" data-panel="hash"><input id="cpHash" placeholder="Nhập hashtag, cách nhau bằng dấu cách (vd: khuyenmai omini) rồi Enter" style="flex:1"></div>
        <div class="rpanel hidden col" data-panel="tpl" id="cpTplList">Đang tải mẫu…</div></div>
      ${st.kind === "link" ? `<label class="ts-fld" style="margin-top:12px">Liên kết cần chia sẻ<input id="cpLink" ${dis} value="${esc(st.link)}" placeholder="https://..."></label>` : ""}
      ${st.kind === "photo" || st.kind === "video" ? `<div class="cp-media" id="cpMedia">${st.media.map((m, i) => `<div class="cp-m" draggable="true" data-i="${i}">${m.kind === "video" ? `<span class="cp-vid">${icon("play")}</span>` : `<img src="${esc(m.url)}" alt="">`}<span class="n">${i + 1}</span>${st.readonly ? "" : `<button type="button" class="x" data-rm="${i}" title="Bỏ">✕</button>`}</div>`).join("")}
        ${!st.readonly && (st.kind === "photo" ? st.media.length < 10 : st.media.length < 1) ? `<label class="cp-add" id="cpDrop"><span>＋</span><small>${st.kind === "photo" ? "Thêm ảnh<br>(kéo thả, tối đa 10)" : "Chọn video<br>(MP4, MOV)"}</small><input type="file" id="cpFile" accept="${accept}" ${st.kind === "photo" ? "multiple" : ""} hidden></label>` : ""}</div>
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
        <button class="btn primary" id="cpGo" ${dis}>${st.when === "schedule" ? "🕒 Hẹn đăng" : st.when === "review" ? "✋ Gửi duyệt" : needReview ? "✋ Gửi duyệt" : "⚡ Đăng ngay"}</button></div>`;
    bind();
  };

  const upd = () => { $("#cpCnt").textContent = `${msgLen().toLocaleString("vi-VN")} / ${FBP_MAX.toLocaleString("vi-VN")} ký tự`; drawPrev(); st.dirty = true; };
  const uploadFiles = async (files) => {
    const info = $("#cpUp");
    for (const f of [...files]) {
      if (st.kind === "photo" && st.media.length >= 10) break;
      if (st.kind === "video" && st.media.length >= 1) break;
      if (st.kind === "photo" && !f.type.startsWith("image/")) { toast(`${f.name}: chỉ chọn ảnh`, true); continue; }
      if (st.kind === "video" && !f.type.startsWith("video/")) { toast(`${f.name}: chỉ chọn video`, true); continue; }
      info.textContent = `Đang tải lên ${f.name}…`;
      try { const fd = new FormData(); fd.append("file", f, f.name); const r = await api("POST", "/uploads?scope=facebook-post", fd, true); st.media.push({ id: r.id, name: r.name, kind: r.kind, mime: r.mime, size: r.size, url: r.url }); }
      catch (e) { fail(e); }
    }
    st.dirty = true; drawForm(); drawPrev();
  };
  const bind = () => {
    const ta = $("#cpTa");
    ta.oninput = () => { st.message = ta.value; upd(); };
    $$("[data-kind]").forEach((b) => (b.onclick = () => { if (st.kind === b.dataset.kind) return; if (st.media.length && !confirm("Đổi loại bài sẽ bỏ ảnh / video đã chọn. Tiếp tục?")) return; st.kind = b.dataset.kind; st.media = []; st.dirty = true; drawForm(); drawPrev(); }));
    $$("[data-p]").forEach((b) => (b.onclick = async () => {
      const name = b.dataset.p;
      $$(".rpanel").forEach((x) => x.classList.toggle("hidden", x.dataset.panel !== name || !x.classList.contains("hidden")));
      if (name === "tpl" && !tpls.length) { tpls = await api("GET", "/fanpage/templates").catch(() => []); }
      if (name === "tpl") $("#cpTplList").innerHTML = tpls.length ? tpls.map((t) => `<button type="button" class="tplrow" data-t="${t.id}"><b>${esc(t.name)}</b><small>${esc((t.category || "") + " · " + t.message.slice(0, 80))}</small></button>`).join("") : '<span class="muted">Chưa có mẫu — tạo ở mục <a href="#/fbtpl">Mẫu bài viết</a>.</span>';
      $$("[data-t]", $("#cpTplList")).forEach((r) => (r.onclick = () => { const t = tpls.find((x) => x.id === +r.dataset.t); if (st.message && !confirm("Thay nội dung hiện tại bằng mẫu này?")) return; st.message = t.message; ta.value = t.message; upd(); $(".rpanel[data-panel=tpl]").classList.add("hidden"); }));
    }));
    $$("[data-emo]").forEach((b) => (b.onclick = () => { const i = ta.selectionStart ?? ta.value.length; ta.value = ta.value.slice(0, i) + b.dataset.emo + ta.value.slice(ta.selectionEnd ?? i); st.message = ta.value; ta.focus(); ta.selectionStart = ta.selectionEnd = i + b.dataset.emo.length; upd(); }));
    $("#cpHash")?.addEventListener("keydown", (e) => { if (e.key !== "Enter") return; e.preventDefault(); const tags = e.target.value.split(/[\s,]+/).filter(Boolean).map((t) => "#" + t.replace(/^#+/, "")).join(" "); if (!tags) return; ta.value = (ta.value.trimEnd() + "\n" + tags).trim(); st.message = ta.value; e.target.value = ""; upd(); });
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
    assignee_id: st.assignee ? +st.assignee : null, scheduled_at: st.when === "schedule" || (st.when === "review" && st.revTime) ? `${st.date}T${st.time}` : null,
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
    if (mode === "now" && !confirm("Đăng bài này lên Fanpage ngay bây giờ?")) return;
    const r = await api("POST", `/fanpage/posts/${st.id}/submit`, { ...body(), mode });
    st.dirty = false;
    if (r.status === "failed") { toast("Facebook từ chối: " + (r.error || "lỗi không rõ"), true); location.hash = "#/fbposts?s=failed"; return; }
    toast(r.status === "published" ? "Đã đăng lên Fanpage" : r.status === "scheduled" ? `Đã hẹn đăng lúc ${vnHm(r.scheduled_at)} ${fmtDate(vnDay(r.scheduled_at))}` : "Đã gửi quản lý duyệt");
    fbpBadge(); location.hash = "#/fbposts";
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
      <div class="fbp ${st.device}"><div class="fbp-h"><span class="av">${esc((cfg.page_name || "FP").split(/\s+/).map((w) => w[0]).join("").slice(0, 2).toUpperCase())}</span><div><b>${esc(cfg.page_name || "Fanpage")}</b><small>${sub} · 🌏</small></div></div>
      <div class="fbp-t">${st.message.trim() ? hashtagHtml(st.message) : '<span style="color:#8a8d91">Nội dung bài viết sẽ hiện ở đây…</span>'}</div>${grid}${vid}${link}
      <div class="fbp-r"><span>👍❤️ Bạn và 0 người khác</span><span>0 bình luận</span></div><div class="fbp-a"><span>👍 Thích</span><span>💬 Bình luận</span><span>↗ Chia sẻ</span></div>
      ${st.first ? `<div class="fbp-c"><span class="av sm">${esc((cfg.page_name || "FP")[0])}</span><div><b>${esc(cfg.page_name || "Trang")}</b> ${esc(st.first)}</div></div>` : ""}</div>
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
  const c = await fbpSettings(true);
  if (!$("#cBody")) return;
  let rules = (c.autoreply_rules || []).map((r) => ({ ...r }));
  const dis = lead ? "" : "disabled";
  const draw = () => {
    $("#cBody").innerHTML = `<div class="fbc-grid">
      <div class="card ts-pad"><div class="ts-ch"><h3>Kết nối</h3><a class="btn sm" href="#/channels">Đổi mã truy cập</a></div>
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
