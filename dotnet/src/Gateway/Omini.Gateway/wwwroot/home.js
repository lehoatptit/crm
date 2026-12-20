/* OMINI-CRM – Bảng điều khiển: màn hình đầu tiên sau khi đăng nhập (nhân viên / quản lý) */
"use strict";

const hmSec = (s) => {
  if (s == null) return "—";
  s = Math.max(0, Math.round(s));
  if (s < 60) return s + "s";
  if (s < 3600) return Math.floor(s / 60) + "p " + String(s % 60).padStart(2, "0") + "s";
  return Math.floor(s / 3600) + "g " + String(Math.floor((s % 3600) / 60)).padStart(2, "0") + "p";
};
const hmPct = (v) => (v == null ? "—" : (Math.round(v * 10) / 10).toString().replace(".", ",") + "%");
const hmNum = (v) => new Intl.NumberFormat("vi-VN").format(v || 0);

/* so sánh với hôm qua cùng giờ; better = "up" | "down" */
function hmDelta(cur, prev, better = "up", fmt = (x) => x) {
  if (cur == null || prev == null || prev === 0 && cur === 0) return '<span class="hm-d flat">— so với hôm qua</span>';
  if (!prev) return `<span class="hm-d up good">mới hôm nay</span>`;
  const diff = cur - prev;
  if (Math.abs(diff) < 1e-9) return '<span class="hm-d flat">= hôm qua</span>';
  const up = diff > 0, good = (better === "up") === up;
  return `<span class="hm-d ${up ? "up" : "down"} ${good ? "good" : "bad"}">${up ? "▲" : "▼"} ${fmt(Math.abs(diff))} <i>so với hôm qua</i></span>`;
}

const HM_DEFS = `<svg width="0" height="0" style="position:absolute" aria-hidden="true"><defs>
  <linearGradient id="hmg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#a78bfa"/><stop offset=".5" stop-color="#4f8dfd"/><stop offset="1" stop-color="#22d3c5"/></linearGradient>
  <linearGradient id="hmgV" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#60a5fa"/><stop offset="1" stop-color="#7c3aed"/></linearGradient>
  <linearGradient id="hmgNow" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f472b6"/><stop offset=".6" stop-color="#fb7185"/><stop offset="1" stop-color="#fb923c"/></linearGradient>
  <linearGradient id="hmgG" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#5eead4"/><stop offset="1" stop-color="#059669"/></linearGradient>
  <linearGradient id="hmgA" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fdba74"/><stop offset="1" stop-color="#f43f5e"/></linearGradient>
  <linearGradient id="hmgY" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#cbd5e1"/><stop offset="1" stop-color="#94a3b8"/></linearGradient>
  <linearGradient id="hmgYA" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fbbf24" stop-opacity=".30"/><stop offset="1" stop-color="#fbbf24" stop-opacity="0"/></linearGradient>
  <linearGradient id="hmgR" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#6366f1"/><stop offset="1" stop-color="#22d3ee"/></linearGradient>
  <filter id="hmGlow" x="-20%" y="-20%" width="140%" height="140%"><feGaussianBlur stdDeviation="2.4" result="b"/><feMerge><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
</defs></svg>`;
/* cột chỉ bo tròn phần đỉnh — nhìn "mềm" và hiện đại hơn rect bo cả 4 góc */
const hmBar = (x, y, w, h, cls, r = 5) => {
  if (h <= 0) return "";
  r = Math.min(r, w / 2, h);
  return `<path class="${cls}" d="M${x.toFixed(1)} ${(y + h).toFixed(1)}V${(y + r).toFixed(1)}Q${x.toFixed(1)} ${y.toFixed(1)} ${(x + r).toFixed(1)} ${y.toFixed(1)}H${(x + w - r).toFixed(1)}Q${(x + w).toFixed(1)} ${y.toFixed(1)} ${(x + w).toFixed(1)} ${(y + r).toFixed(1)}V${(y + h).toFixed(1)}Z"/>`;
};
/* đường nhỏ xu hướng 7 ngày đặt góc tile KPI */
function hmSpark(vals) {
  const v = (vals || []).map((x) => (x == null ? 0 : +x));
  if (v.length < 2 || Math.max(...v) <= 0) return "";
  const W = 84, H = 30, max = Math.max(...v), min = Math.min(...v), rng = max - min || 1;
  const pts = v.map((x, i) => [(i * W) / (v.length - 1), H - 4 - ((x - min) / rng) * (H - 10)]);
  const line = pts.map((p) => p[0].toFixed(1) + "," + p[1].toFixed(1)).join(" ");
  return `<svg class="hm-spark" viewBox="0 0 ${W} ${H}" aria-hidden="true"><polygon points="0,${H} ${line} ${W},${H}" fill="currentColor" opacity=".14"/><polyline points="${line}" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/><circle cx="${pts[pts.length - 1][0]}" cy="${pts[pts.length - 1][1]}" r="2.8" fill="currentColor"/></svg>`;
}

function hmTile(o) {
  return `<div class="hm-tile ${o.tone || ""}">
    <div class="hm-tile-h"><span class="hm-ic">${icon(o.icon)}</span><span>${o.label}</span>${o.hint ? `<span class="hm-hint" title="${esc(o.hint)}">${icon("info", "sm")}</span>` : ""}</div>
    <div class="hm-tile-v">${o.value}${o.unit ? `<small>${o.unit}</small>` : ""}</div>
    ${o.bar != null ? `<div class="hm-meter"><i style="width:${Math.max(0, Math.min(100, o.bar))}%"></i>${o.target != null ? `<b style="left:${o.target}%"></b>` : ""}</div>` : ""}
    <div class="hm-tile-f">${o.foot || ""}</div>${o.spark ? hmSpark(o.spark) : ""}</div>`;
}

function hmStars(v) {
  if (v == null) return '<span class="muted">—</span>';
  const full = Math.round(v);
  return `<span class="hm-stars">${[1, 2, 3, 4, 5].map((i) => `<i class="${i <= full ? "on" : ""}">★</i>`).join("")}</span>`;
}

/* biểu đồ theo giờ: hôm nay (cột màu) vs hôm qua (cột mờ) */
/* đường cong mượt qua các điểm (Catmull-Rom → Bézier), giữ trong khung biểu đồ */
function hmCurve(pts, yMin, yMax) {
  if (pts.length < 2) return "";
  const cl = (v) => Math.max(yMin, Math.min(yMax, v));
  let d = `M${pts[0][0].toFixed(1)} ${pts[0][1].toFixed(1)}`;
  for (let i = 0; i < pts.length - 1; i++) {
    const p0 = pts[i - 1] || pts[i], p1 = pts[i], p2 = pts[i + 1], p3 = pts[i + 2] || p2;
    const c1 = [p1[0] + (p2[0] - p0[0]) / 6, cl(p1[1] + (p2[1] - p0[1]) / 6)], c2 = [p2[0] - (p3[0] - p1[0]) / 6, cl(p2[1] - (p3[1] - p1[1]) / 6)];
    d += `C${c1[0].toFixed(1)} ${c1[1].toFixed(1)} ${c2[0].toFixed(1)} ${c2[1].toFixed(1)} ${p2[0].toFixed(1)} ${p2[1].toFixed(1)}`;
  }
  return d;
}

/* biểu đồ theo giờ: CỘT màu = hôm nay (giờ hiện tại hồng-cam), ĐƯỜNG vàng cam = hôm qua để so sánh */
function hmHourChart(today, yday) {
  const W = 720, H = 210, P = { l: 30, r: 8, t: 16, b: 26 };
  const nowH = new Date().getHours();
  const max = Math.max(4, ...today, ...yday);
  const step = Math.ceil(max / 4);
  const top = step * 4;
  const bw = (W - P.l - P.r) / 24;
  const y = (v) => P.t + (H - P.t - P.b) * (1 - v / top);
  const base = H - P.b, peak = Math.max(...today);
  let g = "";
  for (let i = 0; i <= 4; i++) g += `<line x1="${P.l}" x2="${W - P.r}" y1="${y(step * i)}" y2="${y(step * i)}" class="hm-grid"/><text x="${P.l - 6}" y="${y(step * i) + 4}" text-anchor="end" class="hm-ax">${step * i}</text>`;
  const bars = today.map((v, h) => {
    const x = P.l + h * bw;
    return `<g><title>${String(h).padStart(2, "0")}:00 — hôm nay ${v}, hôm qua ${yday[h] || 0}</title>
      ${hmBar(x + bw * 0.18, y(v), bw * 0.64, Math.max(v ? 4 : 0, base - y(v)), "hm-bar " + (h === nowH ? "now" : ""), 6)}
      ${v && v === peak ? `<text x="${x + bw / 2}" y="${y(v) - 6}" text-anchor="middle" class="hm-val peak">${v}</text>` : ""}
      ${h % 3 === 0 ? `<text x="${x + bw / 2}" y="${H - 8}" text-anchor="middle" class="hm-ax">${String(h).padStart(2, "0")}h</text>` : ""}</g>`;
  }).join("");
  const pts = yday.map((v, h) => [P.l + h * bw + bw / 2, y(v || 0)]);
  const nz = yday.map((v, h) => (v > 0 ? h : -1)).filter((h) => h >= 0);
  const seg = nz.length ? pts.slice(Math.max(0, nz[0] - 1), Math.min(23, nz[nz.length - 1] + 1) + 1) : pts;   // chỉ vẽ đường trong khoảng giờ có phát sinh, bỏ đoạn phẳng ở đáy
  const line = hmCurve(seg, P.t, base);
  const yl = yday.some((v) => v > 0) ? `<path d="${line}L${seg[seg.length - 1][0].toFixed(1)} ${base}L${seg[0][0].toFixed(1)} ${base}Z" class="hm-yarea"/><path d="${line}" class="hm-yline"/>
      ${pts.map((p, h) => (yday[h] ? `<circle cx="${p[0].toFixed(1)}" cy="${p[1].toFixed(1)}" r="3.4" class="hm-ydot"><title>Hôm qua ${String(h).padStart(2, "0")}:00 — ${yday[h]}</title></circle>` : "")).join("")}` : "";
  const nx = P.l + nowH * bw + bw / 2;
  return `<svg viewBox="0 0 ${W} ${H}" class="hm-svg">
    ${g}<line x1="${nx}" x2="${nx}" y1="${P.t}" y2="${base}" class="hm-now"/>${bars}${yl}</svg>`;
}

/* xu hướng 7 ngày: cột số case + đường CSAT */
function hmTrend(trend) {
  const W = 420, H = 190, P = { l: 26, r: 30, t: 16, b: 26 };
  const max = Math.max(4, ...trend.map((d) => d.cases));
  const bw = (W - P.l - P.r) / trend.length;
  const y = (v) => P.t + (H - P.t - P.b) * (1 - v / max);
  const yc = (v) => P.t + (H - P.t - P.b) * (1 - (v - 1) / 4);
  const pts = trend.map((d, i) => (d.csat_avg != null ? [P.l + i * bw + bw / 2, yc(d.csat_avg), d.csat_avg] : null)).filter(Boolean);
  const wd = ["CN", "T2", "T3", "T4", "T5", "T6", "T7"];
  return `<svg viewBox="0 0 ${W} ${H}" class="hm-svg">
    <line x1="${P.l}" x2="${W - P.r}" y1="${H - P.b}" y2="${H - P.b}" class="hm-grid"/>
    ${trend.map((d, i) => { const x = P.l + i * bw; const last = i === trend.length - 1; const dt = new Date(d.day + "T00:00:00");
      return `<g><title>${dt.toLocaleDateString("vi-VN")}: ${d.cases} case, ${d.closed} đã đóng${d.csat_avg != null ? ", CSAT " + d.csat_avg : ""}</title>
      ${hmBar(x + bw * 0.2, y(d.cases), bw * 0.6, Math.max(d.cases ? 3 : 0, H - P.b - y(d.cases)), "hm-bar " + (last ? "now" : "soft"), 6)}
      <text x="${x + bw / 2}" y="${y(d.cases) - 5}" text-anchor="middle" class="hm-val">${d.cases || ""}</text>
      <text x="${x + bw / 2}" y="${H - 8}" text-anchor="middle" class="hm-ax ${last ? "b" : ""}">${last ? "Nay" : wd[dt.getDay()]}</text></g>`; }).join("")}
    ${pts.length > 1 ? `<polyline points="${pts.map((p) => p[0] + "," + p[1]).join(" ")}" class="hm-line"/>` : ""}
    ${pts.map((p) => `<circle cx="${p[0]}" cy="${p[1]}" r="3.5" class="hm-dot"><title>CSAT ${p[2]}</title></circle>`).join("")}
    <text x="${W - 4}" y="${yc(5) + 4}" text-anchor="end" class="hm-ax star">5★</text><text x="${W - 4}" y="${yc(1) + 4}" text-anchor="end" class="hm-ax star">1★</text></svg>`;
}

function hmRing(val, max, label, sub) {
  const pct = max ? Math.min(1, val / max) : 0;
  const R = 34, C = 2 * Math.PI * R;
  const tone = pct >= 1 ? "bad" : pct >= 0.8 ? "warn" : "ok";
  return `<div class="hm-ring ${tone}"><svg viewBox="0 0 84 84"><circle cx="42" cy="42" r="${R}" class="bg"/><circle cx="42" cy="42" r="${R}" class="fg" stroke-dasharray="${C * pct} ${C}" transform="rotate(-90 42 42)"/></svg>
    <div><b>${val}<small>/${max || "∞"}</small></b><span>${label}</span></div>${sub ? `<em>${sub}</em>` : ""}</div>`;
}

/* hạn SLA phản hồi: còn bao lâu / đã quá bao lâu — đếm từng giây cùng với đồng hồ chờ */
const hmSlaCls = (left) => (left < 0 ? "bad" : left < 180 ? "warn" : "ok");
const hmSlaTxt = (left) => (left < 0 ? "Quá SLA " + hmSec(-left) : "Còn " + hmSec(left));
function hmTick() {
  const now = Date.now();
  $$(".hm-wait[data-since]").forEach((el) => (el.textContent = hmSec((now - +el.dataset.since) / 1000)));
  $$(".hm-sla[data-due]").forEach((el) => {
    const left = Math.round((+el.dataset.due - now) / 1000);
    el.textContent = hmSlaTxt(left);
    el.className = "hm-sla " + hmSlaCls(left);
  });
}
function hmConvRow(c, actionLabel) {
  const sla = c.sla_left_sec;
  const tag = sla == null ? "" : `<span class="hm-sla ${hmSlaCls(sla)}" data-due="${Date.now() + sla * 1000}">${hmSlaTxt(sla)}</span>`;
  return `<a class="hm-conv" href="#/inbox?c=${c.id}">
    ${avatar(c.name, c.avatar, "sm", c.channel)}
    <div class="grow"><div class="hm-conv-t"><b>${esc(c.name)}</b>${c.vip ? '<span class="hm-vip">VIP</span>' : ""}${c.unread ? `<span class="hm-unread">${c.unread}</span>` : ""}</div>
      <div class="hm-conv-s">${esc(c.last_text || c.channel_label)}${c.owner_name ? ` · <span>${esc(c.owner_name)}</span>` : ""}</div></div>
    <div class="hm-conv-r">${c.wait_sec != null ? `<span class="hm-wait" data-since="${Date.now() - c.wait_sec * 1000}">${hmSec(c.wait_sec)}</span>` : '<span class="muted" style="font-size:12px">Đã trả lời</span>'}${tag}</div>
    ${actionLabel ? `<span class="btn sm">${actionLabel}</span>` : ""}</a>`;
}

function hmFeedback(list) {
  if (!list.length) return `<div class="hm-empty">${icon("star", "lg")}<div>Chưa có đánh giá trong 7 ngày</div></div>`;
  return list.map((f) => `<a class="hm-fb" href="#/inbox?c=${f.conversation_id}"><div class="hm-fb-h">${hmStars(f.score)}<span class="muted">${ago(f.at)}</span></div>
    <div class="hm-fb-c">${f.comment ? "“" + esc(f.comment) + "”" : '<span class="muted">Không để lại góp ý</span>'}</div>
    <div class="hm-fb-m">${chBadge(f.channel)}<span>${esc(f.customer || "Khách")}</span>${f.agent_name ? `<span class="muted">· ${esc(f.agent_name)}</span>` : ""}<code>${esc(f.code)}</code></div></a>`).join("");
}

function hmCsatDist(dist, avg, answered) {
  const tot = Object.values(dist).reduce((a, b) => a + b, 0);
  return `<div class="hm-csat"><div class="hm-csat-big"><b>${avg == null ? "—" : String(avg).replace(".", ",")}</b>${hmStars(avg)}<span>${answered} lượt đánh giá hôm nay</span></div>
    <div class="hm-csat-rows">${[5, 4, 3, 2, 1].map((s) => `<div><span>${s}★</span><div class="hm-mini"><i class="s${s}" style="width:${tot ? (100 * dist[s]) / tot : 0}%"></i></div><b>${dist[s] || 0}</b></div>`).join("")}</div></div>`;
}

function hmTasks(tasks) {
  if (!tasks.length) return `<div class="hm-empty">${icon("check", "lg")}<div>Không có việc đến hạn — tuyệt vời!</div></div>`;
  return tasks.map((t) => `<a class="hm-task ${t.overdue ? "over" : ""}" href="#/tasks"><span class="hm-chk">${icon("check", "sm")}</span>
    <div class="grow"><b>${esc(t.title)}</b><small>${t.overdue ? "Quá hạn · " : ""}${fmtDate(t.due_date)}</small></div>${pill(t.priority, LABELS.priority[t.priority])}</a>`).join("");
}

function hmChannels(list, total) {
  if (!list.length) return `<div class="hm-empty">${icon("inbox", "lg")}<div>Chưa có case nào hôm nay</div></div>`;
  return list.map((c, i) => `<div class="hm-chrow">${chBadge(c.channel)}<span class="grow">${esc(c.label)}</span><div class="hm-mini w"><i style="width:${(100 * c.cases) / total}%;background:${PALETTE[i % PALETTE.length]}"></i></div><b>${c.cases}</b><span class="muted">${Math.round((100 * c.cases) / total)}%</span></div>`).join("");
}

function hmKpis(d) {
  const k = d.kpi, y = d.kpi_yday, sla = d.sla_sec;
  const frtTone = k.avg_first_response_sec == null ? "" : sla && k.avg_first_response_sec > sla ? "t-bad" : "t-ok";
  return `<div class="hm-tiles">
    ${hmTile({ icon: "inbox", label: "Case hôm nay", value: hmNum(k.cases), foot: hmDelta(k.cases, y.cases, "up", hmNum), tone: "t-indigo", spark: (d.trend || []).map((x) => x.cases) })}
    ${hmTile({ icon: "check", label: "Đã đóng", value: hmNum(k.closed), unit: k.open ? ` · ${k.open} đang mở` : "", bar: k.cases ? (100 * k.closed) / k.cases : 0, foot: hmDelta(k.closed, y.closed, "up", hmNum), tone: "t-green", spark: (d.trend || []).map((x) => x.closed) })}
    ${hmTile({ icon: "clock", label: "Phản hồi đầu", value: hmSec(k.avg_first_response_sec), hint: "Trung bình — thời gian từ khi khách nhắn đến tin trả lời đầu tiên", foot: hmDelta(k.avg_first_response_sec, y.avg_first_response_sec, "down", hmSec) + (sla ? ` <span class="hm-target">Mục tiêu ≤ ${hmSec(sla)}</span>` : ""), tone: frtTone || "t-sky" })}
    ${hmTile({ icon: "shield", label: "Đạt SLA", value: hmPct(k.sla_met_rate), bar: k.sla_met_rate, target: 90, hint: "Tỷ lệ case được trả lời trong thời gian SLA", foot: hmDelta(k.sla_met_rate, y.sla_met_rate, "up", hmPct), tone: k.sla_met_rate != null && k.sla_met_rate < 80 ? "t-bad" : "t-violet" })}
    ${hmTile({ icon: "target", label: "Giải quyết", value: hmPct(k.resolution_rate), bar: k.resolution_rate, hint: "Phiếu hỗ trợ có kết quả Đã giải quyết / tổng phiếu nhân viên đóng", foot: `Xử lý TB ${hmSec(k.avg_handle_sec)}`, tone: "t-amber" })}
    ${hmTile({ icon: "star", label: "CSAT", value: k.csat_avg == null ? "—" : String(k.csat_avg).replace(".", ","), unit: k.csat_avg == null ? "" : "/5", foot: `${hmStars(k.csat_avg)} <span class="muted">${k.surveys_answered || 0} lượt · ${hmPct(k.csat_rate)} hài lòng</span>`, tone: "t-pink", spark: (d.trend || []).map((x) => x.csat_avg) })}
  </div>`;
}

/* bình luận Fanpage Facebook: cùng nguồn số liệu với Giám sát và Báo cáo */
function hmCmtTrend(trend) {
  const W = 380, H = 150, P = { l: 22, r: 6, t: 14, b: 22 };
  const max = Math.max(4, ...trend.flatMap((d) => [d.received, d.handled]));
  const bw = (W - P.l - P.r) / trend.length, y = (v) => P.t + (H - P.t - P.b) * (1 - v / max);
  const wd = ["CN", "T2", "T3", "T4", "T5", "T6", "T7"];
  return `<svg viewBox="0 0 ${W} ${H}" class="hm-svg"><line x1="${P.l}" x2="${W - P.r}" y1="${H - P.b}" y2="${H - P.b}" class="hm-grid"/>
    ${trend.map((d, i) => { const x = P.l + i * bw, last = i === trend.length - 1, dt = new Date(d.day + "T00:00:00");
      return `<g><title>${dt.toLocaleDateString("vi-VN")}: ${d.received} bình luận, ${d.handled} đã xử lý</title>
      ${hmBar(x + bw * 0.1, y(d.received), bw * 0.38, Math.max(d.received ? 3 : 0, H - P.b - y(d.received)), "hm-bar-a", 4)}
      ${hmBar(x + bw * 0.52, y(d.handled), bw * 0.38, Math.max(d.handled ? 3 : 0, H - P.b - y(d.handled)), "hm-bar-g", 4)}
      <text x="${x + bw / 2}" y="${H - 7}" text-anchor="middle" class="hm-ax ${last ? "b" : ""}">${last ? "Nay" : wd[dt.getDay()]}</text></g>`; }).join("")}</svg>`;
}
function hmComments(d) {
  const c = d.comments; if (!c) return "";
  const k = c.today, y = c.yday, sla = d.sla_sec, who = (fbpSel() && fbpPageOf(fbpSel())?.name) || (d.role === "lead" ? "Mọi Page" : "Của tôi");
  const frtTone = k.avg_first_response_sec == null ? "" : sla && k.avg_first_response_sec > sla ? "t-bad" : "t-ok";
  const tiles = `<div class="hm-tiles hm-tiles4">
    ${hmTile({ icon: "inbox", label: "Bình luận mới hôm nay", value: hmNum(k.received), foot: hmDelta(k.received, y.received, "up", hmNum), tone: "t-indigo", spark: (c.trend || []).map((x) => x.received) })}
    ${hmTile({ icon: "check", label: "Đã xử lý", value: hmNum(k.handled), unit: k.replies ? ` · ${k.replies} lượt trả lời` : "", bar: k.received ? Math.min(100, (100 * k.handled) / k.received) : null, foot: hmDelta(k.handled, y.handled, "up", hmNum) + (k.auto ? ` <span class="muted">· ${k.auto} tự động / trực tiếp trên Facebook</span>` : ""), tone: "t-green", spark: (c.trend || []).map((x) => x.handled) })}
    ${hmTile({ icon: "clock", label: "Đang chờ xử lý", value: hmNum(k.pending), unit: k.overdue ? ` · ${k.overdue} quá hạn` : "", foot: k.pending ? `Lâu nhất ${hmSec(k.oldest_wait_sec)}${k.unassigned ? ` · ${k.unassigned} chưa giao` : ""}` : "Không còn bình luận tồn", tone: k.overdue ? "t-bad" : "t-amber" })}
    ${hmTile({ icon: "shield", label: "Phản hồi đầu", value: hmSec(k.avg_first_response_sec), hint: "Trung bình từ lúc khách bình luận đến lúc nhân viên trả lời", foot: k.sla_met_rate != null ? `Đạt hạn ${hmPct(k.sla_met_rate)}` : "Chưa có dữ liệu hôm nay", tone: frtTone })}
  </div>`;
  const body = `<div class="hm-cmt">${tiles}<div class="hm-cmt-ch"><div class="hm-legend"><span><i class="lg-a"></i>Bình luận mới</span><span><i class="lg-g"></i>Đã xử lý</span></div>${hmCmtTrend(c.trend)}</div></div>`;
  return hmCard(`Bình luận Fanpage · ${who}`, "Hôm nay · số liệu chung với Giám sát và Báo cáo", body, "hm-cmtcard",
    `${fbpSelHtml("hmPg")}<a class="sub" href="#/posts?tab=queue">Xử lý ngay →</a><a class="sub" href="#/reports?tab=comments">Báo cáo →</a>`);
}

function hmHero(d) {
  const now = new Date(), h = now.getHours();
  const greet = h < 11 ? "Chào buổi sáng" : h < 14 ? "Chào buổi trưa" : h < 18 ? "Chào buổi chiều" : "Chào buổi tối";
  const dateStr = now.toLocaleDateString("vi-VN", { weekday: "long", day: "numeric", month: "long", year: "numeric" });
  const hours = d.in_business_hours ? '<span class="hm-chip ok"><i></i>Trong giờ làm việc</span>' : '<span class="hm-chip off"><i></i>Ngoài giờ làm việc</span>';
  const mode = `<span class="hm-chip">${icon("route", "sm")}${d.claim_mode ? "Chế độ nhận xử lý" : "Tự động phân bổ"}</span>`;
  let right;
  if (d.role === "lead") {
    const p = d.presence;
    right = `<div class="hm-live">
      <div class="hm-live-i"><span class="pdot online"></span><b>${p.online}</b><span>Sẵn sàng</span></div>
      <div class="hm-live-i"><span class="pdot busy"></span><b>${p.busy}</b><span>Bận</span></div>
      <div class="hm-live-i"><span class="pdot offline"></span><b>${p.offline}</b><span>Ngoại tuyến</span></div>
      <div class="hm-live-sep"></div>
      <div class="hm-live-i ${d.queue.count ? "warn" : ""}"><b>${d.queue.count}</b><span>Hàng chờ</span></div>
      <div class="hm-live-i ${d.live.overdue ? "bad" : ""}"><b>${d.live.overdue}</b><span>Quá SLA</span></div>
      <div class="hm-live-i"><b>${d.load}<small>/${d.capacity}</small></b><span>Tải hiện tại</span></div></div>`;
  } else {
    const m = d.me;
    const p = m.presence === "away" ? "busy" : m.presence;
    right = `<div class="hm-me">
      <button class="hm-pres ${p}" id="hmPres" title="Đổi trạng thái"><span class="pdot ${p}"></span><div><b>${esc(presLabel(p, m.reason))}</b><small>${m.since ? "từ " + hhmm(m.since) : ""}</small></div>${icon("right", "sm")}</button>
      <div class="hm-me-stats"><div><b>${hmSec(m.time.online)}</b><span>Sẵn sàng hôm nay</span></div><div><b>${hmSec(m.time.busy)}</b><span>Bận</span></div><div><b>${m.rank ? "#" + m.rank : "—"}</b><span>${m.rank ? `Xếp hạng / ${m.ranked}` : "Xếp hạng"}</span></div></div></div>`;
  }
  return `<section class="hm-hero"><div class="hm-hero-l">
      <div class="hm-eyebrow">${icon("grid", "sm")}Bảng điều khiển · ${d.role === "lead" ? "Quản lý vận hành" : "Nhân viên CSKH"}</div>
      <h1>${greet}, ${esc(S.me.name)}</h1>
      <p><span id="hmClock">${now.toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" })}</span> · ${dateStr}</p>
      <div class="hm-chips">${hours}${mode}<span class="hm-chip">${icon("clock", "sm")}SLA phản hồi ${d.sla_sec ? hmSec(d.sla_sec) : "không đặt"}</span></div></div>
    ${right}</section>`;
}

function hmAlerts(alerts) {
  if (!alerts.length) return `<div class="hm-allok">${icon("check")}<div><b>Mọi thứ đang ổn</b><span>Không có khách quá hạn, không có cảnh báo vận hành.</span></div></div>`;
  return `<div class="hm-alerts">${alerts.map((a) => `<a class="hm-alert ${a.level}" href="${a.href}"><span class="hm-ic">${icon(a.icon, "sm")}</span><div class="grow"><b>${esc(a.title)}</b>${a.text ? `<span>${esc(a.text)}</span>` : ""}</div>${icon("right", "sm")}</a>`).join("")}</div>`;
}

function hmTeam(team, sla) {
  if (!team.length) return `<div class="hm-empty">${icon("users", "lg")}<div>Chưa có nhân viên nhận tương tác</div></div>`;
  const order = { online: 0, busy: 1, offline: 2 };
  const rows = [...team].sort((a, b) => order[a.presence] - order[b.presence] || b.closed - a.closed);
  const best = Math.max(...team.map((t) => t.closed));
  return `<div class="tbl-wrap"><table class="hm-tbl"><thead><tr><th>Nhân viên</th><th>Trạng thái</th><th>Đang xử lý</th><th class="r">Case</th><th class="r">Đã đóng</th><th class="r">Phản hồi đầu</th><th class="r">Đạt SLA</th><th class="r">CSAT</th><th class="r" title="Tin nhắn nhân viên đã gửi (chat, email, Messenger, Zalo, WhatsApp)">Tin gửi</th><th class="r" title="Cuộc gọi kết nối / tổng số cuộc gọi hôm nay">Cuộc gọi</th><th class="r" title="Bình luận Fanpage đã xử lý / đang chờ">Bình luận</th></tr></thead><tbody>
    ${rows.map((t) => { const load = t.max_chats ? t.open / t.max_chats : 0;
      return `<tr><td><div class="hm-ag"><div class="av-wrap">${avatar(t.name, null, "sm")}<span class="pdot ${t.presence}"></span></div><b>${esc(t.name)}</b>${best && t.closed === best ? '<span class="hm-top" title="Đóng nhiều case nhất hôm nay">TOP</span>' : ""}</div></td>
      <td><span class="hm-pst ${t.presence}">${esc(presLabel(t.presence, t.reason))}</span>${t.since && t.presence !== "offline" ? `<small class="muted"> ${ago(t.since)}</small>` : ""}</td>
      <td><div class="hm-load ${load >= 1 ? "bad" : load >= 0.8 ? "warn" : ""}"><div><i style="width:${Math.min(100, load * 100)}%"></i></div><span>${t.open}/${t.max_chats || "∞"}</span></div></td>
      <td class="r">${t.cases}</td><td class="r"><b>${t.closed}</b></td>
      <td class="r ${sla && t.avg_first_response_sec > sla ? "t-bad" : ""}">${hmSec(t.avg_first_response_sec)}</td>
      <td class="r">${hmPct(t.sla_met_rate)}</td><td class="r">${t.csat_avg == null ? "—" : String(t.csat_avg).replace(".", ",") + "★"}</td>
      <td class="r">${t.msgs_out || 0}</td><td class="r">${t.calls ? `<b>${t.calls_answered}</b>/${t.calls}` : "—"}</td>
      <td class="r"><b>${t.comments_handled || 0}</b>${t.comments_pending ? ` <span class="t-bad" title="đang chờ xử lý">· ${t.comments_pending} chờ</span>` : ""}</td></tr>`; }).join("")}
    </tbody></table></div>`;
}

function hmSales(s) {
  return `<div class="hm-sales"><div><span>Doanh số tháng này</span><b>${short(s.won_month)}${s.won_month >= 1e6 ? "" : " ₫"}</b><small>${s.won_count} cơ hội thành công</small></div>
    <div><span>Cơ hội đang mở</span><b>${short(s.open_pipeline)}${s.open_pipeline >= 1e6 ? "" : " ₫"}</b><small>${s.open_deals} cơ hội</small></div></div>`;
}

const hmCard = (title, sub, body, cls = "", extra = "") => `<div class="card hm-card ${cls}"><div class="card-h"><h2>${title}</h2>${sub ? `<span class="sub">${sub}</span>` : ""}${extra}</div><div class="card-b">${body}</div></div>`;

async function viewHome(params) {
  const v = $("#view");
  if (!v.querySelector(".hm")) v.innerHTML = '<div class="empty"><span class="spin"></span></div>';
  let d;
  try { await fbpSettings(); d = await api("GET", "/home" + (fbpQ() ? "?" + fbpQ() : "")); } catch (e) { return fail(e); }
  if (!location.hash.startsWith("#/home") && location.hash !== "" && location.hash !== "#/") return;
  const lead = d.role === "lead";
  const total = d.by_channel.reduce((a, c) => a + c.cases, 0);
  const legend = `<div class="hm-legend"><span><i class="c1"></i>Hôm nay</span><span><i class="c2"></i>Hôm qua</span></div>`;
  let body;
  if (lead) {
    body = `
    <div class="hm-row a">
      ${hmCard("Cảnh báo vận hành", d.alerts.length ? `${d.alerts.length} mục cần chú ý` : "", hmAlerts(d.alerts), "hm-span1")}
      ${hmCard("Khách đang chờ phản hồi", `${d.live.waiting} khách · ${d.live.open} hội thoại mở`, d.live.at_risk.length ? d.live.at_risk.map((c) => hmConvRow(c)).join("") : `<div class="hm-empty">${icon("check", "lg")}<div>Không có khách nào đang chờ</div></div>`, "hm-span2", '<a class="sub" href="#/routing">Điều phối →</a>')}
    </div>
    ${hmKpis(d)}
    ${hmComments(d)}
    <div class="hm-row b">
      ${hmCard("Hiệu suất nhân viên hôm nay", `${d.team.length} nhân viên`, hmTeam(d.team, d.sla_sec), "hm-span2", '<a class="sub" href="#/monitor">Giám sát →</a>')}
      ${hmCard("Hài lòng khách hàng", "Hôm nay", hmCsatDist(d.csat_dist, d.kpi.csat_avg, d.kpi.surveys_answered), "hm-span1")}
    </div>
    <div class="hm-row b">
      ${hmCard("Lưu lượng theo giờ", "Case mới mỗi giờ", hmHourChart(d.by_hour, d.by_hour_yday), "hm-span2", legend)}
      ${hmCard("Theo kênh", `${total} case hôm nay`, hmChannels(d.by_channel, total), "hm-span1")}
    </div>
    <div class="hm-row c">
      ${hmCard("Xu hướng 7 ngày", "Số case & điểm CSAT", hmTrend(d.trend), "", '<a class="sub" href="#/reports">Báo cáo →</a>')}
      ${hmCard("Đánh giá gần đây", "", hmFeedback(d.feedback))}
      ${hmCard("Kinh doanh", "", hmSales(d.sales) + `<div class="hm-subh">Việc của tôi</div>` + hmTasks(d.tasks.slice(0, 4)), "", '<a class="sub" href="#/dashboard">Chi tiết →</a>')}
    </div>`;
  } else {
    const m = d.mine;
    body = `
    ${hmKpis(d)}
    ${hmComments(d)}
    <div class="hm-row b">
      ${hmCard("Khách của tôi", `${m.count} hội thoại mở · ${m.waiting} đang chờ trả lời${m.overdue ? ` · <b class="t-bad">${m.overdue} quá SLA</b>` : ""}`,
        `<div class="hm-mine">${hmRing(m.count, d.me.max_chats, "đang xử lý", d.me.accept_chats ? "" : "Đang tắt nhận tương tác")}<div class="hm-list">${m.items.length ? m.items.map((c) => hmConvRow(c)).join("") : `<div class="hm-empty">${icon("inbox", "lg")}<div>Bạn chưa có hội thoại nào đang mở</div></div>`}</div></div>`, "hm-span2", '<a class="sub" href="#/inbox">Mở hộp thư →</a>')}
      ${hmCard(d.claim_mode ? "Hàng chờ — nhận xử lý" : "Hàng chờ chung", `${d.queue.count} khách chưa có người nhận`,
        d.queue.items.length ? `${d.queue.oldest_wait_sec ? `<div class="hm-qhead">Khách chờ lâu nhất: <b>${hmSec(d.queue.oldest_wait_sec)}</b></div>` : ""}${d.queue.items.map((c) => hmConvRow(c, d.claim_mode ? "Nhận" : "")).join("")}`
          : `<div class="hm-empty">${icon("check", "lg")}<div>Không có khách nào đang chờ</div></div>`, "hm-span1")}
    </div>
    <div class="hm-row b">
      ${hmCard("Lưu lượng của tôi theo giờ", "Case mới mỗi giờ", hmHourChart(d.by_hour, d.by_hour_yday), "hm-span2", legend)}
      ${hmCard("Khách đánh giá tôi", "7 ngày gần nhất", hmFeedback(d.feedback), "hm-span1")}
    </div>
    <div class="hm-row c">
      ${hmCard("Xu hướng 7 ngày của tôi", "Số case & điểm CSAT", hmTrend(d.trend), "", '<a class="sub" href="#/reports">Báo cáo →</a>')}
      ${hmCard("Việc cần làm", "Đến hạn trong 2 ngày", hmTasks(d.tasks), "", '<a class="sub" href="#/tasks">Tất cả →</a>')}
      ${hmCard("Kinh doanh của tôi", "", hmSales(d.sales) + `<div class="hm-cta"><a class="btn" href="#/leads">${icon("target", "sm")}Khách tiềm năng</a><a class="btn" href="#/deals">${icon("briefcase", "sm")}Cơ hội</a></div>`)}
    </div>`;
  }
  const scroll = v.scrollTop;
  v.innerHTML = `<div class="hm">${HM_DEFS}${hmHero(d)}${body}<div class="hm-foot">${icon("refresh", "sm")}${S.rtLive ? '<span class="rt-dot on"></span>Cập nhật trực tiếp' : 'Tự cập nhật mỗi 30 giây'} · cập nhật lúc ${new Date().toLocaleTimeString("vi-VN")}</div></div>`;
  v.scrollTop = scroll;
  fbpBindSel("hmPg", () => viewHome());
  $("#hmPres")?.addEventListener("click", (e) => { e.stopPropagation(); $("#presBtn")?.click(); });
  if (params) { // gọi từ route (timers vừa được xóa) — đăng ký đồng hồ & tự làm mới
    S.onRt = () => rtThrottle(viewHome, 2000);
    S.timers.push(setInterval(() => {
      if (!$(".hm")) return;
      const c = $("#hmClock"); if (c) c.textContent = new Date().toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" });
      hmTick();
    }, 1000), setInterval(viewHome, 30000));
  }
}
